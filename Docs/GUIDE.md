# Virgo Engine User Guide (v1.1.0)

This guide covers the architecture, project setup, tooling, and core APIs of **Virgo Engine** for building 2D and 3D games.

---

## 1. Architecture & Directory Layout

- **Framework Layer** (`Engine/Source/Framework/`): Low-level MonoGame DesktopGL host, RHI (`RenderHardwareInterface.cs`), OpenGL bindings (`GLMeshPipeline.cs`, `GLPostProcessTarget.cs`, `glslShaderProgram.cs`), and `DynamicLibrary.cs`.
- **Engine Core Layer** (`Engine/Source/Content/Core/` and `Engine/Source/Content/AI/`):
  - **ECS**: `World.cs`, `Entity.cs`, `Components.cs`, `MovementSystem.cs`, `CombatSystems.cs`
  - **Graphics**: `SpriteRenderer2D.cs`, `SceneRenderer3D.cs`, `Camera2D.cs`, `Camera3D.cs`, `TrueTypeFont.cs`, `PostProcessPipeline.cs`, `Particles.cs`
  - **Assets & DLC**: `ResourceArchive.cs` (VGPK), `DLCPackageManager.cs`, `AssetLoader.cs`, `AssetRegistry.cs`, `AssetStreamingService.cs`, `AssetHotReloader.cs`
  - **AI & Navigation**: `INavigationService.cs`, `NavigationService.cs` (backed by DotRecast Recast/Detour), `NavPolygon.cs`, `NavMesh.cs`, `AIAgentSystem.cs`, `BehaviorTree.cs`
  - **Audio, Input, Physics, State**: `AudioEngine.cs`, `OggAudioStream.cs`, `InputManager.cs`, `JoltPhysicsWorld.cs`, `Raycaster.cs`, `StateMachine.cs`, `SaveSystem.cs`, `EngineConfigIni.cs`, `DataConfigLoader.cs`
- **Runtime Layer** (`Runtime/`): `RuntimeHost.cs`, `Scene.cs`, `SceneDocument.cs`, `SceneSaveSerializer.cs`, `Scripting.cs`, `LuaScripting.cs`, `GridLevelLoader.cs`, `ProceduralMazeGenerator.cs`, `PerformanceMonitor.cs`
- **Tools & Hub** (`Tools/`, `Hub/`, `Editor/`):
  - `Tools/ProjectHome/` - Project & Editor version manager (scans `manifest.json` projects and `Hub/Editor/<version>/`)
  - `Tools/Launcher/` - Native Win32 launcher (`VirgoLauncher.exe`, console hidden unless `--debug`/`--console`)
  - `Tools/CrashMonitor/` & `Tools/CrashReporterUI/` - Out-of-process crash monitoring and dump reporting (`CrashReporter.exe`)
  - `Tools/ResourcePacker/` - Packs game assets into VGPK `.pak` bundles with SHA-256 verification
  - `Tools/Version/` - Rust FFI version control module (`VersionControl.rs`)
  - `Editor/` - ImGui scene editor (`VirgoEditor.cs`, `ImGuiEditorShell.cs`, `ViewportCamera.cs`)

---

## 2. Running ProjectHome, Editor, and Verification

