using Microsoft.Xna.Framework;
using Virgo.Core.ECS;
using Virgo.Runtime;

namespace Virgo.Core.Graphics;

/// <summary>Data-driven particle emission settings stored on an ECS entity.</summary>
public struct ParticleEmitter3D
{
    public bool Enabled;
    public int MaxParticles;
    public float RatePerSecond;
    public Vector2 LifetimeSeconds;
    public Vector2 Speed;
    public float SpreadDegrees;
    public Vector3 Direction;
    public Vector3 Gravity;
    public float Drag;
    public float StartSize;
    public float EndSize;
    public Color StartColor;
    public Color EndColor;

    public static ParticleEmitter3D Default => new()
    {
        Enabled = true,
        MaxParticles = 256,
        RatePerSecond = 20f,
        LifetimeSeconds = new Vector2(1f, 2f),
        Speed = new Vector2(0.5f, 1f),
        SpreadDegrees = 25f,
        Direction = Vector3.Up,
        Gravity = new Vector3(0, -9.81f, 0),
        Drag = 0f,
        StartSize = 0.2f,
        EndSize = 0.05f,
        StartColor = Color.Orange,
        EndColor = Color.Transparent
    };
}

public readonly record struct Particle3D(Vector3 Position, Vector3 Velocity, float AgeSeconds, float LifetimeSeconds,
    float StartSize, float EndSize, Color StartColor, Color EndColor)
{
    public float NormalizedAge => LifetimeSeconds <= 0 ? 1 : MathHelper.Clamp(AgeSeconds / LifetimeSeconds, 0, 1);
    public float Size => MathHelper.Lerp(StartSize, EndSize, NormalizedAge);
    public Color Color => Color.Lerp(StartColor, EndColor, NormalizedAge);
}

/// <summary>Fixed-step ECS particle simulation. Particle storage is reused per live emitter.</summary>
public sealed class ParticleSimulationSystem : IVirgoSystem
{
    private readonly Dictionary<Entity, EmitterState> _emitters = [];
    private readonly List<Entity> _staleEmitters = [];
    private Random _random = new();

