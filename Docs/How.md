# Virgo Engine: How to Build a Game

This document explains how to use Virgo end to end: project layout, booting a game, the ECS, rendering, assets, input, audio, physics, saves, navigation, multiplayer, and shipping. Every API shown here exists in the repository. Where a feature is incomplete, this guide says so explicitly instead of implying it works.

---

## 1. Requirements

| Requirement | Detail |
| --- | --- |
| .NET SDK | 8.0 (`net8.0` target) |
| IDE | Visual Studio 2022, Rider, or VS Code |
| Platform | Windows, Linux, macOS (desktop). DesktopGL is the only wired graphics backend. |
| Vulkan SDK (optional) | Needed only to compile shaders (`glslangValidator`, `dxc` ship with it) |

Verify the toolchain before you start:

```powershell
pwsh -NoProfile -File Tools\verify-virgo.ps1
```

That script builds, validates all GLSL and HLSL shaders, compiles shader artifacts, and runs the bytecode loader check. It must end with `Virgo verification passed.`

---

## 2. Repository layout

```
Virgo/
  Engine/Source/
    Framework/            MonoGame boundary: window, graphics, input, audio, OpenGL helpers
    Content/Core/         ECS, graphics, audio, input, physics, assets, jobs, state, network
    Content/AI/           Behavior trees, navigation (Recast/Detour), NPC systems
    Content/VirgoEngine/  Top-level facade (using VirgoEngine;)
  Runtime/                RuntimeHost, scene loading, scripting, levels
  Engine/Shaders/GLSL/    OpenGL GLSL 450 shaders
  Engine/Shaders/HLSL/    Direct3D HLSL shaders (SM 6.0 DXIL)
  Engine/Shaders/Compiled Generated .cso/.spv artifacts (git ignored)
  Editor/                 Scene editor host
  Tools/                  Build, export, verification and shader scripts
  Tests/                  Rendering, RHI and shader tests
  Docs/                   This guide and the reference guide
```

Rule of thumb: game code lives in its own project referencing `Engine/Source/Virgo.Engine.csproj`. Never add game code to the editor project (`Virgo.csproj`).

---

## 3. Create your game

### 3.1 Project file

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net8.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <RootNamespace>MyGame</RootNamespace>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="..\Virgo\Engine\Source\Virgo.Engine.csproj" />
  </ItemGroup>
</Project>
```

### 3.2 Game entry point

`VirgoRuntimeApplication` owns the window, the fixed-step `RuntimeHost`, and the draw loop.

```csharp
using Microsoft.Xna.Framework;
using Virgo.Framework;
using Virgo.Runtime;

var game = new MyGame(new DisplaySettings(1280, 720, VSync: true));
game.Run();

public sealed class MyGame : VirgoRuntimeApplication
{
    public MyGame(DisplaySettings settings) : base(settings) { }

    protected override void ConfigureRuntime(RuntimeHost runtime)
    {
        runtime.AddSystem(new GravitySystem());
    }

    protected override void DrawFrame(GameTime gameTime)
    {
        GraphicsDevice.Clear(Color.CornflowerBlue);
    }
}
```

`DisplaySettings` validates itself (`Width` 320-16384, `Height` 200-16384). `AntiAliasingSettings` supports `None`, `Msaa` (4x/8x), and `Fxaa`.

> **Not supported yet:** `AntiAliasingMode.Taa` and `AntiAliasingMode.Fsr` are declared but throw `NotSupportedException` when configured, because no TAA/FSR shader pass exists in the engine yet.


---

## 4. ECS

### 4.1 Entities and components

Components are plain structs. `World` stores them in dense arrays.

```csharp
using Microsoft.Xna.Framework;
using Virgo.Core.ECS;

var world = new World();

Entity player = world.Create();
world.Set(player, Transform3D.FromPosition(Vector3.Zero));
world.Set(player, new Velocity3D { Value = new Vector3(3, 0, 0) });

if (world.TryGet<Transform3D>(player, out var transform))
    Console.WriteLine(transform.Position);
