# Virgo

Virgo is a MonoGame-based game engine and scene editor. The editor stores scene objects as JSON and supports 2D and 3D scene modes. The initial 3D mode is a depth-aware editor preview scaffold; a mesh/material renderer is a follow-up milestone.

## Run

```powershell
dotnet restore
dotnet run
```

The DesktopGL runtime package is restored from NuGet. Controls: `N` add object, arrow keys move selection, `PageUp/PageDown` change depth, `Tab` toggles 2D/3D, `Delete` removes the selected object, `Ctrl+S` saves `scene.json`, and `Ctrl+O` loads it.

## ECS

Components are value types stored in dense arrays, with entity-to-row maps and swap removal. `World.ForEach<T1,T2>` iterates the smaller component store and probes the second store. This is a data-oriented storage foundation for large populations; it is not yet a performance guarantee. Benchmark at target unit counts before choosing batch sizes or adding parallel execution.
