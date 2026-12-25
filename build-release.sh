#!/bin/bash
set -e

echo "Building Release Packages..."

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$SCRIPT_DIR"

./build.sh

# "All resources" also packs files Git ignores, such as a library dump left in the checkout.
while IFS= read -r private; do
    if grep -aqF "$private" build/windows/rombox.pck build/linux/rombox.pck; then
        echo "Stopped: $private is not in Git but was packed into the build. Exclude it in export_presets.cfg."
        exit 1
    fi
done < <(git -c core.quotepath=off ls-files --others --ignored --exclude-standard -- '*.json' ':!:build' ':!:releases' ':!:tools' ':!:.godot' ':!:bios' ':!:roms' ':!:emulators' ':!:downloads' ':!:saves' | grep -v '^themes.json$')

echo
echo "Preparing release folder..."
mkdir -p releases

case "$(uname -s)" in
    MINGW*|MSYS*|CYGWIN*) SEVEN_ZIP="$SCRIPT_DIR/tools/7zip/windows/7za.exe" ;;
    Darwin*)              SEVEN_ZIP="$SCRIPT_DIR/tools/7zip/macOS/7zz" ;;
    *)                    SEVEN_ZIP="$SCRIPT_DIR/tools/7zip/linux/7zz" ;;
esac
chmod +x "$SEVEN_ZIP" 2>/dev/null || true

# Only the files listed below are packaged. The build folders also accumulate
# runtime data whenever the app is run in place for testing - config.cfg with
# live credentials, plus roms, bios, downloads, saves and caches - and zipping
# the folder wholesale shipped all of it. Keep this list in step with
# build-release.bat, and add new shipped files here rather than using a wildcard.

echo
echo "Zipping Windows Release..."
rm -f releases/rombox-windows.zip
(cd build/windows && "$SEVEN_ZIP" a -tzip "$SCRIPT_DIR/releases/rombox-windows.zip" \
    rombox.exe rombox.console.exe rombox.pck data_rombox_* install_scripts tools)

echo
echo "Zipping Linux Release..."
rm -f releases/rombox-linux.zip
(cd build/linux && "$SEVEN_ZIP" a -tzip "$SCRIPT_DIR/releases/rombox-linux.zip" \
    rombox.x86_64 rombox.sh rombox.pck data_rombox_* install_scripts tools)

echo
echo "Release packages created successfully in the 'releases' folder!"
echo "You can now upload 'rombox-windows.zip' and 'rombox-linux.zip' to GitHub Releases."