```

Built-in components: `Transform3D`, `Transform2D`, `Velocity3D`, `Velocity2D`, `Sprite2D`, `Mesh3D`, `SceneNodeReference`.

### 4.2 Iteration

```csharp
world.ForEach<Transform3D, Velocity3D>((Entity entity, ref Transform3D transform, ref Velocity3D velocity) =>
{
    transform.Position += velocity.Value * dt;
});
```

`TryGet` returns a copy; call `world.Set` to write the modified struct back.

### 4.3 World resources

Singletons (a navmesh, a session object, a level definition) live in the resource store:

```csharp
world.SetResource(myNavMesh);
if (world.TryGetResource<NavMesh>(out var mesh)) { /* use it */ }
world.RemoveResource<NavMesh>();
```

### 4.4 Systems

A system is any class implementing `IVirgoSystem`:

```csharp
using Microsoft.Xna.Framework;
using Virgo.Core.ECS;
using Virgo.Runtime;

public sealed class GravitySystem : IVirgoSystem
{
    public void Initialize(RuntimeHost runtime) { }

    public void Update(RuntimeHost runtime, in FrameTime time)
    {
        float dt = time.DeltaSeconds;
        runtime.World.ForEach<Velocity3D>((Entity _, ref Velocity3D velocity) =>
            velocity.Value += new Vector3(0, -9.81f * dt, 0));
    }
}
```

Register with `runtime.AddSystem(...)`. Systems run in registration order on the fixed tick (`RuntimeHost.FixedDeltaSeconds`, default 1/60 s, bounded catch-up).

---

## 5. Scenes and levels

```csharp
using Microsoft.Xna.Framework;
using Virgo.Runtime;

var scene = new VirgoScene { Name = "Level 1" };
scene.Nodes.Add(new SceneNode
{
    Name = "Floor",
    Position = Vector3.Zero,
    Scale = new Vector3(20, 1, 20),
    MeshId = 0,
    TintHex = "#FFFFFFFF"
});

scene.Validate();
runtime.LoadScene(scene);
```

`LoadScene` instantiates entities (Transform + SceneNodeReference + optional Mesh3D) and raises `SceneLoaded`.

Grid levels load from JSON with `Virgo.Runtime.Levels`:

```csharp
GridLevelLoader.LoadInto(runtime, "Levels\\maze.json");
```


---

## 6. Rendering

### 6.1 3D

```csharp
using Virgo.Core.Graphics;

var renderer = new SceneRenderer3D(GraphicsDevice);
renderer.Enableglsl450Pipeline();
var camera = new Camera3D(GraphicsDevice.Viewport.AspectRatio);
```

`SceneRenderer3D.Enableglsl450Pipeline()` drives the GLSL 450 shaders (Standard3D, ShadowDepth) with a shadow map, directional lights, and skinned meshes.

### 6.2 Post-processing

```csharp
using Virgo.Core.Graphics;

using var post = new PostProcessPipeline(GraphicsDevice, settings: new PostProcessSettings(
    EnableFxaa: true, EnableBloom: true, EnableToneMapping: true, Exposure: 1.0f));

post.BeginScene();
// draw the 3D scene here
post.EndSceneAndPresent();
```

Implemented effects: FXAA, bloom, ACES tone mapping, vignette.

### 6.3 2D

```csharp
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Virgo.Core.Graphics;

spriteRenderer.Begin(camera: camera2D, blendState: BlendState.AlphaBlend);
spriteRenderer.DrawSprite(texture, new Vector2(100, 50));
spriteRenderer.DrawText(font, "Score 100", new Vector2(20, 20), Color.White);
spriteRenderer.End();
```

TrueType fonts load at runtime: `TrueTypeFont.LoadFromFile(GraphicsDevice, path, pixelHeight: 22)`.

### 6.4 Shaders

Two complete shader families exist and are compiler-verified:

| GLSL (`Engine/Shaders/GLSL`) | HLSL (`Engine/Shaders/HLSL`) |
| --- | --- |
| Standard3D, ShadowDepth, PostProcessFxaa | Standard3D, ShadowDepth, PostProcess |
| Sprite2D, Particle, sky_gradient | Sprite2D, Particle, Sky |
| mtoon, mtoon_outline | MToon, MToonOutline |
| pbr | PBR |

Compile and verify:

```powershell
pwsh -NoProfile -File Tools\validate-shaders.ps1   # syntax check, both languages
pwsh -NoProfile -File Tools\compile-shaders.ps1    # writes Engine\Shaders\Compiled\*.cso
```

Load compiled HLSL artifacts at runtime:

```csharp
using Virgo.Core.Graphics;

