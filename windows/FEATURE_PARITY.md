# macOS to Windows parity

Source of truth: `Podcast tracker MacOS/Sources/PodcastTracker/**` and
`Podcast tracker MacOS/supabase/migrations/*.sql`. The Android tablet table
(`PodTrackio Android Tablet/FEATURE_PARITY.md`) was used as the checklist.

Status: `planned` → `implemented` → `verified` (how) / `unverified` (why).

| Capability | Source behavior (macOS) | Windows implementation | Status |
| --- | --- | --- | --- |
| Sign in | Google + Apple through Supabase `auth/v1/authorize`, redirect `podtrackio://auth-callback`, tokens in the URL fragment; localhost:3000 fallback page | System browser, same redirect `podtrackio://auth-callback` (protocol registered under `HKCU\Software\Classes\podtrackio`, single-instance hand-off over a named pipe) plus the same localhost:3000 loopback fallback; PKCE `code` and fragment tokens both accepted | planned |
| Session storage | Keychain `supabase-access-token` / `supabase-refresh-token` | Windows Credential Manager (`CredWrite`, generic credentials `com.tangenix.podtrackio/*`) | planned |
| Token refresh | `auth/v1/token?grant_type=refresh_token`, one shared refresh on 401, sign out on 400/401 | Same, single in-flight refresh | planned |
| Models / wire keys | Swift `Codable` + `convertToSnakeCase` DTOs | C# records, `[JsonPropertyName]` on every wire field, round-trip tests against fixtures produced by the Swift encoder | planned |
| Cloud sync | Pull podcasts, stats, categories, activity, summaries, collections + `sync_habit_loop`; merge; push only changed rows | Same order, same merge rules, same `SyncDiff` change detection | planned |
| Local cache | JSON files in Application Support, atomic writes, unreadable library never overwritten | Same file names in `%LOCALAPPDATA%\PodTrackio`, temp-file + `File.Replace` atomic writes, same unreadable-library guard | planned |
| Library | Search, category filter, collections, add (URL), remove, notes, schedule, mark complete | Same | planned |
| Playlist import | Preview playlist, import into a collection | Via bundled `yt-dlp.exe --flat-playlist` | planned |
| Categories | Create, rename, recolor, reorder, delete with reassignment | Same (`reassign_and_delete_category` RPC) | planned |
| Player (YouTube) | `WKWebView` YouTube embed with position/duration reporting | WebView2 + YouTube IFrame API, position posted to the host | planned |
| Player (downloads) | AVKit for downloaded files | `MediaPlayerElement` | planned |
| Watch accounting | `PlaybackCreditTracker` real-playback credit, XP per minute, streak, goals | Ported 1:1 | planned |
| Downloads | yt-dlp, 480/720/1080p, 8 GB cap, 7-day expiry after completion | Bundled `yt-dlp.exe` (downloaded in CI), same limits | planned |
| Summaries | On-device (Mac) or routed: enqueue → advance → poll; Mac worker leases | Windows never summarizes: enqueue → advance → poll; `failed` shows `error_message`; `cloud` (owner's Mac offline) cancels and shows an error | planned |
| Quirky (episode Q&A) | On-device on Mac or routed | Routed to the Mac only, same payload | planned |
| Transcripts | TranscriptAPI with the user's key; Groq Whisper | TranscriptAPI client (user key) attached to the routed job; Groq client for key test/Whisper | planned |
| Brain | `Resources/BrainCanvas` in `WKWebView`, local lexical index | Same files in WebView2 (`BrainCanvasNative` bridge already in `canvas.js`), same index; answers routed to the Mac | planned |
| Goals | Daily/weekly goals, adaptive daily goal, streaks, XP, levels | Same (HabitLoop ported 1:1) | planned |
| Achievements | Fixed list, unlock rules | Same list and rules | planned |
| Daily loop | Quests, chest, boosts, freezes, leagues, badges, wagers | Same events and IDs (`HabitLoop`) | planned |
| Focus rescue | 5–30 minute commitments | Same in-app | planned |
| Focus timer | Focus mode | In-app focus timer with toast at the end | planned |
| Notifications | Three daily cues, weekdays, quiet hours | `AppNotificationManager` toasts from an in-process scheduler | planned |
| Menu bar | `MenuBarExtra` learning view | Tray icon (`H.NotifyIcon.WinUI`) with open / today / quit | planned |
| Launch at login | `SMAppService` | `HKCU\...\Run` value | planned |
| Themes | System, Ocean, Orchid, Forest, Sunset, Midnight | Same names and colors | planned |
| Team: assignments | (new) `member_assignments`, `update_assignment_status` | "Assigned by your manager" section on Today | planned |
| Team: shared summary | (new) `shared_summary_for_video` after adding an episode | Called after add; summary stored locally | planned |

## Intentional platform substitutions

(filled in as rows land)

## Not ported

(filled in as rows land)
