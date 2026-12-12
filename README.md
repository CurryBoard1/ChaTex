# ChaTex

ChaTex is a Windows desktop editor (WPF, .NET 10) for writing and running local Luau scripts.

## Features
- AvalonEdit code editor with line numbers
- Multiple editor tabs
- Open, save, save as and clear
- Script workspace at `Documents\ChaTex\Scripts`
- Output console with captured stdout/stderr
- Runs scripts with the official standalone Luau CLI (`luau.exe`) in a separate process, with a 10-second timeout

## Requirements
- Windows
- .NET 10 SDK
- `luau.exe` from the official releases: https://github.com/luau-lang/luau/releases

## Build and run
```powershell
dotnet restore
dotnet build
dotnet run
```

## Luau runtime
ChaTex looks for `luau.exe` automatically in:
1. The app's own folder
2. `Documents\Luau\luau.exe`

You can also pick it with **Select luau.exe...**. The chosen path is saved in `%AppData%\ChaTex\runtime-path.txt`.

## Scope
ChaTex only runs local `.lua`/`.luau` files with the standalone Luau CLI. It does not attach to, inject into or modify Roblox or any other process. The timeout is a reliability measure, not a security sandbox: do not run untrusted scripts.