using var library = new ShaderBytecodeLibrary();       // resolves Engine\Shaders\Compiled
ShaderBytecode vs = library.Load("Standard3D", "vs");  // DXBC / DXIL / SPIR-V detected automatically
Console.WriteLine($"{vs.Format} {vs.Data.Length} bytes");
```

> **Not supported yet:** the OpenGL path compiles GLSL source through `ShaderLibrary`/`glslShaderProgram`. No D3D11/D3D12 pipeline consumes the `.cso` artifacts, so HLSL is verified at compile time but not executed by the renderer.

### 6.5 Render backends

`RhiSelector` probes all four backends and reports what is usable on the machine:

```csharp
using Virgo.Framework.Rhi;

var selector = RhiSelector.CreateDefault(GraphicsDevice);
foreach (var probe in selector.ProbeAll())
    Console.WriteLine($"{probe.Api}: adapters={probe.AdapterCount} {probe.Reason}");

var selected = selector.Select();   // first usable backend in preference order
```

Status today:

| Backend | Adapter enumeration | Device creation |
| --- | --- | --- |
| OpenGL (DesktopGL) | Yes (requires a live `GraphicsDevice`) | Yes (MonoGame owns it) |
| Vulkan | Yes (`vulkan-1`, real physical devices) | No swapchain or command submission |
| Direct3D 12 | Yes (DXGI factory) | No command queues or swapchain |
| Metal | No | No Objective-C bridge |

Ship on OpenGL today; the other backends report precise causes through `GetUnavailableReason()`.


---

## 7. Assets

Asset loading is split into a registry (imports and hashes files), a loader (creates GPU resources on the graphics thread), and a manager (reference counting).

```csharp
using Virgo.Core.Assets;

// 1. Register project assets (writes/reads a manifest with SHA-256 checksums)
var registry = new AssetRegistry(projectRoot: ".", assetDirectory: "Assets");
registry.Import("Assets\\Textures\\player.png", assetId: "player");
registry.SaveManifest();

// 2. Load onto the GPU (must run on the graphics thread)
var loader = new AssetLoader(GraphicsDevice);
var texture = loader.LoadTexture(registry, "player");
```

`AssetLoader` exposes `LoadTexture(string file)`, `LoadTextureFromBytes(byte[])`, `LoadTexture(AssetRegistry, string assetId)` and `LoadTexture(Texture2D texture)`-style overloads; every entry point calls `EnsureGraphicsThread()`, so do not call it from a worker thread.

For reference counted runtime access use `ResourceManager`, which needs a loader and a registry:

```csharp
using var resources = new ResourceManager(new AssetLoader(GraphicsDevice), registry);
using ResourceHandle<Texture2D> handle = resources.Acquire<Texture2D>("player");
```

`AssetRegistry.LoadManifest(verifyContent: true)` re-hashes every recorded file, so a tampered or missing asset fails at startup instead of mid-game. `AssetHotReloader` watches the asset directory during development.

---

## 8. Input

`InputManager` polls the keyboard and mouse; call `Update()` once per frame before reading.

```csharp
using Microsoft.Xna.Framework.Input;
using Virgo.Core.Input;

var input = new InputManager();
input.Update();

if (input.Pressed(Keys.Space)) { /* jump */ }
if (input.Down(Keys.LeftShift)) { /* sprint */ }
if (input.Released(Keys.Escape)) { /* open menu */ }
if (input.MousePressed(MouseButton.Left)) { /* fire */ }
```

`Pressed`/`Released` are edge triggered; `Down` is level triggered. Mouse buttons are `Left`, `Right`, `Middle`, `XButton1`, `XButton2`.

For rebindable gameplay controls use `InputMapping` on top of `InputManager`:

```csharp
using Virgo.Core.Input;

