using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace PodTrackio.Core.Services;

/// <summary>Supabase URL and publishable key, generated at build time from the macOS sources.</summary>
public sealed class AppConfig
{
    [JsonPropertyName("supabaseUrl")] public string SupabaseUrl { get; set; } = "";
    [JsonPropertyName("supabaseAnonKey")] public string SupabaseAnonKey { get; set; } = "";

    public bool IsConfigured => SupabaseUrl.StartsWith("https://") && SupabaseAnonKey.Length > 20;

    public static AppConfig Load()
    {
        var url = Environment.GetEnvironmentVariable("PODTRACKIO_SUPABASE_URL");
        var key = Environment.GetEnvironmentVariable("PODTRACKIO_SUPABASE_ANON_KEY");
        if (!string.IsNullOrEmpty(url) && !string.IsNullOrEmpty(key)) return new AppConfig { SupabaseUrl = url, SupabaseAnonKey = key };
        using var stream = typeof(AppConfig).Assembly.GetManifestResourceStream("podtrackio.config.json");
        if (stream is null) return new AppConfig();
        return JsonSerializer.Deserialize<AppConfig>(stream) ?? new AppConfig();
    }
}

/// <summary>Secret storage. On Windows this is Credential Manager; tests use memory.</summary>
public interface ISecretStore
{
    string? Get(string account);
    void Set(string account, string value);
    void Remove(string account);
}

public sealed class MemorySecretStore : ISecretStore
{
    private readonly Dictionary<string, string> _values = [];
    public string? Get(string account) => _values.GetValueOrDefault(account);
    public void Set(string account, string value) => _values[account] = value;
    public void Remove(string account) => _values.Remove(account);
}

/// <summary>Account names match macOS KeychainStore.</summary>
public static class SecretAccounts
{
    public const string Groq = "groq-api-key";
    public const string TranscriptAPI = "transcriptapi-api-key";
    public const string AccessToken = "supabase-access-token";
    public const string RefreshToken = "supabase-refresh-token";
}

/// <summary>
/// Port of Helpers/AuthManager.swift for Windows. OAuth runs in the system browser with
/// redirect_to = podtrackio://auth-callback (the scheme the macOS, iOS and Android apps already use),
/// with PKCE. The callback arrives either through the registered protocol (forwarded to the running
/// app) or through the localhost:3000 page (same fallback as LocalAuthCallbackServer.swift).
/// </summary>
public sealed class AuthService(AppConfig config, ISecretStore secrets, HttpClient? http = null)
{
    public const string RedirectUri = "podtrackio://auth-callback";
    private readonly HttpClient _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
    private string? _codeVerifier;
    private Task<bool>? _refreshTask;
    private readonly object _gate = new();

    public string? AccessToken { get; private set; }
    public string? RefreshToken { get; private set; }
    public Guid? UserId { get; private set; }
    public string? Email { get; private set; }
    public string? DisplayName { get; private set; }
    public string? AuthError { get; set; }
    public bool IsSigningIn { get; private set; }
    public bool IsAuthenticated => AccessToken is not null && UserId is not null;

    /// Raised on any sign-in state change (may be raised off the UI thread).
    public event Action? Changed;
    private void Notify() => Changed?.Invoke();