### Launch ProjectHome
```powershell
dotnet run --project Virgo\Tools\ProjectHome\ProjectHome.csproj
```
`ProjectHome` discovers engine installs in `Virgo\Hub\Editor\` and scans game projects via `manifest.json`.

### Launch Virgo Scene Editor
```powershell
dotnet restore Virgo\Virgo.csproj
dotnet run --project Virgo\Virgo.csproj
```
Editor shortcuts:
- `N` - Add entity
- Arrow keys - Move selected entity
- `PageUp` / `PageDown` - Adjust depth
- `Tab` - Toggle 2D / 3D mode
- `Delete` - Remove selected entity
- `Ctrl+S` / `Ctrl+O` - Save and load `scene.json`

### Run Rendering & Engine Verification
```powershell
dotnet build Virgo\Tests\Rendering\glsl3DPipeline\glsl3DPipeline.csproj
dotnet run --project Virgo\Tests\Rendering\glsl3DPipeline\glsl3DPipeline.csproj --no-build -- --auto-close
powershell -ExecutionPolicy Bypass -File Virgo\Tools\verify-virgo.ps1
python Virgo\Tools\Python\verify_virgo.py --build
```

---

## 3. Game Project Setup (`manifest.json`)

Each game lives in its own folder (e.g. `Project\`) and references `Virgo.Engine.csproj`.

### `manifest.json` Fields
- `name`, `codename`, `executableName`, `version`, `engineVersion`
- `buildProject`: `.csproj` file name
- `assetsDirectory`: source assets directory
- `font`: default `.ttf` font in `Data\Fonts\`
- `saveExtension`: save slot extension (default `.sav`)
- `enablePhysics3D`: `false` by default (only bundles `VirgoJolt.dll` for 3D games)
- `enableLuaScripting`: `false` by default (opt-in Lua 5.5 sandboxed bridge)
- `encryptResources`: packs assets into `Data\Resource\resources.pak`

### Export Binary Layout
```powershell
powershell -ExecutionPolicy Bypass -File Virgo\Tools\export-game.ps1 -Manifest Project\manifest.json -Platform Windows
```
Output layout:
- `<ExecutableName>.exe` + `CrashReporter.exe` + `config.ini`
- `Data\Managed\` - Managed runtime binaries and native dependencies
- `Data\Resource\` - Packed VGPK resource archive (`resources.pak`)
- `Data\Save\` - Portable save slots (`Save0.sav`, etc.)
- `Data\Logs\` - Minidumps (`.dmp`) and crash report `.zip` bundles
- `Engine\Shaders\GLSL\` - Engine GLSL 450 shaders

---

## 4. Core API Overview

### Top-Level Facade (`using VirgoEngine;`)
For concise game scripts similar to `UnityEngine`, import `using VirgoEngine;` to access `Application`, `Time`, `Debug`, `Mathf`, `ECS`, `Graphics`, `Audio`, `Input`, `Physics`, `Resources`, `Saves`, `Diagnostics`, and `Navigation`.

### ECS (`Virgo.Core.ECS`)
- Create and manage entities via `World` (`Entity.None` for null entity, `world.Create()`, `world.Set<T>`, `world.TryGet<T>`, `world.GetRef<T>`).
- `World.TryGet<T>` returns a struct copy; write modified structs back with `world.Set(entity, comp)` or use `world.GetRef<T>`.
- `World.ForEach` safely snapshots entity IDs so destroying entities during iteration never skips swap-moved entities.

### 2D, Fonts, and 3D Graphics (`Virgo.Core.Graphics`)
- `SpriteRenderer2D`: Immediate sprite & primitive batcher (`Begin`, `DrawSprite`, `DrawText`, `End`).
- `TrueTypeFont`: Runtime `.ttf` atlas rasterizer using premultiplied alpha (`BlendState.AlphaBlend`) with ASCII + Thai (`0x0E01..0x0E5B`) glyph support.
- `SpriteAnimationLibrary`: Loads JSON animation manifests or binary `DTAS` `.asset` clips (`LoadFromAssetDirectory`, `LoadFromArchiveAssets`).
- `SceneRenderer3D`: GLSL 450 core 3D renderer with shadow mapping, directional lights, albedo textures, and `PostProcessPipeline`.

### Navigation (`Virgo.AI.Navigation`)
- `INavigationService` / `NavigationService` (powered by **DotRecast** Recast + Detour) builds 3D NavMeshes from triangle geometry (`BuildFromMesh`) or grids (`BuildFromGrid`) and performs `TryFindPath`, `SampleClosestPoint`, and `Raycast`.
- Integrated into `RuntimeHost.Navigation` and `AIAgentSystem`.

### DLC `.pak` Mounting (`Virgo.Core.Assets.DLCPackageManager`)
- Mounts base `.pak` and layered DLC `.pak` / `.vgpk` archives (`MountBaseArchive`, `MountDlcPak`, `MountDirectory`).
- Reads `dlc_manifest.json` inside each `.pak`, validates `MinEngineVersion`, `RequiredEntries`, `ContentSha256`, and per-entry SHA-256 hashes, and resolves overrides by descending `Priority`.

### Gameplay Scripting (`Virgo.Runtime`)
- **Primary**: C# `IVirgoScript` / `ScriptSystem` with `ScriptSandboxPolicy` capability checks and callback budgets.
- **Optional Lua 5.5** (`LuaScriptHost`, default OFF): Exposes only `Virgo.Entity`, `Virgo.World`, and `Virgo.Gameplay`, enforces instruction budgets, runs on the main simulation thread, and mutates ECS state strictly through `ScriptCommandBuffer` (`RuntimeHost.ScriptCommands`).
- **Data Config**: `DataConfigLoader` parses both JSON and TOML files for items, stats, balance, and localization.

### Android Porting (`Engine/Source/Platforms/Android`)
- Written in **Java 25** with Gradle (`core` + `app` modules): `VirgoPakArchive.java` verifies VGPK `.pak` / DLC archives, and `VirgoAndroidBridge.java` loads native libraries (`SDL2`, `openal`, optional `VirgoJolt`) before launching the runtime.

---

## 5. Licensing

- Engine source: Apache License 2.0, see \LICENSE\.
- Commercial use by partners and authorized parties: Virgo Engine EULA, see \EULA.md\.
- Third-party notices that must ship with your build: MonoGame (MS-PL), DotRecast (zlib style), Jolt (MIT), Stb image libraries. Paths are listed in the EULA, Section 6.

Copyright 2026 Balmung Interactive. All rights reserved.