var mapping = new InputMapping(input);            // Souls-style PC defaults
float moveX = mapping.MoveX;                      // -1 .. 1
float moveY = mapping.MoveY;                      // -1 .. 1
if (mapping.IsHeld(GameAction.Attack)) { /* attack */ }
```

`GameAction` covers movement, combat, inventory, and spell cycling. Bindings are `InputBinding.Keyboard(Keys.X)` or `InputBinding.Mouse(MouseButton.Right)`, and `ActivationMode` selects `Hold` or `Toggle` behaviour.

Window focus helpers live on `VirgoFrameworkGame`: `IsMouseInsideWindow(mouse)`, `LockMouseToCenter()`, and `SetRelativeMouseMode(bool)`. `SetRelativeMouseMode` returns `false` when `SDL2` cannot be resolved, so always check the return value before assuming the mouse is captured.

---

## 9. Audio

```csharp
using Virgo.Core.Audio;

using var audio = new AudioEngine();
audio.Load("hit", "Assets\\Audio\\hit.wav");
audio.Play("hit", volume: 0.8f, pitch: 0f, pan: 0f);
audio.MasterVolume = 0.5f;
```

* `Load(id, file)` and `LoadFromBytes(id, data, extension)` register samples by string id.
* `Play(id, volume, pitch, pan)` starts a fire-and-forget instance.
* 3D playback uses `AudioEngine.Listener` (`AudioListener3D`) plus an `AudioEmitter3D` per source; `AudioEngine.ComputeDistanceAttenuation(listenerPosition, emitter)` returns the gain you can pass to `Play`.
* `OggAudioStream` streams `.ogg` files (NVorbis) instead of decoding the whole file up front.

---

## 10. Physics

2D helpers are static and allocation free:

```csharp
using Microsoft.Xna.Framework;
using Virgo.Core.Physics;

Vector3 next = PhysicsMath.IntegratePosition(position, velocity, dt);
Vector3 speed = PhysicsMath.IntegrateVelocity(velocity, acceleration, dt);
Vector3 bounced = PhysicsMath.Reflect(velocity, normal, restitution: 0.4f);
```

Picking and ray queries:

```csharp
using Microsoft.Xna.Framework;
using Virgo.Core.Physics;

Ray ray = Raycaster.ScreenPointToRay(mousePosition, viewport.Width, viewport.Height, view, projection);
RaycastHit hit = Raycaster.RayIntersectsAabb(ray, box, maxDistance: 500f);
if (hit.Hit) { /* hit.Point, hit.Distance */ }
```

Available queries: `RayIntersectsAabb`, `RayIntersectsSphere`, `RayIntersectsTriangle`, and `Raycast(JoltPhysicsWorld, Ray, maxDistance)` for rigid-body scenes.

3D rigid bodies require a build with `VirgoEnablePhysics3D=true`, which links the Jolt bridge (`ThirdParty\jolt`) and `JoltPhysicsWorld`.

---

## 11. Save system

```csharp
using Virgo.Core.State;

public sealed record PlayerSaveData(int Level, Vector3 Position, int Health);

var saves = new SaveStorage("Saves");
saves.SaveSlot("slot1", new PlayerSaveData(3, Vector3.Zero, 100), playTimeSeconds: 120);

SaveEnvelope<PlayerSaveData> loaded = saves.LoadSlot<PlayerSaveData>("slot1");
PlayerSaveData data = loaded.Payload;
```

Guarantees enforced by `SaveStorage`:

* Atomic writes (temporary file plus `File.Move` overwrite), so a crash cannot leave a half written slot.
* SHA-256 payload checksum verified on load; pass `verifyChecksum: false` only for diagnostics.
* Slot names reject path separators, invalid file name characters, and `..`.
* `TryLoadSlot<T>` returns `false` instead of throwing for missing or corrupt data.
* `ListSlots()` and `DeleteSlot(name)` manage slots; `GetSlotFilePath(name)` exposes the resolved path.

The file format is JSON (`SaveStorageOptions` allows a different extension and toggles `IncludeFields`), so saves stay inspectable and portable between platforms.

