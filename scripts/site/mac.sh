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

defaults write -g AppleInterfaceStyle Dark
osascript -e 'tell application "System Events" to tell appearance preferences to set dark mode to true'
defaults write com.apple.dock autohide -bool true
defaults write com.apple.finder CreateDesktop -bool false
killall Dock Finder
mac ground &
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
    set bounds of shown to {110, 60, 870, 540}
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
mac take "$out" finder-files Finder
# The menu is another one with every macOS, so its last entries are all opened: up, and then to the right.
for n in 1 2 3 4 5; do
    mac click 370 230
    sleep 2
    [ $n = 1 ] && mac take "$out" finder-menu Finder
    for i in $(seq $n); do mac key 126; done
    mac key 124
    sleep 2
    mac take "$out" "finder-up$n" Finder
    mac key 125
    sleep 1
    mac take "$out" "finder-up$n-down" Finder
    mac key 53 53 53
    sleep 1
done
"$program" --cli settings file-menu off
osascript -e 'tell application "Finder" to close every window'

# The terminal, while two commands are typed and work.
trip=/Users/Shared/Trip
mkdir -p "$trip/Photos"
for n in 1 2 3 4; do cp "$out/in/Summer/IMG_300$n.heic" "$trip/Photos/"; done
cp "$out/in/Birthday party.mov" "$trip/Party.mov"
cat > "$work/show.sh" <<SHOW
#!/bin/bash
cd "$trip"
export ODDCONVERTER_FFMPEG="${ODDCONVERTER_FFMPEG:-}"
oddconverter() { "$program" --cli "\$@"; }
run() {
    printf 'Trip %% '
    sleep 0.6
    for ((i = 0; i < \${#1}; i++)); do printf '%s' "\${1:i:1}"; sleep 0.09; done
    sleep 0.5
    echo
    eval "\$1"
    echo
}
printf '\e]0;Trip\a\e[H\e[2J\e[3J'
sleep 3
touch "$work/begins"
run "oddconverter Photos --to jpg"
run "oddconverter Party.mov --fit 10MB"
printf 'Trip %% '
sleep 1
touch "$work/ends"
sleep 60
SHOW
chmod +x "$work/show.sh"
mac terminal "$work/OddConverter.terminal" "$work/show.sh"
open "$work/OddConverter.terminal"
for i in $(seq 60); do [ -e "$work/begins" ] && break; sleep 0.5; done
for i in $(seq -w 0 400); do
    mac take "$out" "terminal-$i" Terminal
    [ -e "$work/ends" ] && break
done
ls "$out" | grep -c "finder-\|terminal-"
kill %1
exit 0
