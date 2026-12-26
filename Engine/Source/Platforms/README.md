# Virgo Platform Targets & Export

Virgo targets **MonoGame DesktopGL** for desktop platforms and exposes catalog metadata in `Virgo.Project.Platforms.PlatformTargets`:

- `Windows` (`win-x64`) - Supported via `MonoGame.Framework.DesktopGL`
- `Linux` (`linux-x64`) - Supported via `MonoGame.Framework.DesktopGL`
- `MacOS` (`osx-x64`) - Supported via `MonoGame.Framework.DesktopGL`
- `Android` / `iOS` - Require dedicated mobile `.csproj` target projects and workloads
- `Web` - No browser WASM backend configured

Use `Tools\export-game.ps1` to build and export a game `.csproj` as a binary:

```powershell
powershell -ExecutionPolicy Bypass -File .\Tools\export-game.ps1 -Project ..\Project\MyGame\MyGame.csproj -Platform Windows
```
