# RGB Triangle Rendering Test

Run from the Virgo repository root:

```powershell
dotnet run --project Tests/Rendering/RgbTriangle/RgbTriangle.csproj
```

The executable opens a MonoGame window and draws one triangle with red, green and blue vertex colors. The rasterizer interpolates the vertex colors across the triangle. It references the existing Virgo Framework project and adds no package dependency.
