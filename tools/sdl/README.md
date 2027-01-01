# SDL for mapping controllers

**Map a Controller** has to see a controller's own buttons. Godot has SDL built in and shows only the
buttons after its own mappings, so GillCube loads a second copy (`scripts/input/JoystickReader.cs`).

The binary is kept out of git. The platform folder is filled by hand.

## Windows

Folder: `tools/sdl/windows/`. `build.sh` and `build.bat` copy `SDL3.dll` into the Windows build's
`data_gillcube_windows_x86_64` folder.

The copy in use is SDL 3.4.18, taken from PCSX2's Windows release (SHA-256
`f4be128a61af45a1d74cd5e438a417c280856af5be282145f8707eef6bc222bf`). SDL's own
builds at https://github.com/libsdl-org/SDL/releases work too. Without the file GillCube uses the
copy that an installed emulator brings.

SDL is under the zlib license, which asks for nothing in a program that only includes the binary.

## Linux

GillCube uses the system's `libSDL3.so.0` (`sdl3` on Arch). Without it, mapping says that SDL3 is missing
and everything else works.
