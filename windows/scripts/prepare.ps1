# Prepares a local Windows build from a checkout of the repository (run from windows/).
# 1. Writes the ignored podtrackio.config.json from the macOS client.
# 2. Copies the shared Brain canvas.
# 3. Downloads yt-dlp.exe and verifies its checksum.
param([string]$YtDlpVersion = "2026.12.12")
$ErrorActionPreference = 'Stop'
python scripts/generate_config.py ../Sources/PodcastTracker/Helpers/SupabaseClient.swift
Copy-Item -Recurse -Force ../Sources/PodcastTracker/Resources/BrainCanvas src/PodTrackio.App/BrainCanvas
$base = "https://github.com/yt-dlp/yt-dlp/releases/download/$YtDlpVersion"
New-Item -ItemType Directory -Force src/PodTrackio.App/Tools | Out-Null
Invoke-WebRequest "$base/yt-dlp.exe" -OutFile src/PodTrackio.App/Tools/yt-dlp.exe
$sums = Invoke-WebRequest "$base/SHA2-256SUMS" | Select-Object -ExpandProperty Content
$expected = ($sums -split "`n" | Where-Object { $_ -match '\s\*?yt-dlp\.exe$' }).Split(' ')[0].ToLowerInvariant()
$actual = (Get-FileHash src/PodTrackio.App/Tools/yt-dlp.exe -Algorithm SHA256).Hash.ToLowerInvariant()
if ($expected -ne $actual) { throw "yt-dlp.exe checksum mismatch" }
Write-Host "Ready: dotnet run --project src/PodTrackio.App -r win-x64 -p:Platform=x64"
