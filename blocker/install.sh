#!/bin/bash
# Installs the PodTrackio hard block as a root launchd service. Run once:  sudo blocker/install.sh
# Works with the direct (non-App Store) PodTrackio build, which writes the status file it reads.
set -euo pipefail
[[ $EUID -eq 0 ]] || { echo "Run with sudo: sudo \"$0\""; exit 1; }
user="${SUDO_USER:?Run with sudo from your own account}"
home=$(dscl . -read "/Users/$user" NFSHomeDirectory | awk '{print $2}')
status="$home/Library/Application Support/PodTrackio/hard-block.json"
dir=/Library/PodTrackioHardBlock
label=com.tangenix.podtrackio.hardblock
plist=/Library/LaunchDaemons/$label.plist
src="$(cd "$(dirname "$0")" && pwd)"

[[ -d "$dir" ]] && chflags -R noschg "$dir"
[[ -f "$plist" ]] && chflags noschg "$plist"
launchctl bootout "system/$label" 2>/dev/null || true

mkdir -p "$dir"
sed "s|__STATUS_FILE__|$status|" "$src/enforce.sh" > "$dir/enforce.sh"
chown -R root:wheel "$dir"; chmod 755 "$dir" "$dir/enforce.sh"

cat > "$plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>Label</key><string>$label</string>
  <key>ProgramArguments</key><array><string>/bin/bash</string><string>$dir/enforce.sh</string></array>
  <key>RunAtLoad</key><true/>
  <key>StartInterval</key><integer>15</integer>
  <key>WatchPaths</key><array><string>/etc/hosts</string><string>$status</string></array>
</dict></plist>
PLIST
chown root:wheel "$plist"; chmod 644 "$plist"
# System-immutable: a plain "sudo rm" fails. Only uninstall.sh (which refuses while blocked) removes it.
chflags schg "$plist" "$dir/enforce.sh"

launchctl bootstrap system "$plist"
launchctl kickstart -k "system/$label"
echo "PodTrackio hard block installed for $user. Your blocked sites and apps stay blocked each day (from 3 am) until your PodTrackio goal is done."
echo "Check it in Chrome or Comet at chrome://policy (URLBlocklist should be listed)."
