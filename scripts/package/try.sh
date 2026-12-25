#!/usr/bin/env bash
# Uses the packaged OddConverter as somebody new would, then updates it, and takes pictures of what it shows. For
# Actions, on a machine without anybody's files.
#
#   scripts/package/try.sh <program> <folder with a newer version> <folder for the pictures>
set -euo pipefail

program=$(realpath "$1")
updates=$(realpath "$2")
mkdir -p "$3"
out=$(realpath "$3")
work=$(mktemp -d)
if [ "$(uname)" = Darwin ]; then
    data="$HOME/Library/Application Support/OddConverter"
    look() { sleep "$2"; screencapture -x "$out/$1.png"; }
    now() { perl -MTime::HiRes=time -e 'printf "%d", time*1000'; }
else
    data=${XDG_CONFIG_HOME:-$HOME/.config}/OddConverter
    look() { sleep "$2"; import -window root "$out/$1.png"; }
    now() { date +%s%3N; }
fi
if [ -e "$data" ]; then
    echo "OddConverter is already in use here: $data" >&2
    exit 1
fi
failed=0
check() { if "${@:2}"; then echo "ok    $1"; else echo "FAILED $1"; failed=1; fi; }
stop() { pkill -x OddConverter || true; sleep 1; }
running() { pgrep -x OddConverter > /dev/null; }

# The command line. The first sound downloads FFmpeg, as it does for everybody.
python3 - "$work" <<'PY'
import math, struct, sys, wave
with wave.open(sys.argv[1] + "/tone.wav", "wb") as tone:
    tone.setparams((1, 2, 44100, 0, "NONE", ""))
    tone.writeframes(b"".join(struct.pack("<h", int(9000 * math.sin(i / 16))) for i in range(88200)))
PY
cp assets/oddconverter-square.png "$work/picture.png"
printf 'a,b\n1,2\n' > "$work/table.csv"
"$program" --cli "$work/tone.wav" --to mp3
"$program" --cli "$work/picture.png" --to webp
"$program" --cli "$work/table.csv" --to xlsx
"$(find "$data/parts" -name ffmpeg -type f)" -v error -f lavfi -i testsrc2=s=1280x720:r=30:d=6 -c:v mpeg4 -q:v 3 "$work/video.avi" < /dev/null
"$program" --cli "$work/video.avi" --fit 500KB
check "converts sound" test -s "$work/tone.mp3"
check "converts pictures" test -s "$work/picture.webp"
check "converts tables" test -s "$work/table.xlsx"
check "converts videos to a size" test "$(wc -c < "$work/video.mp4")" -le 500000
check "says no with an exit code" bash -c "! '$program' --cli '$work/nothing.png'"
check "needs no screen" env -u DISPLAY -u WAYLAND_DISPLAY "$program" --cli formats "$work/picture.png"

# The app.
for n in 1 2 3; do
    from=$(now)
    "$program" --quit-when-shown "$work/picture.png" | grep -q Shown # with a file, the main window comes first
    echo "start $n: $(($(now) - from)) ms"
done
"$program" >> "$out/app.log" 2>&1 &
look 1-first-start 8
check "stays open" running
echo "memory: $(ps -axo rss=,comm= | awk '/OddConverter$/ { print int($1 / 1024) " MB" }' | tr '\n' ' ')"
"$program" "$work/picture.png" "$work/video.avi" "$work/tone.wav" # hands them to the one that is open
look 2-files 4
stop

# The first start made the command, and left the files of the shell alone.
check "the first start makes the command" test -x ~/.local/bin/oddconverter
check "changes no file without a question" bash -c "! grep -qs '# OddConverter' ~/.bashrc ~/.zshrc ~/.zprofile ~/.bash_profile ~/.profile"
"$program" --cli settings terminal on
check "knows that it is in the terminal" test "$("$program" --cli settings terminal)" = on
if [ "$(uname)" = Darwin ]; then new=(-lic); else new=(-ic); fi
terminal() { "${SHELL:-/bin/bash}" "${new[@]}" "cd '$work' && $1"; }
check "every new terminal knows oddconverter" terminal 'oddconverter --version'
check "takes wildcards" terminal 'oddconverter "*.png" --to jpg && test -s picture.jpg'
check "reads and writes pipes" terminal 'cat picture.png | oddconverter - --to jpg > piped.jpg && cmp piped.jpg picture.jpg'
check "answers in JSON" terminal 'oddconverter picture.png --to bmp --json | python3 -c "import json, sys; assert json.loads(sys.stdin.readline())[\"state\"] == \"converted\""'
check "a pipe that closes is no problem" terminal 'oddconverter formats | head -1'
check "knows settings" terminal 'oddconverter settings remove-location on && test "$(oddconverter settings remove-location)" = on && oddconverter settings remove-location off'
check "says where help is" terminal 'oddconverter about | grep -q discord.gg'
for shell in bash zsh fish; do check "completions for $shell" terminal "oddconverter completions $shell | grep -q remove-location"; done
# Ctrl+C, as a terminal sends it. What a shell starts beside it doesn't hear that, so Python starts it.
"$(find "$data/parts" -name ffmpeg -type f)" -v error -f lavfi -i testsrc2=s=1920x1080:r=30:d=60 -c:v mpeg4 -q:v 3 "$work/long.avi" < /dev/null
stops() {
    python3 - ~/.local/bin/oddconverter "$work" <<'PY'
import os, signal, subprocess, sys, time
run = subprocess.Popen([sys.argv[1], "long.avi", "--to", "webm", "--codec", "av1"], cwd=sys.argv[2], start_new_session=True)
time.sleep(6)
assert run.poll() is None, "it was done before"
os.killpg(run.pid, signal.SIGINT)
code = run.wait(30)
left = [name for name in os.listdir(sys.argv[2]) if name.startswith(".oddconverter-") or name == "long.webm"]
print("ended with", code, "and left", left)
sys.exit(code != 130 or bool(left))
PY
}
check "stops cleanly" stops
rm "$work/long.avi"
"$program" --cli open "$work/picture.png"
look 3-from-terminal 8
check "opens the window from a terminal" running
stop

