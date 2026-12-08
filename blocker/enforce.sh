#!/bin/bash
# PodTrackio hard block. Installed by install.sh, run by launchd as root every 15 seconds.
# Blocks the chosen sites and apps every learning day (3 am to 3 am) until PodTrackio reports today's goal done.
# A missing, unreadable or stale status file means blocked.
set -u
PATH=/usr/bin:/bin:/usr/sbin:/sbin

STATUS_FILE="__STATUS_FILE__"
ACTIVE=/Library/PodTrackioHardBlock/active.json
HOSTS=/etc/hosts
BEGIN="# >>> PodTrackio hard block"
END="# <<< PodTrackio hard block"
POLICY_DIR="/Library/Managed Preferences"

# Used until PodTrackio sends its first list.
DEFAULT_SITES=(
  youtube.com youtu.be youtube-nocookie.com
  netflix.com nflxvideo.net nflximg.net nflxext.com nflxso.net
  crunchyroll.com hidive.com funimation.com
  hianime.to hianime.nz hianime.sx hianimez.to aniwatch.to aniwatchtv.to
  9anime.to 9animetv.to aniwave.to aniwave.se animekai.to animekai.bz anikai.to
  gogoanime3.co gogoanime.by gogoanime.hu anitaku.to anitaku.pe anitaku.bz
  animepahe.ru animepahe.com animepahe.si kaido.to zoro.to miruro.tv miruro.to
  kickass-anime.ro kaa.mx allmanga.to allanime.to animesuge.to animeflv.net
  animixplay.to yugenanime.tv animeheaven.me
)
POLICY_APPS=(com.google.Chrome ai.perplexity.comet com.brave.Browser com.microsoft.Edgemac)
# Browsers without a managed blocklist are closed while blocked.
UNFILTERED_BROWSERS=(Safari "Safari Technology Preview" firefox Arc Orion zen)
# Never force-quit these, whatever the list says.
PROTECTED_APPS="|Finder|Terminal|PodTrackio|System Settings|Dock|loginwindow|SystemUIServer|"

# Learning days start at 3 am local time (IST), matching PodTrackio.
today=$(date -v-3H +%Y-%m-%d)
done_day=$(plutil -extract completedDay raw -o - "$STATUS_FILE" 2>/dev/null || true)
locked=1
[[ "$done_day" == "$today" ]] && locked=0

# Changes to the lists are only accepted once today's goal is done.
if (( ! locked )) && plutil -extract sites json -o /dev/null "$STATUS_FILE" 2>/dev/null; then
  if ! cmp -s "$STATUS_FILE" "$ACTIVE"; then
    cp "$STATUS_FILE" "$ACTIVE.tmp" && chown root:wheel "$ACTIVE.tmp" && chmod 644 "$ACTIVE.tmp" && mv -f "$ACTIVE.tmp" "$ACTIVE"
  fi
fi

read_list() { # key, regex
  local i=0 value
  while value=$(plutil -extract "$1.$i" raw -o - "$ACTIVE" 2>/dev/null); do
    [[ "$value" =~ $2 ]] && printf '%s\n' "$value"
    i=$((i + 1))
  done
}
SITES=(); APPS=()
if [[ -f "$ACTIVE" ]]; then
  while IFS= read -r line; do SITES+=("$line"); done < <(read_list sites '^[a-z0-9.-]+$')
  while IFS= read -r line; do APPS+=("$line"); done < <(read_list apps '^[A-Za-z0-9 ._+-]+$')
else
  SITES=("${DEFAULT_SITES[@]}")
fi

is_youtube() { [[ "$1" == youtube.com || "$1" == *.youtube.com || "$1" == youtu.be || "$1" == youtube-nocookie.com ]]; }

# /etc/hosts, system-wide. YouTube is left to the browser policy: PodTrackio itself plays from YouTube.
stripped=$(awk -v b="$BEGIN" -v e="$END" '$0==b{skip=1;next} $0==e{skip=0;next} !skip' "$HOSTS")
desired="$stripped"
if (( locked )) && (( ${#SITES[@]} )); then
  desired+=$'\n'"$BEGIN"
  for d in "${SITES[@]}"; do
    is_youtube "$d" && continue
    desired+=$'\n'"0.0.0.0 $d"$'\n'"0.0.0.0 www.$d"$'\n'":: $d"$'\n'":: www.$d"
  done
  desired+=$'\n'"$END"
fi
if [[ "$desired" != "$(cat "$HOSTS")" ]]; then
  printf '%s\n' "$desired" > "$HOSTS"
  dscacheutil -flushcache; killall -HUP mDNSResponder 2>/dev/null
fi

# Chromium managed policy (covers incognito). Only touches files this script created.
mkdir -p "$POLICY_DIR"
json="["; for d in "${SITES[@]}"; do json+="\"$d\","; done; json="${json%,}]"
changed=0
for app in "${POLICY_APPS[@]}"; do
  file="$POLICY_DIR/$app.plist"
  ours=$(plutil -extract PodTrackioHardBlock raw -o - "$file" 2>/dev/null || true)
  [[ -f "$file" && "$ours" != "true" ]] && continue
  if (( locked )) && (( ${#SITES[@]} )); then
    tmp=$(mktemp)
    plutil -create xml1 "$tmp"
    plutil -insert URLBlocklist -json "$json" "$tmp"
    plutil -insert PodTrackioHardBlock -bool YES "$tmp"
    if cmp -s "$tmp" "$file"; then rm -f "$tmp"
    else mv -f "$tmp" "$file"; chown root:wheel "$file"; chmod 644 "$file"; changed=1; fi
  elif [[ -f "$file" ]]; then
    rm -f "$file"; changed=1
  fi
done
(( changed )) && killall cfprefsd 2>/dev/null

if (( locked )); then
  if (( ${#SITES[@]} )); then
    for browser in "${UNFILTERED_BROWSERS[@]}"; do pkill -x "$browser" 2>/dev/null; done
  fi
  for app in ${APPS[@]+"${APPS[@]}"}; do
    [[ "$PROTECTED_APPS" == *"|$app|"* ]] && continue
    pkill -x "$app" 2>/dev/null
  done
fi
exit 0
