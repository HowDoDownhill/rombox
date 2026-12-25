@echo off
cd /d "%~dp0"
echo Building Release Packages...

:: Run the existing build script
call "%~dp0build.bat" nopause
if errorlevel 1 (
    echo Build failed; no release packages were made.
    pause
    exit /b 1
)

echo.
echo Preparing release folder...
if not exist releases mkdir releases

:: Only the files listed below are packaged. The build folders also accumulate
:: runtime data whenever the app is run in place for testing - config.cfg with
:: live credentials, plus roms, bios, downloads, saves and caches - and zipping
:: the folder wholesale shipped all of it. Add new shipped files here rather
:: than switching back to a wildcard.

echo.
echo Zipping Windows Release...
if exist releases\rombox-windows.zip del releases\rombox-windows.zip
pushd build\windows
..\..\tools\7zip\windows\7za.exe a -tzip "..\..\releases\rombox-windows.zip" rombox.exe rombox.console.exe rombox.pck data_rombox_* install_scripts tools
popd

echo.
echo Zipping Linux Release...
if exist releases\rombox-linux.zip del releases\rombox-linux.zip
pushd build\linux
..\..\tools\7zip\windows\7za.exe a -tzip "..\..\releases\rombox-linux.zip" rombox.x86_64 rombox.sh rombox.pck data_rombox_* install_scripts tools
popd

echo.
echo Release packages created successfully in the 'releases' folder!
echo You can now upload 'rombox-windows.zip' and 'rombox-linux.zip' to GitHub Releases.
pause
