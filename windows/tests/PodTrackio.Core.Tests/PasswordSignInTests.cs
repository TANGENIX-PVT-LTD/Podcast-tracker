using System.Net;
using System.Text;
using PodTrackio.Core.Services;
using Xunit;

namespace PodTrackio.Core.Tests;

public class PasswordSignInTests
{
    private sealed class FakeAuth(HttpStatusCode tokenStatus) : HttpMessageHandler
    {
        public string? TokenUrl, TokenBody;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            if (r.RequestUri!.AbsolutePath.EndsWith("/token"))
            {
                TokenUrl = r.RequestUri.ToString(); TokenBody = await r.Content!.ReadAsStringAsync(ct);
                return tokenStatus == HttpStatusCode.OK
                    ? Json("{\"access_token\":\"a.b.c\",\"refresh_token\":\"r1\"}")
                    : new HttpResponseMessage(tokenStatus) { Content = new StringContent("{\"error_description\":\"Invalid login credentials\"}") };
            }
            return Json("{\"id\":\"f312518d-3fc6-4ccf-b69e-cdffb03903cb\",\"email\":\"intern@example.com\"}");
        }
        private static HttpResponseMessage Json(string s) => new(HttpStatusCode.OK) { Content = new StringContent(s, Encoding.UTF8, "application/json") };
    }

    private static AppConfig Config => new() { SupabaseUrl = "https://example.supabase.co", SupabaseAnonKey = new string('k', 40) };

    [Fact]
    public async Task SignsInWithPasswordGrant()
    {
        var fake = new FakeAuth(HttpStatusCode.OK);
        var auth = new AuthService(Config, new MemorySecretStore(), new HttpClient(fake));
        Assert.True(await auth.SignInWithPassword(" intern@example.com ", "pw"));
        Assert.Contains("grant_type=password", fake.TokenUrl);
        Assert.Contains("\"email\":\"intern@example.com\"", fake.TokenBody);
        Assert.Equal("intern@example.com", auth.Email);
        Assert.False(auth.IsSigningIn);
    }

    [Fact]
    public async Task WrongPasswordShowsFriendlyError()
    {
        var auth = new AuthService(Config, new MemorySecretStore(), new HttpClient(new FakeAuth(HttpStatusCode.BadRequest)));
        Assert.False(await auth.SignInWithPassword("intern@example.com", "nope"));
        Assert.Equal("That email and password don't match. Check them and try again.", auth.AuthError);
        Assert.False(auth.IsAuthenticated);
    }
}
