using Microsoft.Xna.Framework;
using Virgo.Core.Animation;
using Virgo.Core.Graphics;
using Virgo.Framework;
using Virgo.Runtime;

using var game = new glsl3DPipelineTestGame(args.Contains("--auto-close"));
game.Run();

internal sealed class glsl3DPipelineTestGame(bool autoClose)
    : VirgoRuntimeApplication(new DisplaySettings(960, 640, VSync: true, AntiAliasing: new AntiAliasingSettings(AntiAliasingMode.Fxaa, 0)))
{
    private SceneRenderer3D _renderer = null!;
    private PostProcessPipeline _postProcess = null!;
    private Camera3D _camera = null!;
    private SkeletonAnimator _skinAnimator = null!;
    private int _frames;

    protected override void OnRuntimeReady()
    {
        Window.Title = "Virgo 3D glsl 450 + PostProcess (FXAA/Bloom/ACES) Test";
        _renderer = new SceneRenderer3D(GraphicsDevice);
        _renderer.Enableglsl450Pipeline();
        _postProcess = new PostProcessPipeline(GraphicsDevice);

        _camera = new Camera3D
        {
            Mode = CameraMode3D.ThirdPerson,
            Target = Vector3.Zero
        };
        _camera.Orbit(0.6f, -0.35f);

        var skeleton = new Skeleton([new Bone("Root", -1, Matrix.Identity)]);
        _skinAnimator = new SkeletonAnimator(skeleton);
    }

    protected override void UpdateFrame(GameTime gameTime)
    {
        _camera.Orbit(0.4f * (float)gameTime.ElapsedGameTime.TotalSeconds, 0f);
        _skinAnimator.SetLocalTransform(0, Matrix.CreateRotationY((float)gameTime.TotalGameTime.TotalSeconds));
        _frames++;
        if (autoClose && _frames >= 5)
            Exit();
    }

    protected override void DrawFrame(GameTime gameTime)
    {
        float aspect = GraphicsDevice.Viewport.AspectRatio;
        var view = _camera.CreateView();
        var proj = _camera.CreateProjection(aspect);

        var scene = new RenderScene3D
        {
            ClearColor = new Color(24, 29, 38),
            Lights =
            [
                new DirectionalLight
                {
                    Direction = Vector3.Normalize(new Vector3(-0.5f, -1f, -0.35f)),
                    DiffuseColor = new Vector3(1f, 0.95f, 0.88f),
                    Intensity = 1.2f
                }
            ],
            Objects =
            [
                new RenderObject3D(
                    Matrix.CreateScale(12f, 0.25f, 12f) * Matrix.CreateTranslation(0f, -1.25f, 0f),
                    new Color(90, 105, 125),
                    Material: new Material3D { Roughness = 0.85f, Metallic = 0.05f }),
                new RenderObject3D(
                    Matrix.Identity,
                    Color.White,
                    Material: new Material3D
                    {
                        AlbedoColor = new Vector4(0.85f, 0.55f, 0.25f, 1f),
                        Metallic = 0.6f,
                        Roughness = 0.25f
                    })
                {
                    BoneMatrices = _skinAnimator.SkinMatrices()
                }
            ]
        };

        _postProcess.BeginScene();
        _renderer.Draw(scene, view, proj, clearTarget: true);
        _renderer.DrawGrid3D(view, proj, halfExtent: 8, spacing: 1f);
        _postProcess.EndSceneAndPresent();
    }

    protected override void UnloadContent()
    {
        _postProcess?.Dispose();
        _renderer?.Dispose();
        base.UnloadContent();
    }
}
