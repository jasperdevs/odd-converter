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
"$program" convert "$work/tone.wav" --to mp3
"$program" convert "$work/picture.png" --to webp
"$program" convert "$work/table.csv" --to xlsx
"$(find "$data/parts" -name ffmpeg -type f)" -v error -f lavfi -i testsrc2=s=1280x720:r=30:d=6 -c:v mpeg4 -q:v 3 "$work/video.avi" < /dev/null
"$program" convert "$work/video.avi" --fit 500KB
check "converts sound" test -s "$work/tone.mp3"
check "converts pictures" test -s "$work/picture.webp"
check "converts tables" test -s "$work/table.xlsx"
check "converts videos to a size" test "$(wc -c < "$work/video.mp4")" -le 500000
check "says no with an exit code" bash -c "! '$program' convert '$work/nothing.png'"

# The app.
for n in 1 2 3; do
    from=$(now)
    "$program" --quit-when-shown | grep -q Shown
    echo "start $n: $(($(now) - from)) ms"
done
"$program" >> "$out/app.log" 2>&1 &
look 1-first-start 8
check "stays open" running
echo "memory: $(ps -axo rss=,comm= | awk '/OddConverter$/ { print int($1 / 1024) " MB" }' | tr '\n' ' ')"
"$program" "$work/picture.png" "$work/video.avi" "$work/tone.wav" # hands them to the one that is open
look 2-files 4
stop

# The right-click menu.
"$program" --file-menu on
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
"$program" --file-menu off
check "the menu is gone again" bash -c "! ls ~/Library/Services/*OddConverter* ~/.local/share/nautilus/scripts/*OddConverter* ~/.local/share/kio/servicemenus/oddconverter* 2> /dev/null | grep ."

# An update, from a server on this machine.
(cd "$updates" && python3 -m http.server 8765 > /dev/null 2>&1) &
server=$!
sleep 2
before=$(cksum < "$program")
ODDCONVERTER_UPDATES=http://127.0.0.1:8765 "$program" --quit-when-updated >> "$out/app.log" 2>&1 || failed=1
for _ in $(seq 60); do pgrep -f 'UpdateMac|UpdateNix|squashfs-root/usr/bin/Update' > /dev/null || break; sleep 1; done
sleep 3
kill $server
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

cp -R "$data/logs" "$out/logs" 2> /dev/null || true
cat "$data"/logs/*.log 2> /dev/null | grep -E 'ERROR|WARN' || true
exit $failed
