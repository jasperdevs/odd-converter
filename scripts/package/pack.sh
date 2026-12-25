#!/usr/bin/env bash
# Builds OddConverter for one system and makes what people download, and the files automatic updates use.
#
#   scripts/package/pack.sh <system> [folder for the result]
#
# Systems: win-x64, win-arm64, linux-x64, linux-arm64, osx-arm64, osx-x64. Those for Windows are made on Windows (in Git
# Bash), those for macOS on a Mac. Needs the .NET SDK and "dotnet tool install -g vpk --version 0.0.1298".
#
# With AS=<version> it packs what was built before once more under another number, to try an update with it.
# Without a certificate a Mac asks people to allow OddConverter in System Settings. To sign, set MAC_SIGN_APP and
# MAC_NOTARY_PROFILE as OddSnap's scripts/desktop/pack.sh explains. The same for Windows with WIN_SIGN_PARAMS.
set -euo pipefail

rid=${1:?which system: win-x64, win-arm64, linux-x64, linux-arm64, osx-arm64 or osx-x64}
cd "$(dirname "$0")/../.."
out=${2:-artifacts/$rid}
version=${AS:-$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props | head -1)}
work=artifacts/build-$rid
processor=${rid#*-}

mkdir -p "$out"
if [ -z "${AS:-}" ]; then
    if [ -e "$work" ]; then
        echo "$work is from an earlier build. Remove it first." >&2
        exit 1
    fi
    case $rid in
    win-*)
        # The command line goes beside the app, so both use the same parts.
        dotnet publish src/OddConverter.Cli -c Release -r "$rid" --no-self-contained -p:PublishReadyToRun=true -p:DebugType=none -o "$work/publish"
        dotnet publish src/OddConverter -c Release -r "$rid" -o "$work/publish"
        ;;
    *) dotnet publish src/OddConverter.Desktop -c Release -r "$rid" --self-contained -p:DebugType=none -o "$work/publish" ;;
    esac
    cp -R LICENSE THIRD-PARTY-NOTICES.md licenses "$work/publish/"
fi

options=(--packId JasperDevs.OddConverter --packVersion "$version" --packTitle OddConverter --packAuthors jasperdevs
    --channel "$rid" --runtime "$rid" --releaseNotes docs/CHANGELOG.md --outputDir "$out")

case $rid in
win-*)
    # Setup and updates install .NET when it is missing.
    vpk pack "${options[@]}" --packDir "$work/publish" --mainExe OddConverter.exe --icon src/OddConverter/Assets/oddconverter.ico \
        --framework "net10.0-$processor-desktop" ${WIN_SIGN_PARAMS:+--signParams "$WIN_SIGN_PARAMS"}
    mv "$out"/*-Setup.exe "$out/App-OddConverter-Setup-$processor.exe"
    mv "$out"/*-Portable.zip "$out/App-OddConverter-Portable-$processor.zip"
    ;;
linux-*)
    # What starts an AppImage. The one that vpk has needs libfuse2, which newer systems lack, so that nothing would happen.
    case $rid in
    linux-x64) start=x86_64 sum=2fca8b443c92510f1483a883f60061ad09b46b978b2631c807cd873a47ec260d ;;
    *) start=aarch64 sum=00cbdfcf917cc6c0ff6d3347d59e0ca1f7f45a6df1a428a0d6d8a78664d87444 ;;
    esac
    curl -fsSL --retry 5 -o "$work/runtime" "https://github.com/AppImage/type2-runtime/releases/download/20251108/runtime-$start"
    echo "$sum  $work/runtime" | sha256sum -c -
    cp "$work/runtime" "$(dirname "$(command -v vpk)")/.store/vpk/0.0.1298/vpk/0.0.1298/vendor/appimagekit-runtime-$start"
    vpk '[linux]' pack "${options[@]}" --packDir "$work/publish" --mainExe OddConverter --icon src/OddConverter.Desktop/Assets/oddconverter.png --categories 'Utility;Graphics;AudioVideo'
    mv "$out"/*.AppImage "$out/App-OddConverter-Linux-$processor.AppImage"
    ;;
osx-*)
    app=$work/OddConverter.app
    if [ ! -d "$app" ]; then
        mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
        cp -R "$work/publish/." "$app/Contents/MacOS/"
        # macOS gives its newest look only to programs that say they were made for it. The first number is the oldest it starts on.
        vtool -set-build-version macos 12.0 26.0 -replace -output "$app/Contents/MacOS/OddConverter" "$app/Contents/MacOS/OddConverter"
        cp src/OddConverter.Desktop/Assets/oddconverter.icns "$app/Contents/Resources/"
    fi
    sed "s/@VERSION@/$version/" scripts/package/Info.plist > "$app/Contents/Info.plist"
    # "-" signs without a certificate, so that the program runs under the same rules everywhere.
    options+=(--mainExe OddConverter --noInst --signAppIdentity "${MAC_SIGN_APP:--}" --signEntitlements scripts/package/OddConverter.entitlements)
    [ -z "${MAC_NOTARY_PROFILE:-}" ] || options+=(--notaryProfile "$MAC_NOTARY_PROFILE")
    [ -z "${MAC_KEYCHAIN:-}" ] || options+=(--keychain "$MAC_KEYCHAIN")
    vpk pack "${options[@]}" --packDir "$app"

    # The download: a disk image with OddConverter and the Applications folder to drag it to.
    contents=$work/image-$version
    mkdir "$contents"
    mv "$out"/*-Portable.zip "$work/portable-$version.zip"
    ditto -x -k "$work/portable-$version.zip" "$contents"
    ln -s /Applications "$contents/Applications"
    image=$out/App-OddConverter-Mac-$processor.dmg
    hdiutil create -volname OddConverter -srcfolder "$contents" -fs HFS+ -format ULFO -ov "$image"
    if [ -n "${MAC_SIGN_APP:-}" ]; then
        codesign --sign "$MAC_SIGN_APP" --timestamp ${MAC_KEYCHAIN:+--keychain "$MAC_KEYCHAIN"} "$image"
    fi
    if [ -n "${MAC_NOTARY_PROFILE:-}" ]; then
        xcrun notarytool submit "$image" --wait --keychain-profile "$MAC_NOTARY_PROFILE" ${MAC_KEYCHAIN:+--keychain "$MAC_KEYCHAIN"}
        xcrun stapler staple "$image"
    fi
    ;;
*)
    echo "There is no package for $rid." >&2
    exit 1
    ;;
esac

# Named after the app and not its id. The list of updates has to say the same.
full=OddConverter-Update-$version-$rid-full.nupkg
before=$(basename "$(ls "$out"/*-full.nupkg | grep -F -- "$version" | head -1)")
if [ "$before" != "$full" ]; then
    mv "$out/$before" "$out/$full"
    list=$(sed "s/$before/$full/g" "$out/releases.$rid.json")
    printf '%s' "$list" > "$out/releases.$rid.json"
fi
ls -l "$out"
