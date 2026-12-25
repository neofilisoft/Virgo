using Microsoft.Xna.Framework;

namespace Virgo.Core.Graphics;

public sealed class DirectionalLight
{
    public Vector3 Direction { get; set; } = Vector3.Normalize(new Vector3(-0.4f, -1f, -0.25f));
    public Vector3 DiffuseColor { get; set; } = new(1f, 0.94f, 0.82f);
    public Vector3 AmbientColor { get; set; } = new(0.24f, 0.28f, 0.38f);
    public float Intensity { get; set; } = 1f;
    public bool Enabled { get; set; } = true;
}
