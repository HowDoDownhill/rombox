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
if exist releases\gillcube-windows.zip del releases\gillcube-windows.zip
pushd build\windows
..\..\tools\7zip\windows\7za.exe a -tzip "..\..\releases\gillcube-windows.zip" gillcube.exe gillcube.console.exe gillcube.pck data_gillcube_* install_scripts tools
popd

echo.
echo Zipping Linux Release...
if exist releases\gillcube-linux.zip del releases\gillcube-linux.zip
pushd build\linux
..\..\tools\7zip\windows\7za.exe a -tzip "..\..\releases\gillcube-linux.zip" gillcube.x86_64 gillcube.sh gillcube.pck data_gillcube_* install_scripts tools
popd

:: Installs up to 1.6.48 look for the rombox zips and restart the rombox executable.
:: LegacyNameMigration moves those installs over.
echo.
echo Making the zips for installs under the old name...
pushd releases
copy /y gillcube-windows.zip rombox-windows.zip >nul
copy /y gillcube-linux.zip rombox-linux.zip >nul
..\tools\7zip\windows\7za.exe rn rombox-windows.zip gillcube.exe rombox.exe gillcube.console.exe rombox.console.exe gillcube.pck rombox.pck
..\tools\7zip\windows\7za.exe rn rombox-linux.zip gillcube.x86_64 rombox.x86_64 gillcube.sh rombox.sh gillcube.pck rombox.pck
popd

echo.
echo Release packages created successfully in the 'releases' folder!
echo You can now upload 'gillcube-windows.zip', 'gillcube-linux.zip', 'rombox-windows.zip' and 'rombox-linux.zip' to GitHub Releases.
pause
