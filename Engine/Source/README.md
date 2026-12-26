# Virgo Engine assemblies

`Virgo.Framework` owns the MonoGame based platform boundary: window creation, graphics device, input, audio and framework facilities.

`Virgo.Engine` is the reusable game facing library. It compiles the scene runtime, ECS, content systems, project/build APIs and commerce contracts. Game projects reference `Virgo.Engine.csproj`; the framework reference is transitive.

Games can derive from `VirgoRuntimeApplication`. Override `ConfigureRuntime` to register `IVirgoSystem` implementations, `UpdateFrame` for per-rendered-frame work, and `DrawFrame` for rendering. `RuntimeHost` owns fixed-step simulation and performance recording; it does not depend on game types.

```csharp
using Microsoft.Xna.Framework;
using Virgo.Runtime;

public sealed class ExampleGame : VirgoRuntimeApplication
{
    protected override void ConfigureRuntime(RuntimeHost runtime)
    {
        runtime.AddSystem(new PlayerSystem());
    }

    protected override void DrawFrame(GameTime gameTime)
    {
        GraphicsDevice.Clear(Color.CornflowerBlue);
    }
}
```

The root `Virgo.csproj` is the Virgo Editor host. It references the engine assembly and owns editor UI code. Game source belongs in its own project and must not be added to this editor project.
