using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Virgo.Core.Graphics;

/// <summary>Game-facing material values shared by runtime renderers and compiled MonoGame Effects.</summary>
public sealed class Material3D
{
    private Vector4 _albedoColor = Vector4.One;
    private Vector3 _emissiveColor = Vector3.Zero;
    private float _metallic;
    private float _roughness = 0.8f;

    public Vector4 AlbedoColor
    {
        get => _albedoColor;
        set
        {
            if (!IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value), "Albedo color must be finite.");
            _albedoColor = value;
        }
    }

    public Texture2D? AlbedoTexture { get; set; }

    public Vector3 EmissiveColor
    {
        get => _emissiveColor;
        set
        {
            if (!IsFinite(value) || value.X < 0 || value.Y < 0 || value.Z < 0)
                throw new ArgumentOutOfRangeException(nameof(value), "Emissive color must be finite and non-negative.");
            _emissiveColor = value;
        }
    }

    public float Metallic
    {
        get => _metallic;
        set => _metallic = ValidateUnit(value, nameof(value));
    }

    public float Roughness
    {
        get => _roughness;
        set => _roughness = ValidateUnit(value, nameof(value));
    }

    /// <summary>Writes supported Virgo material values to matching Effect parameters; absent parameters are ignored.</summary>
    public void Apply(Effect effect)
    {
        ArgumentNullException.ThrowIfNull(effect);
        effect.Parameters["AlbedoColor"]?.SetValue(AlbedoColor);
        effect.Parameters["AlbedoTexture"]?.SetValue(AlbedoTexture);
        effect.Parameters["EmissiveColor"]?.SetValue(EmissiveColor);
        effect.Parameters["Metallic"]?.SetValue(Metallic);
        effect.Parameters["Roughness"]?.SetValue(Roughness);
    }

    private static float ValidateUnit(float value, string parameterName)
    {
        if (!float.IsFinite(value) || value is < 0 or > 1)
            throw new ArgumentOutOfRangeException(parameterName, "Material factors must be between zero and one.");
        return value;
    }

    private static bool IsFinite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
    private static bool IsFinite(Vector4 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z) && float.IsFinite(value.W);
}
