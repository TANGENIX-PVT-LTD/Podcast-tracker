# PodTrackio for Windows

A native Windows port of PodTrackio (C# / .NET 9, WinUI 3, Windows App SDK). It talks to the same
Supabase backend as the Mac, iPhone and Android apps, with the same tables, RPCs and JSON keys.
The macOS app is the source of truth; see [FEATURE_PARITY.md](FEATURE_PARITY.md) for every feature
and its status.

## Layout

| Path | What |
| --- | --- |
| `src/PodTrackio.Core` | Models, wire format, Supabase client, auth, local store, sync merge, summary routing, downloads, Brain index. `net9.0`, no Windows APIs, builds and tests anywhere. |
| `tests/PodTrackio.Core.Tests` | xUnit. Wire-format round trips against fixtures written by the real Swift encoder, plus ports of the macOS habit loop, Brain, team and routing tests. |
| `src/PodTrackio.App` | The WinUI 3 app (`PodTrackio.exe`): unpackaged, self-contained, single file. |
| `scripts/` | `generate_config.py` (reads the publishable Supabase URL and anon key from the macOS client into an ignored file) and `prepare.ps1` (local Windows build setup). |
| `ci/windows.yml` | Copy of the GitHub Actions workflow (`.github/workflows/windows.yml` in the repository). |

## Build

On any OS (core library and tests):

```bash
dotnet test tests/PodTrackio.Core.Tests
```

On Windows, from `windows/` in a repository checkout:

```powershell
./scripts/prepare.ps1
dotnet publish src/PodTrackio.App -c Release -r win-x64 --self-contained -p:Platform=x64 -p:PublishSingleFile=true -o out
```

`out/PodTrackio.exe` is the whole app. CI builds the same file on `windows-latest` and attaches it to a draft GitHub Release.

## How it differs from the Mac

- Summaries and Quirky answers are never generated on Windows. They are routed to the account's Mac
  (or, for a team member, the manager's Mac) through `enqueue_summary_request` / `enqueue_quirky_request`,
  and Windows shows the result or the server's error message.
- Brain answers use the user's own Groq key, exactly like the Mac.
- The menu bar extra becomes a notification-area icon; Keychain becomes Windows Credential Manager.
- System-wide app blocking (Screen Time / Focus shields) is not ported.

Configuration never lives in this tree: `podtrackio.config.json` is generated and git-ignored
(`podtrackio.config.example.json` shows its shape). Environment variables
`PODTRACKIO_SUPABASE_URL` and `PODTRACKIO_SUPABASE_ANON_KEY` override it.
