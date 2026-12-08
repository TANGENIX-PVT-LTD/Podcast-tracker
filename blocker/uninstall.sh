#!/bin/bash
# Removes the PodTrackio hard block. Refuses while today's goal is unfinished.
set -euo pipefail
[[ $EUID -eq 0 ]] || { echo "Run with sudo: sudo \"$0\""; exit 1; }
dir=/Library/PodTrackioHardBlock
label=com.tangenix.podtrackio.hardblock
plist=/Library/LaunchDaemons/$label.plist

status=$(sed -n 's/^STATUS_FILE="\(.*\)"$/\1/p' "$dir/enforce.sh" 2>/dev/null || true)
done_day=$(plutil -extract completedDay raw -o - "$status" 2>/dev/null || true)
if [[ "$done_day" != "$(date -v-3H +%Y-%m-%d)" ]]; then
  echo "Blocked: finish today's PodTrackio goal first, then run this again."; exit 1
fi

launchctl bootout "system/$label" 2>/dev/null || true
chflags -R noschg "$dir" "$plist" 2>/dev/null || true
rm -rf "$dir" "$plist"
awk '$0=="# >>> PodTrackio hard block"{skip=1;next} $0=="# <<< PodTrackio hard block"{skip=0;next} !skip' /etc/hosts > /etc/hosts.podtrackio
cat /etc/hosts.podtrackio > /etc/hosts; rm -f /etc/hosts.podtrackio
for f in "/Library/Managed Preferences/"*.plist; do
  [[ "$(plutil -extract PodTrackioHardBlock raw -o - "$f" 2>/dev/null)" == "true" ]] && rm -f "$f"
done
killall cfprefsd 2>/dev/null || true
dscacheutil -flushcache; killall -HUP mDNSResponder 2>/dev/null || true
echo "PodTrackio hard block removed."
