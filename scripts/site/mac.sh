#!/usr/bin/env bash
# Takes the pictures of Finder's menu and of the terminal for the website, with the real oddconverter. films.py makes films
# out of them. Only for a machine that nobody uses, such as those of GitHub.
#
#   scripts/site/mac.sh <OddConverter, built> <folder of samples.py>
set -uo pipefail

[ -n "${CI:-}" ] || { echo "This is only for a machine that nobody uses." >&2; exit 1; }
here=$(cd "$(dirname "$0")" && pwd)
program=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
out=$(cd "$2" && pwd)
work=$(mktemp -d)
swiftc -O -o "$work/mac" "$here/mac.swift" || exit 1
mac() { "$work/mac" "$@"; }
take() { screencapture -x -R 40,60,900,600 "$out/$1.png"; }

defaults write -g AppleInterfaceStyle Dark
osascript -e 'tell application "System Events" to tell appearance preferences to set dark mode to true'
defaults write com.apple.dock autohide -bool true
defaults write com.apple.finder CreateDesktop -bool false
killall Dock Finder
mac screen
mac ground "$out/ground.png" 40 60 900 600 &
sleep 4

# Finder: six photos, three of them chosen, and the menu.
photos=/Users/Shared/Photos
mkdir -p "$photos"
for n in 1 2 3 4 5 6; do cp "$out/in/IMG_204$(((n - 1) % 3 + 1)).heic" "$photos/IMG_204$n.heic"; done
"$program" --cli settings file-menu on
/System/Library/CoreServices/pbs -flush
/System/Library/CoreServices/pbs -update
sleep 2
osascript <<'SCRIPT'
tell application "Finder"
    activate
    set photos to (POSIX file "/Users/Shared/Photos") as alias
    set shown to make new Finder window to photos
    set current view of shown to icon view
    set bounds of shown to {110, 120, 870, 600}
    set sidebar width of shown to 150
    set looks to icon view options of shown
    set arrangement of looks to not arranged
    set icon size of looks to 96
    repeat with n from 1 to 6
        set position of item ("IMG_204" & n & ".heic") of folder photos to {110 + ((n - 1) mod 3) * 190, 90 + ((n - 1) div 3) * 170}
    end repeat
    delay 6
    select {item "IMG_2041.heic" of folder photos, item "IMG_2042.heic" of folder photos, item "IMG_2043.heic" of folder photos}
    return bounds of shown
end tell
SCRIPT
sleep 3
take finder-files
for part in "actions 12" "services 1"; do # Q for Quick Actions, S for Services
    set -- $part
    mac click 370 290
    sleep 2
    take finder-menu
    mac key "$2"
    sleep 1
    mac key 124 # to the right
    sleep 2
    take "finder-$1"
    for i in 1 2 3; do mac key 53; done
    sleep 1
done
"$program" --cli settings file-menu off
osascript -e 'tell application "Finder" to close every window'

# The terminal, while two commands are typed and work.
trip=/Users/Shared/Trip
mkdir -p "$work/bin" "$trip/Photos"
printf '#!/bin/sh\nexec "%s" --cli "$@"\n' "$program" > "$work/bin/oddconverter"
chmod +x "$work/bin/oddconverter"
for n in 1 2 3 4; do cp "$out/in/Summer/IMG_300$n.heic" "$trip/Photos/"; done
cp "$out/in/Birthday party.mov" "$trip/Party.mov"
osascript <<SCRIPT
tell application "Terminal"
    activate
    do script "export PATH='$work/bin':\$PATH ODDCONVERTER_FFMPEG='${ODDCONVERTER_FFMPEG:-}'; PROMPT='%1~ %% '; cd $trip; clear"
    delay 2
    set current settings of front window to settings set "Pro"
    set font size of front window to 15
    set bounds of front window to {110, 120, 870, 600}
end tell
SCRIPT
sleep 3
number=0
save() {
    take "terminal-$(printf %02d $number)-$1"
    number=$((number + 1))
}
for command in "oddconverter Photos --to jpg" "oddconverter Party.mov --fit 10MB"; do
    while [ -n "$command" ]; do
        osascript -e "tell application \"System Events\" to keystroke \"${command:0:3}\""
        command=${command:3}
        save typed
    done
    mac key 36
    for i in $(seq 40); do
        save works
        sleep 0.4
        pgrep -f -- '--cli' > /dev/null || break
    done
    sleep 1
    save done
done
ls "$out"/*.png | wc -l
pkill -x mac
exit 0