# The right-click menu.
"$program" --cli settings file-menu on
check "the menu is on" test "$("$program" --cli settings file-menu)" = on
if [ "$(uname)" = Darwin ]; then
    flow="$HOME/Library/Services/Convert with OddConverter.workflow"
    check "Quick Action is well made" plutil -lint "$flow/Contents/Info.plist" "$flow/Contents/document.wflow"
    automator -i "$work/picture.png" "$flow" || failed=1
    look 3-from-menu 8
    check "Quick Action opens it" running
else
    "$HOME/.local/share/nautilus/scripts/Convert with OddConverter" "$work/picture.png" >> "$out/app.log" 2>&1 &
    look 3-from-menu 8
    check "menu of Files opens it" running
    check "menu for the others is well made" desktop-file-validate "$HOME/.local/share/applications/oddconverter-files.desktop"
fi
stop
"$program" --cli settings file-menu off
check "the menu is gone again" bash -c "! ls ~/Library/Services/*OddConverter* ~/.local/share/nautilus/scripts/*OddConverter* ~/.local/share/kio/servicemenus/oddconverter* 2> /dev/null | grep ."

# An update, from a server on this machine.
(cd "$updates" && python3 -m http.server 8765 > /dev/null 2>&1) &
server=$!
for _ in $(seq 60); do curl -s -o /dev/null http://127.0.0.1:8765 && break; sleep 1; done
# The app updates itself, and later a copy of the old one is updated from the terminal.
if [ "$(uname)" = Darwin ]; then
    cp -R "$(dirname "$program")/../.." "$work/Copy.app"
    copy=$work/Copy.app/Contents/MacOS/OddConverter
else
    cp "$program" "$work/Copy.AppImage"
    copy=$work/Copy.AppImage
fi
before=$(cksum < "$program")
ODDCONVERTER_UPDATES=http://127.0.0.1:8765 "$program" --quit-when-updated >> "$out/app.log" 2>&1 || failed=1
for _ in $(seq 60); do pgrep -f 'UpdateMac|UpdateNix|squashfs-root/usr/bin/Update' > /dev/null || break; sleep 1; done
sleep 3
if [ "$(uname)" = Darwin ]; then
    check "is the newer version" grep -q 99.0.0 "$(dirname "$program")/../Info.plist"
    # What macOS looks at before it runs them. The signatures of the .dll files get lost in an update, and nothing asks for those.
    signed() { for file in "$program" "$(dirname "$program")"/*.dylib; do codesign --verify --ignore-resources "$file" || return 1; done; }
    check "is signed after the update" signed
else
    check "is the newer version" test "$before" != "$(cksum < "$program")"
fi
"$program" --quit-when-shown | grep -q Shown || failed=1
"$program" >> "$out/app.log" 2>&1 &
look 4-updated 8
check "runs after the update" running
stop

# The copy still is the old version.
before=$(cksum < "$copy")
ODDCONVERTER_UPDATES=http://127.0.0.1:8765 "$copy" --cli update --check | grep -q 99.0.0 && echo "ok    finds the update from a terminal" || failed=1
ODDCONVERTER_UPDATES=http://127.0.0.1:8765 "$copy" --cli update || failed=1
for _ in $(seq 60); do pgrep -f 'UpdateMac|UpdateNix|squashfs-root/usr/bin/Update' > /dev/null || break; sleep 1; done
sleep 3
if [ "$(uname)" = Darwin ]; then
    check "updates from a terminal" grep -q 99.0.0 "$work/Copy.app/Contents/Info.plist"
else
    check "updates from a terminal" test "$before" != "$(cksum < "$copy")"
fi
kill $server

"$program" --cli settings terminal off
check "the command is gone again" bash -c "! test -e ~/.local/bin/oddconverter && ! grep -qs '# OddConverter' ~/.bashrc ~/.zshrc ~/.zprofile ~/.bash_profile ~/.profile"

cp -R "$data/logs" "$out/logs" 2> /dev/null || true
cat "$data"/logs/*.log 2> /dev/null | grep -E 'ERROR|WARN' || true
exit $failed
