using System.Collections;

namespace Virgo.Core.Graphics;

/// <summary>Stores the directional lights used by a scene renderer, with a fixed engine limit.</summary>
public sealed class DirectionalLightCollection : IReadOnlyList<DirectionalLight>
{
    public const int MaxLights = 4;

    private readonly List<DirectionalLight> _lights = [new()];

    public DirectionalLight Primary => _lights[0];
    public int Count => _lights.Count;
    public DirectionalLight this[int index] => _lights[index];

    public DirectionalLight Add()
    {
        if (_lights.Count >= MaxLights)
            throw new InvalidOperationException($"A scene can contain at most {MaxLights} directional lights.");

        var light = new DirectionalLight();
        _lights.Add(light);
        return light;
    }

    public void Add(DirectionalLight light)
    {
        ArgumentNullException.ThrowIfNull(light);
        if (_lights.Count >= MaxLights)
            throw new InvalidOperationException($"A scene can contain at most {MaxLights} directional lights.");

        _lights.Add(light);
    }

    public bool Remove(DirectionalLight light)
    {
        ArgumentNullException.ThrowIfNull(light);
        return !ReferenceEquals(light, Primary) && _lights.Remove(light);
    }

    public IEnumerator<DirectionalLight> GetEnumerator() => _lights.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