    public void Initialize(RuntimeHost runtime)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        _emitters.Clear();
        _staleEmitters.Clear();
    }

    public void Update(RuntimeHost runtime, in FrameTime time)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        var deltaSeconds = time.DeltaSeconds;
        runtime.World.ForEach<ParticleEmitter3D, Transform3D>((Entity entity, ref ParticleEmitter3D settings, ref Transform3D transform) =>
        {
            if (!_emitters.TryGetValue(entity, out var state)) _emitters.Add(entity, state = new EmitterState());
            state.Update(settings, transform.Position, deltaSeconds, _random);
        });

        _staleEmitters.Clear();
        foreach (var emitter in _emitters.Keys)
            if (!runtime.World.IsAlive(emitter) ||
                !runtime.World.TryGet<ParticleEmitter3D>(emitter, out _) ||
                !runtime.World.TryGet<Transform3D>(emitter, out _)) _staleEmitters.Add(emitter);
        foreach (var emitter in _staleEmitters) _emitters.Remove(emitter);
    }

    public IReadOnlyList<Particle3D> GetParticles(Entity emitter) =>
        _emitters.TryGetValue(emitter, out var state) ? state.Particles : Array.Empty<Particle3D>();

    public void Burst(Entity emitter, int count)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        if (_emitters.TryGetValue(emitter, out var state)) state.Burst(count, _random);
    }

    private sealed class EmitterState
    {
        public readonly List<Particle3D> Particles = [];
        private float _spawnAccumulator;
        private ParticleEmitter3D _settings;
        private Vector3 _origin;
        private bool _hasSettings;

        public void Update(ParticleEmitter3D settings, Vector3 origin, float dt, Random random)
        {
            if (!float.IsFinite(dt) || dt < 0) throw new InvalidDataException("Particle delta time must be finite and non-negative.");
            if (!_hasSettings || !SettingsEqual(settings, _settings))
            {
                Validate(settings);
                _settings = settings;
                _hasSettings = true;
            }
            _origin = origin;
            for (var i = Particles.Count - 1; i >= 0; i--)
            {
                var particle = Particles[i];
                var velocity = (particle.Velocity + settings.Gravity * dt) * MathF.Max(0, 1 - settings.Drag * dt);
                var age = particle.AgeSeconds + dt;
                if (age >= particle.LifetimeSeconds) Particles.RemoveAt(i);
                else Particles[i] = particle with { Position = particle.Position + velocity * dt, Velocity = velocity, AgeSeconds = age };
            }

            if (!settings.Enabled || settings.RatePerSecond <= 0) return;
            _spawnAccumulator = MathF.Min(_spawnAccumulator + settings.RatePerSecond * dt, settings.MaxParticles);
            while (_spawnAccumulator >= 1 && Particles.Count < settings.MaxParticles)
            {
                _spawnAccumulator -= 1;
                Spawn(random);
            }
        }

        public void Burst(int count, Random random)
        {
            for (var i = 0; i < count && Particles.Count < _settings.MaxParticles; i++) Spawn(random);
        }

        private void Spawn(Random random)
        {
            var direction = _settings.Direction;
            if (direction.LengthSquared() < 1e-8f) direction = Vector3.Up;
            direction.Normalize();
            var spread = _settings.SpreadDegrees * (MathF.PI / 180f);
            direction += new Vector3(NextSigned(random), NextSigned(random), NextSigned(random)) * MathF.Sin(spread);
            if (direction.LengthSquared() < 1e-8f) direction = Vector3.Up;
            direction.Normalize();
            var life = LerpRange(_settings.LifetimeSeconds, random);
            var speed = LerpRange(_settings.Speed, random);
            Particles.Add(new Particle3D(_origin, direction * speed, 0, life, _settings.StartSize, _settings.EndSize, _settings.StartColor, _settings.EndColor));
        }

        private static float LerpRange(Vector2 range, Random random) => MathHelper.Lerp(range.X, range.Y, (float)random.NextDouble());
        private static float NextSigned(Random random) => (float)(random.NextDouble() * 2 - 1);
        private static bool SettingsEqual(ParticleEmitter3D a, ParticleEmitter3D b) =>
            a.Enabled == b.Enabled && a.MaxParticles == b.MaxParticles && a.RatePerSecond == b.RatePerSecond &&
            a.LifetimeSeconds == b.LifetimeSeconds && a.Speed == b.Speed && a.SpreadDegrees == b.SpreadDegrees &&
            a.Direction == b.Direction && a.Gravity == b.Gravity && a.Drag == b.Drag &&
            a.StartSize == b.StartSize && a.EndSize == b.EndSize && a.StartColor == b.StartColor && a.EndColor == b.EndColor;

        private static void Validate(ParticleEmitter3D settings)
        {
            if (settings.MaxParticles < 0 || !float.IsFinite(settings.RatePerSecond) || settings.RatePerSecond < 0 ||
                !float.IsFinite(settings.LifetimeSeconds.X) || !float.IsFinite(settings.LifetimeSeconds.Y) || settings.LifetimeSeconds.X <= 0 || settings.LifetimeSeconds.Y < settings.LifetimeSeconds.X ||
                !float.IsFinite(settings.Speed.X) || !float.IsFinite(settings.Speed.Y) || settings.Speed.X < 0 || settings.Speed.Y < settings.Speed.X ||
                !float.IsFinite(settings.SpreadDegrees) || settings.SpreadDegrees < 0 || settings.SpreadDegrees > 180 ||
                !IsFinite(settings.Direction) || !IsFinite(settings.Gravity) || !float.IsFinite(settings.Drag) || settings.Drag < 0 ||
                !float.IsFinite(settings.StartSize) || settings.StartSize < 0 || !float.IsFinite(settings.EndSize) || settings.EndSize < 0)
                throw new InvalidDataException("Particle emitter settings must use finite, non-negative ranges with positive lifetimes.");
        }

        private static bool IsFinite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
    }
}
