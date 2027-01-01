#!/bin/bash
set -e

echo "Building Release Packages..."

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$SCRIPT_DIR"

./build.sh

# "All resources" also packs files Git ignores, such as a library dump left in the checkout.
while IFS= read -r private; do
    if grep -aqF "$private" build/windows/gillcube.pck build/linux/gillcube.pck; then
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
rm -f releases/gillcube-windows.zip
(cd build/windows && "$SEVEN_ZIP" a -tzip "$SCRIPT_DIR/releases/gillcube-windows.zip" \
    gillcube.exe gillcube.console.exe gillcube.pck data_gillcube_* install_scripts tools)

echo
echo "Zipping Linux Release..."
rm -f releases/gillcube-linux.zip
(cd build/linux && "$SEVEN_ZIP" a -tzip "$SCRIPT_DIR/releases/gillcube-linux.zip" \
    gillcube.x86_64 gillcube.sh gillcube.pck data_gillcube_* install_scripts tools)

# Installs up to 1.6.48 look for the rombox zips and restart the rombox executable. These are the same
# builds with the executable and .pck under the old name; LegacyNameMigration moves the install over.
echo
echo "Making the zips for installs under the old name..."
(cd releases
rm -f rombox-windows.zip rombox-linux.zip
cp gillcube-windows.zip rombox-windows.zip
cp gillcube-linux.zip rombox-linux.zip
"$SEVEN_ZIP" rn rombox-windows.zip gillcube.exe rombox.exe gillcube.console.exe rombox.console.exe gillcube.pck rombox.pck
"$SEVEN_ZIP" rn rombox-linux.zip gillcube.x86_64 rombox.x86_64 gillcube.sh rombox.sh gillcube.pck rombox.pck)

echo
echo "Release packages created successfully in the 'releases' folder!"
echo "You can now upload 'gillcube-windows.zip', 'gillcube-linux.zip', 'rombox-windows.zip' and 'rombox-linux.zip' to GitHub Releases."
