@echo off
setlocal
cd /d "%~dp0"

:: Override with: set GODOT_BIN=C:\path\to\Godot_mono_console.exe before running.
:: Otherwise the first Godot found on PATH is used. Nothing is deleted until Godot is found.
if not defined GODOT_BIN (
    for %%N in (godot.exe godot-mono.exe godot4.exe Godot_v4.7.2-stable_mono_win64_console.exe Godot_v4.7.2-stable_mono_win64.exe) do (
        if not defined GODOT_BIN for /f "delims=" %%P in ('where %%N 2^>nul') do if not defined GODOT_BIN set "GODOT_BIN=%%P"
    )
)

if not defined GODOT_BIN (
    echo Could not find Godot. Set GODOT_BIN to the Godot 4.7.2 mono console executable and run again.
    goto :fail
)

set "GODOT_BIN=%GODOT_BIN:"=%"
if not exist "%GODOT_BIN%" (
    echo Godot not found at "%GODOT_BIN%". Set GODOT_BIN to the Godot 4.7.2 mono console executable.
    goto :fail
)

echo Using Godot: %GODOT_BIN%

:: The editor loads the app's code from its Debug build, and exports wrongly without it. A fresh
:: checkout has none.
dotnet build gillcube.csproj -c Debug -v quiet -nologo
if errorlevel 1 goto :fail

:: The .NET runtime folder is regenerated on every export. Clearing it first stops stale assemblies,
:: and the *.dll~RF*.TMP files Windows leaves when replacing a locked DLL, from reaching a release zip.

echo Exporting app to Windows...
if not exist build\windows mkdir build\windows
for /d %%D in ("build\windows\data_gillcube_*") do rmdir /s /q "%%D"
"%GODOT_BIN%" --headless --export-release "Windows Desktop" "build\windows\gillcube.exe"
if errorlevel 1 (
    echo Windows export failed.
    goto :fail
)
if not exist "build\windows\data_gillcube_windows_x86_64\GodotSharp.dll" (
    echo Windows export produced no .NET assemblies.
    goto :fail
)

echo Copying install_scripts and tools to Windows build...
xcopy "install_scripts" "build\windows\install_scripts" /E /I /Y /Q
if exist "build\windows\tools" rmdir /s /q "build\windows\tools"
xcopy "tools\7zip" "build\windows\tools\7zip" /E /I /Y /Q

echo Exporting game to Linux...
if not exist build\linux mkdir build\linux
for /d %%D in ("build\linux\data_gillcube_*") do rmdir /s /q "%%D"
"%GODOT_BIN%" --headless --export-release "Linux Desktop" "build\linux\gillcube.x86_64"
if errorlevel 1 (
    echo Linux export failed.
    goto :fail
)
if not exist "build\linux\data_gillcube_linuxbsd_x86_64\GodotSharp.dll" (
    echo Linux export produced no .NET assemblies.
    goto :fail
)

echo Copying SDL to the Windows build...
if exist "tools\sdl\windows\SDL3.dll" (
    copy /y "tools\sdl\windows\SDL3.dll" "build\windows\data_gillcube_windows_x86_64\SDL3.dll" >nul
) else (
    echo tools\sdl\windows is missing; this Windows build can only map controllers with an emulator's SDL3.dll.
)

echo Copying install_scripts and tools to Linux build...
xcopy "install_scripts" "build\linux\install_scripts" /E /I /Y /Q
if exist "build\linux\tools" rmdir /s /q "build\linux\tools"
xcopy "tools\7zip" "build\linux\tools\7zip" /E /I /Y /Q

:: Guests in a web browser reach a Linux host through MsQuic, which most Linux systems lack.
:: The library goes beside the .NET assemblies, where .NET looks for it first, and its license
:: files go in tools. It is kept out of git; tools\msquic\README.md says where it comes from.
if exist "tools\msquic\linux\libmsquic.so.2" (
    copy /y "tools\msquic\linux\libmsquic.so.2" "build\linux\data_gillcube_linuxbsd_x86_64\libmsquic.so.2" >nul
    if not exist "build\linux\tools\msquic\linux" mkdir "build\linux\tools\msquic\linux"
    copy /y "tools\msquic\linux\*.txt" "build\linux\tools\msquic\linux\" >nul
) else (
    echo tools\msquic\linux is missing; browsers cannot join a game hosted by this Linux build.
)

:: The macOS app keeps its data in Application Support, so install_scripts travels inside the
:: package as one zip. Godot skips folders holding a .gdignore, which install_scripts has.
echo Packing install_scripts for macOS...
if exist bundled rmdir /s /q bundled
mkdir bundled
pushd install_scripts
"%~dp0tools\7zip\windows\7za.exe" a -tzip "%~dp0bundled\install_scripts.zip" * -xr!.gdignore >nul
popd
if not exist "bundled\install_scripts.zip" (
    echo Packing install_scripts for macOS failed.
    goto :fail
)

echo Exporting app to macOS...
if not exist build\macos mkdir build\macos
if exist "build\macos\gillcube-macos.zip" del "build\macos\gillcube-macos.zip"
"%GODOT_BIN%" --headless --export-release "macOS" "build\macos\gillcube-macos.zip"
if errorlevel 1 (
    echo macOS export failed.
    goto :fail
)
if not exist "build\macos\gillcube-macos.zip" (
    echo macOS export produced no zip.
    goto :fail
)

echo Build complete!
if /i not "%~1"=="nopause" pause
exit /b 0

:fail
if /i not "%~1"=="nopause" pause
exit /b 1
