using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

using var game = new RgbTriangleGame();
game.Run();

internal sealed class RgbTriangleGame : Game
{
    private readonly GraphicsDeviceManager _graphics;
    private BasicEffect _effect = null!;
    private VertexPositionColor[] _triangle = null!;

    public RgbTriangleGame()
    {
        _graphics = new GraphicsDeviceManager(this);
        Window.Title = "Virgo Rendering Test: RGB Interpolated Triangle";
        _graphics.PreferredBackBufferWidth = 960;
        _graphics.PreferredBackBufferHeight = 640;
        _graphics.SynchronizeWithVerticalRetrace = true;
    }

    protected override void LoadContent()
    {
        _effect = new BasicEffect(GraphicsDevice)
        {
            VertexColorEnabled = true,
            TextureEnabled = false,
            LightingEnabled = false,
            World = Matrix.Identity,
            View = Matrix.Identity,
            Projection = Matrix.Identity
        };
        _triangle =
        [
            new VertexPositionColor(new Vector3(-0.82f, -0.72f, 0), Color.Red),
            new VertexPositionColor(new Vector3(0, 0.82f, 0), Color.Lime),
            new VertexPositionColor(new Vector3(0.82f, -0.72f, 0), Color.Blue)
        ];
    }

    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice.Clear(new Color(24, 27, 34));
        foreach (var pass in _effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            GraphicsDevice.DrawUserPrimitives(PrimitiveType.TriangleList, _triangle, 0, 1);
        }
        base.Draw(gameTime);
    }

    protected override void UnloadContent() => _effect?.Dispose();
}
