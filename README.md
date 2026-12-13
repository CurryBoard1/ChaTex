# ChaTex

ChaTex is a Windows desktop editor (WPF, .NET 10) for writing and running local Luau scripts.

## Features
- AvalonEdit code editor with line numbers
- Multiple editor tabs
- Open, save, save as and clear
- Script workspace at `Documents\ChaTex\Scripts`
- Output console with captured stdout/stderr
- Copy output: **Copiar** button (selection, or everything if nothing is selected), Ctrl+C / Ctrl+A on the output, right-click menu (copy all, copy only errors, save to file)
- Everything shown in the output is also saved to `%AppData%\ChaTex\logs\salida.log`; unexpected app errors go to `%AppData%\ChaTex\logs\errores.log`
- Clear messages when Windows blocks `luau.exe` (Smart App Control, antivirus) or when a DLL is missing (Visual C++ Redistributable)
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

The project uses `<UseAppHost>false</UseAppHost>` (Smart App Control blocks an unsigned `ChaTex.exe`), so **no `ChaTex.exe` is generated**: only `ChaTex.dll`. Run it with `dotnet run`, or publish with the VS Code task "ChaTex: publicar" and start it with `dotnet "%LOCALAPPDATA%\ChaTex\app\ChaTex.dll"`.

## Luau runtime
ChaTex looks for `luau.exe` automatically in:
1. `%AppData%\ChaTex\runtime\luau.exe` (recommended: survives `dotnet clean` and re-publishing)
2. The app's own folder
3. `Documents\Luau\luau.exe`

You can also pick it with **Select luau.exe...**. The chosen path is saved in `%AppData%\ChaTex\runtime-path.txt`.

## Troubleshooting
- **`attempt to index nil with 'GetService'`** (or `workspace`, `Instance`, `Players`...): those are Roblox APIs. The standalone Luau CLI only has the Luau standard library.
- **`require("./module")`** works for saved scripts (they run from their own folder). Unsaved scripts run from `%TEMP%`, so relative requires can't find your modules until you save.
- On a timeout, the last lines printed by the script may be missing: `luau.exe` buffers its output and the buffer is lost when the process is killed.
- **"No se pudo iniciar luau.exe ... (código Win32 45xx)"**: Smart App Control / App Control blocked `luau.exe` because it is not digitally signed.
- **"Falló con código -1073741515 (0xC0000135)"**: install Microsoft Visual C++ Redistributable 2015-2022 (x64); `luau.exe` needs `MSVCP140.dll` and `VCRUNTIME140.dll`.

## Scope
ChaTex only runs local `.lua`/`.luau` files with the standalone Luau CLI. It does not attach to, inject into or modify Roblox or any other process. The timeout is a reliability measure, not a security sandbox: do not run untrusted scripts.