    /// Builds the authorize URL for "google" or "apple" and remembers the PKCE verifier.
    public Uri BeginOAuth(string provider)
    {
        _codeVerifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(_codeVerifier)));
        IsSigningIn = true; AuthError = null; Notify();
        var query = $"provider={Uri.EscapeDataString(provider)}&redirect_to={Uri.EscapeDataString(RedirectUri)}" +
                    $"&code_challenge={challenge}&code_challenge_method=s256";
        return new Uri($"{config.SupabaseUrl.TrimEnd('/')}/auth/v1/authorize?{query}");
    }

    public void CancelSignIn() { IsSigningIn = false; Notify(); }

    /// Screenshot preview only (PODTRACKIO_PREVIEW): a signed-in look with a placeholder token that is
    /// never stored and never accepted by the server. Not reachable from any UI.
    public void UsePreviewSession(string email, string displayName)
    {
        AccessToken = "preview"; RefreshToken = null; UserId = Guid.Parse("00000000-0000-4000-8000-000000000001");
        Email = email; DisplayName = displayName; IsSigningIn = false; AuthError = null;
    }

    /// Email + password sign-in (Supabase password grant), for accounts created with an email address.
    public async Task<bool> SignInWithPassword(string email, string password)
    {
        email = email.Trim();
        if (email.Length == 0 || password.Length == 0) { AuthError = "Enter your email and password."; Notify(); return false; }
        AuthError = null; IsSigningIn = true; Notify();
        try
        {
            var body = new JsonObject { ["email"] = email, ["password"] = password }.ToJsonString();
            var json = await PostToken("password", body).ConfigureAwait(false);
            if (json is null)
            {
                if (AuthError is null or "Invalid login credentials") AuthError = "That email and password don't match. Check them and try again.";
                return false;
            }
            AcceptTokens(json);
            await FetchUser().ConfigureAwait(false);
            return IsAuthenticated;
        }
        catch (HttpRequestException) { AuthError = "Couldn't reach PodTrackio. Check your internet connection."; return false; }
        catch (TaskCanceledException) { AuthError = "Sign-in timed out. Try again."; return false; }
        finally { IsSigningIn = false; Notify(); }
    }

    /// Accepts "podtrackio://auth-callback#access_token=…", "…?code=…", or a bare fragment/query string.
    public async Task<bool> HandleCallback(string callback)
    {
        var parameters = ParseCallback(callback);
        try
        {
            if (parameters.TryGetValue("error_description", out var error) || parameters.TryGetValue("error", out error))
            {
                AuthError = error.Replace('+', ' ');
                return false;
            }
            if (parameters.TryGetValue("access_token", out var access) && parameters.TryGetValue("refresh_token", out var refresh)
                && access.Length > 0 && refresh.Length > 0)
            {
                AccessToken = access; RefreshToken = refresh; PersistSession();
                await FetchUser().ConfigureAwait(false);
                return IsAuthenticated;
            }
            if (parameters.TryGetValue("code", out var code) && _codeVerifier is { } verifier)
                return await ExchangeCode(code, verifier).ConfigureAwait(false);
            AuthError = "The sign-in response was incomplete. Please try again.";
            return false;
        }
        finally { IsSigningIn = false; Notify(); }
    }

    public static Dictionary<string, string> ParseCallback(string callback)
    {
        var text = callback;
        var hash = text.IndexOf('#');
        var q = text.IndexOf('?');
        if (hash >= 0) text = text[(hash + 1)..];
        else if (q >= 0) text = text[(q + 1)..];
        var result = new Dictionary<string, string>();
        foreach (var pair in text.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            if (parts.Length == 2) result[Uri.UnescapeDataString(parts[0])] = Uri.UnescapeDataString(parts[1].Replace('+', ' '));
        }
        return result;
    }

    private async Task<bool> ExchangeCode(string code, string verifier)
    {
        var body = new JsonObject { ["auth_code"] = code, ["code_verifier"] = verifier }.ToJsonString();
        var json = await PostToken("pkce", body).ConfigureAwait(false);
        if (json is null) { AuthError ??= "Sign-in could not be completed. Please try again."; return false; }
        AcceptTokens(json);
        await FetchUser().ConfigureAwait(false);
        return IsAuthenticated;
    }

    private async Task<JsonObject?> PostToken(string grant, string body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{config.SupabaseUrl.TrimEnd('/')}/auth/v1/token?grant_type={grant}")
        { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.TryAddWithoutValidation("apikey", config.SupabaseAnonKey);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.SupabaseAnonKey);
        using var response = await _http.SendAsync(request).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            if (grant == "refresh_token" && response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized) SignOut();
            else AuthError = TryMessage(text);
            return null;
        }
        return JsonNode.Parse(text) as JsonObject;
    }

    private static string? TryMessage(string text)
    {
        try { var o = JsonNode.Parse(text) as JsonObject; return (string?)(o?["error_description"] ?? o?["msg"] ?? o?["message"]); }
        catch (JsonException) { return null; }
    }

    private void AcceptTokens(JsonObject json)
    {
        if ((string?)json["access_token"] is { } access) AccessToken = access;
        if ((string?)json["refresh_token"] is { } refresh) RefreshToken = refresh;
        PersistSession();
    }

    /// Concurrent 401s share one refresh; parallel refreshes would race on the rotating refresh token.
    public Task<bool> RefreshAccessToken()
    {
        lock (_gate)
        {
            if (_refreshTask is { IsCompleted: false }) return _refreshTask;
            _refreshTask = PerformRefresh();
            return _refreshTask;
        }
    }

    private async Task<bool> PerformRefresh()
    {
        if (RefreshToken is not { } refresh) return false;
        try
        {
            var json = await PostToken("refresh_token", new JsonObject { ["refresh_token"] = refresh }.ToJsonString()).ConfigureAwait(false);
            if (json is null) return false;
            AcceptTokens(json);
            await FetchUser().ConfigureAwait(false);
            return true;
        }
        catch (HttpRequestException) { return false; }
        catch (TaskCanceledException) { return false; }
    }

    public async Task FetchUser()
    {
        if (AccessToken is not { } token) return;
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{config.SupabaseUrl.TrimEnd('/')}/auth/v1/user");
        request.Headers.TryAddWithoutValidation("apikey", config.SupabaseAnonKey);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        try
        {
            using var response = await _http.SendAsync(request).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Unauthorized) { await RefreshAccessToken().ConfigureAwait(false); return; }
            if (!response.IsSuccessStatusCode) return;
            if (JsonNode.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false)) is not JsonObject json) return;
            if (Guid.TryParse((string?)json["id"], out var id)) UserId = id;
            Email = (string?)json["email"];
            var meta = json["user_metadata"] as JsonObject;
            DisplayName = (string?)meta?["full_name"] ?? (string?)meta?["name"];
            Notify();
        }
        catch (HttpRequestException) { }
        catch (TaskCanceledException) { }
    }

    public void PersistSession()
    {
        if (AccessToken is { } a && RefreshToken is { } r)
        {
            secrets.Set(SecretAccounts.AccessToken, a);
            secrets.Set(SecretAccounts.RefreshToken, r);
        }
    }

    public async Task RestoreSession()
    {
        AccessToken = secrets.Get(SecretAccounts.AccessToken);
        RefreshToken = secrets.Get(SecretAccounts.RefreshToken);
        if (AccessToken is null) return;
        // Signed-in state must survive offline launches: the token's subject is the user id.
        UserId ??= UserIdFromToken(AccessToken);
        await FetchUser().ConfigureAwait(false);
        Notify();
    }

    public static Guid? UserIdFromToken(string token)
    {
        var parts = token.Split('.');
        if (parts.Length < 2) return null;
        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            var json = JsonNode.Parse(Convert.FromBase64String(payload));
            return Guid.TryParse((string?)json?["sub"], out var id) ? id : null;
        }
        catch (Exception e) when (e is FormatException or JsonException) { return null; }
    }

    public void SignOut()
    {
        AccessToken = null; RefreshToken = null; UserId = null; Email = null; DisplayName = null;
        secrets.Remove(SecretAccounts.AccessToken);
        secrets.Remove(SecretAccounts.RefreshToken);
        Notify();
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>
/// Port of LocalAuthCallbackServer.swift: answers http://localhost:3000 (the project's Site URL fallback).
/// The served page reads the fragment and posts it back to /callback, so the app receives tokens even
/// when the browser cannot open the podtrackio:// protocol.
/// </summary>
public sealed class LoopbackCallbackServer : IDisposable
{
    public const int Port = 3000;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    public event Action<string>? CallbackReceived;

    public void Start()
    {
        Stop();
        try
        {
            _listener = new TcpListener(IPAddress.Loopback, Port);
            _listener.Start();
        }
        catch (SocketException) { _listener = null; return; }
        _cts = new CancellationTokenSource();
        _ = AcceptLoop(_listener, _cts.Token);
    }

    public void Stop()
    {
        _cts?.Cancel();
        try { _listener?.Stop(); } catch (SocketException) { }
        _listener = null;
    }

    private async Task AcceptLoop(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false); }
            catch (Exception) { return; }
            _ = Handle(client);
        }
    }

    private async Task Handle(TcpClient client)
    {
        using (client)
        {
            var stream = client.GetStream();
            var buffer = new byte[16384];
            var read = await stream.ReadAsync(buffer).ConfigureAwait(false);
            var firstLine = Encoding.UTF8.GetString(buffer, 0, read).Split("\r\n")[0];
            var parts = firstLine.Split(' ');
            var target = parts.Length >= 2 ? parts[1] : "/";
            string html;
            if (target.StartsWith("/callback"))
            {
                var q = target.IndexOf('?');
                var payload = q >= 0 ? target[(q + 1)..] : "";
                if (payload.Length > 0) CallbackReceived?.Invoke("?" + payload);
                html = Page("You're signed in. You can close this tab and return to PodTrackio.", "");
            }
            else
            {
                var q = target.IndexOf('?');
                var serverQuery = q >= 0 ? target[(q + 1)..] : "";
                html = Page("Returning to PodTrackio…", JavaScriptEncode(serverQuery));
            }
            var body = Encoding.UTF8.GetBytes(html);
            var header = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(header).ConfigureAwait(false);
            await stream.WriteAsync(body).ConfigureAwait(false);
        }
    }

    private static string JavaScriptEncode(string value) => System.Text.Encodings.Web.JavaScriptEncoder.Default.Encode(value);

    private static string Page(string message, string serverQuery) => $$"""
        <!DOCTYPE html><html><head><meta charset="utf-8"><title>PodTrackio — Signing In</title>
        <style>body{background:#0b111a;color:#fff;font-family:"Segoe UI",system-ui,sans-serif;display:flex;align-items:center;justify-content:center;height:100vh;margin:0;flex-direction:column;gap:16px}p{color:rgba(255,255,255,.7);font-size:14px}</style>
        </head><body><p>{{message}}</p><script>
        (function(){
          if (location.pathname.indexOf('/callback') === 0) return;
          var frag = location.hash.replace(/^#/, '');
          var qs = location.search.replace(/^\?/, '') || '{{serverQuery}}';
          var payload = frag || qs;
          if (payload) location.replace('/callback?' + payload);
        })();
        </script></body></html>
        """;

    public void Dispose() => Stop();
}
