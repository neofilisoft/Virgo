using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Virgo.Core.ECS;
using Virgo.Runtime;

namespace Virgo.Core.Physics;

public enum PhysicsMotionType
{
    Static = 0,
    Kinematic = 1,
    Dynamic = 2
}

public enum ColliderShapeKind
{
    Box = 0,
    Sphere = 1,
    Capsule = 2
}

/// <summary>ECS component linking an entity to a simulated Jolt 3D rigid body.</summary>
public struct RigidBody3D
{
    public ColliderShapeKind Shape;
    public PhysicsMotionType MotionType;
    public Vector3 HalfExtents;
    public float Radius;
    public float HalfHeight;
    public float Friction;
    public float Restitution;
    public uint BodyId;

    public static RigidBody3D Box(Vector3 halfExtents, PhysicsMotionType motion = PhysicsMotionType.Dynamic, float friction = 0.5f, float restitution = 0.1f) => new()
    {
        Shape = ColliderShapeKind.Box,
        MotionType = motion,
        HalfExtents = halfExtents,
        Friction = friction,
        Restitution = restitution
    };

    public static RigidBody3D Sphere(float radius, PhysicsMotionType motion = PhysicsMotionType.Dynamic, float friction = 0.5f, float restitution = 0.2f) => new()
    {
        Shape = ColliderShapeKind.Sphere,
        MotionType = motion,
        Radius = radius,
        Friction = friction,
        Restitution = restitution
    };

    public static RigidBody3D Capsule(float halfHeight, float radius, PhysicsMotionType motion = PhysicsMotionType.Dynamic, float friction = 0.5f, float restitution = 0.1f) => new()
    {
        Shape = ColliderShapeKind.Capsule,
        MotionType = motion,
        HalfHeight = halfHeight,
        Radius = radius,
        Friction = friction,
        Restitution = restitution
    };
}

public sealed record PhysicsSettings3D(
    uint MaxBodies = 2048,
    Vector3? Gravity = null,
    int CollisionSteps = 1,
    float DefaultFriction = 0.5f,
    float DefaultRestitution = 0.1f,
    string? NativeLibraryPath = null)
{
    public Vector3 ResolvedGravity => Gravity ?? new Vector3(0f, -9.81f, 0f);
}

/// <summary>Managed wrapper over VirgoJolt native C ABI (JoltPhysics 5.6.0).</summary>
public sealed class JoltPhysicsWorld : IDisposable
{
    private nint _world;
    private bool _disposed;
    private readonly PhysicsSettings3D _settings;
    private static string? _configuredLibraryPath;

    static JoltPhysicsWorld()
    {
        NativeLibrary.SetDllImportResolver(typeof(JoltPhysicsWorld).Assembly, ResolveNativeLibrary);
    }

    public PhysicsSettings3D Settings => _settings;

    public JoltPhysicsWorld(PhysicsSettings3D? settings = null)
    {
        _settings = settings ?? new PhysicsSettings3D();
        if (!string.IsNullOrWhiteSpace(_settings.NativeLibraryPath))
            _configuredLibraryPath = _settings.NativeLibraryPath;

        _world = Native.virgo_jolt_create_world(_settings.MaxBodies);
        if (_world == 0)
            throw new InvalidOperationException("Failed to create JoltPhysics world.");
        SetGravity(_settings.ResolvedGravity);
    }

    public JoltPhysicsWorld(uint maxBodies) : this(new PhysicsSettings3D(MaxBodies: maxBodies)) { }

    public void SetGravity(Vector3 gravity)
    {
        ThrowIfDisposed();
        Native.virgo_jolt_set_gravity(_world, gravity.X, gravity.Y, gravity.Z);
    }

    public uint AddBox(Vector3 halfExtents, Vector3 position, PhysicsMotionType motion = PhysicsMotionType.Dynamic, float friction = 0.5f, float restitution = 0.1f)
    {
        ThrowIfDisposed();
        return Native.virgo_jolt_add_box(_world, halfExtents.X, halfExtents.Y, halfExtents.Z, position.X, position.Y, position.Z, (int)motion, friction, restitution);
    }

    public uint AddSphere(float radius, Vector3 position, PhysicsMotionType motion = PhysicsMotionType.Dynamic, float friction = 0.5f, float restitution = 0.2f)
    {
        ThrowIfDisposed();
        return Native.virgo_jolt_add_sphere(_world, radius, position.X, position.Y, position.Z, (int)motion, friction, restitution);
    }

    public uint AddCapsule(float halfHeight, float radius, Vector3 position, PhysicsMotionType motion = PhysicsMotionType.Dynamic, float friction = 0.5f, float restitution = 0.1f)
    {
        ThrowIfDisposed();
        return Native.virgo_jolt_add_capsule(_world, halfHeight, radius, position.X, position.Y, position.Z, (int)motion, friction, restitution);
    }

    public void RemoveBody(uint bodyId)
    {
        ThrowIfDisposed();
        Native.virgo_jolt_remove_body(_world, bodyId);
    }

    public void Step(float deltaSeconds, int collisionSteps = 1)
    {
        ThrowIfDisposed();
        if (deltaSeconds <= 0f || !float.IsFinite(deltaSeconds)) return;
        Native.virgo_jolt_step(_world, deltaSeconds, Math.Max(1, collisionSteps));
    }

    public bool TryGetBodyTransform(uint bodyId, out Vector3 position, out Quaternion rotation)
    {
        ThrowIfDisposed();
        int ok = Native.virgo_jolt_get_body_transform(
            _world, bodyId,
            out float px, out float py, out float pz,
            out float rx, out float ry, out float rz, out float rw);
        if (ok == 0)
        {
            position = Vector3.Zero;
            rotation = Quaternion.Identity;
            return false;
        }
        position = new Vector3(px, py, pz);
        rotation = new Quaternion(rx, ry, rz, rw);
        return true;
    }

    public void SetBodyTransform(uint bodyId, Vector3 position, Quaternion rotation)
    {
        ThrowIfDisposed();
        Native.virgo_jolt_set_body_transform(_world, bodyId, position.X, position.Y, position.Z, rotation.X, rotation.Y, rotation.Z, rotation.W);
    }

    public void SetBodyVelocity(uint bodyId, Vector3 velocity)
    {
        ThrowIfDisposed();
        Native.virgo_jolt_set_body_velocity(_world, bodyId, velocity.X, velocity.Y, velocity.Z);
    }

    public bool TryGetBodyVelocity(uint bodyId, out Vector3 velocity)
    {
        ThrowIfDisposed();
        int ok = Native.virgo_jolt_get_body_velocity(_world, bodyId, out float vx, out float vy, out float vz);
        velocity = ok != 0 ? new Vector3(vx, vy, vz) : Vector3.Zero;
        return ok != 0;
    }

    public void AddImpulse(uint bodyId, Vector3 impulse)
    {
        ThrowIfDisposed();
        Native.virgo_jolt_add_impulse(_world, bodyId, impulse.X, impulse.Y, impulse.Z);
    }

    public RaycastHit Raycast(Vector3 origin, Vector3 direction, float maxDistance = 1000f)
    {
        ThrowIfDisposed();
        var raw = Native.virgo_jolt_raycast(_world, origin.X, origin.Y, origin.Z, direction.X, direction.Y, direction.Z, maxDistance);
        return raw.Hit != 0
            ? new RaycastHit(true, raw.Distance, new Vector3(raw.PointX, raw.PointY, raw.PointZ), new Vector3(raw.NormalX, raw.NormalY, raw.NormalZ), raw.BodyId)
            : RaycastHit.Miss;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(JoltPhysicsWorld));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_world != 0)
        {
            Native.virgo_jolt_destroy_world(_world);
            _world = 0;
        }
    }

    private static nint ResolveNativeLibrary(string libraryName, System.Reflection.Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(libraryName, "VirgoJolt", StringComparison.OrdinalIgnoreCase))
            return 0;

        string[] searchDirs =
        [
            !string.IsNullOrWhiteSpace(_configuredLibraryPath) ? Path.GetDirectoryName(_configuredLibraryPath) ?? string.Empty : string.Empty,
            AppContext.BaseDirectory,
            Environment.CurrentDirectory,
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Engine", "Source", "External", "JoltBridge", "bin"))
        ];

        string target = !string.IsNullOrWhiteSpace(_configuredLibraryPath) && File.Exists(_configuredLibraryPath)
            ? _configuredLibraryPath
            : "VirgoJolt";

        if (Virgo.Framework.DynamicLibrary.TryLoad(target, out var lib, searchDirs, "VIRGO_JOLT_PATH") && lib is not null)
            return lib.Handle;

        return 0;
    }

    private static class Native
    {
        private const string LibName = "VirgoJolt";

        [StructLayout(LayoutKind.Sequential)]
        public struct NativeRaycastHit
        {
            public int Hit;
            public uint BodyId;
            public float Distance;
            public float PointX, PointY, PointZ;
            public float NormalX, NormalY, NormalZ;
        }

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        public static extern nint virgo_jolt_create_world(uint maxBodies);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        public static extern void virgo_jolt_destroy_world(nint world);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        public static extern void virgo_jolt_set_gravity(nint world, float x, float y, float z);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        public static extern uint virgo_jolt_add_box(nint world, float hx, float hy, float hz, float px, float py, float pz, int motionType, float friction, float restitution);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        public static extern uint virgo_jolt_add_sphere(nint world, float radius, float px, float py, float pz, int motionType, float friction, float restitution);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        public static extern uint virgo_jolt_add_capsule(nint world, float halfHeight, float radius, float px, float py, float pz, int motionType, float friction, float restitution);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        public static extern void virgo_jolt_remove_body(nint world, uint bodyId);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        public static extern void virgo_jolt_step(nint world, float deltaSeconds, int collisionSteps);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int virgo_jolt_get_body_transform(nint world, uint bodyId, out float px, out float py, out float pz, out float rx, out float ry, out float rz, out float rw);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        public static extern void virgo_jolt_set_body_transform(nint world, uint bodyId, float px, float py, float pz, float rx, float ry, float rz, float rw);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        public static extern void virgo_jolt_set_body_velocity(nint world, uint bodyId, float vx, float vy, float vz);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int virgo_jolt_get_body_velocity(nint world, uint bodyId, out float vx, out float vy, out float vz);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        public static extern void virgo_jolt_add_impulse(nint world, uint bodyId, float ix, float iy, float iz);

        [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
        public static extern NativeRaycastHit virgo_jolt_raycast(nint world, float ox, float oy, float oz, float dx, float dy, float dz, float maxDistance);
    }
}

/// <summary>Integrates JoltPhysicsWorld with Virgo's ECS RigidBody3D and Transform3D components.</summary>
public sealed class JoltPhysicsSystem : IVirgoSystem, IDisposable
{
    private readonly Dictionary<Entity, uint> _entityBodies = [];
    private readonly List<Entity> _stale = [];

    public JoltPhysicsWorld PhysicsWorld { get; }

    public JoltPhysicsSystem(PhysicsSettings3D? settings = null)
    {
        PhysicsWorld = new JoltPhysicsWorld(settings);
    }

    public void Initialize(RuntimeHost runtime)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        _entityBodies.Clear();
        _stale.Clear();
    }

    public void Update(RuntimeHost runtime, in FrameTime time)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        var world = runtime.World;

        world.ForEach<RigidBody3D, Transform3D>((Entity entity, ref RigidBody3D body, ref Transform3D transform) =>
        {
            if (!_entityBodies.ContainsKey(entity))
            {
                uint id = body.Shape switch
                {
                    ColliderShapeKind.Sphere => PhysicsWorld.AddSphere(body.Radius, transform.Position, body.MotionType, body.Friction, body.Restitution),
                    ColliderShapeKind.Capsule => PhysicsWorld.AddCapsule(body.HalfHeight, body.Radius, transform.Position, body.MotionType, body.Friction, body.Restitution),
                    _ => PhysicsWorld.AddBox(body.HalfExtents == Vector3.Zero ? Vector3.One * 0.5f : body.HalfExtents, transform.Position, body.MotionType, body.Friction, body.Restitution)
                };
                if (transform.Rotation != Vector3.Zero)
                    PhysicsWorld.SetBodyTransform(id, transform.Position, EulerToQuaternion(transform.Rotation));
                body.BodyId = id;
                _entityBodies[entity] = id;
            }
            else if (body.MotionType == PhysicsMotionType.Kinematic && _entityBodies.TryGetValue(entity, out uint kinId))
            {
                PhysicsWorld.SetBodyTransform(kinId, transform.Position, EulerToQuaternion(transform.Rotation));
            }
        });

        PhysicsWorld.Step(time.DeltaSeconds, PhysicsWorld.Settings.CollisionSteps);

        world.ForEach<RigidBody3D, Transform3D>((Entity entity, ref RigidBody3D body, ref Transform3D transform) =>
        {
            if (body.MotionType == PhysicsMotionType.Dynamic &&
                _entityBodies.TryGetValue(entity, out uint id) &&
                PhysicsWorld.TryGetBodyTransform(id, out var pos, out var rot))
            {
                transform.Position = pos;
                transform.Rotation = QuaternionToEuler(rot);
            }
        });

        _stale.Clear();
        foreach (var entity in _entityBodies.Keys)
        {
            if (!world.IsAlive(entity) || !world.TryGet<RigidBody3D>(entity, out _))
                _stale.Add(entity);
        }
        foreach (var entity in _stale)
        {
            PhysicsWorld.RemoveBody(_entityBodies[entity]);
            _entityBodies.Remove(entity);
        }
    }

    private static Quaternion EulerToQuaternion(Vector3 eulerPitchYawRoll) =>
        Quaternion.CreateFromYawPitchRoll(eulerPitchYawRoll.Y, eulerPitchYawRoll.X, eulerPitchYawRoll.Z);

    private static Vector3 QuaternionToEuler(Quaternion q)
    {
        // Matches MonoGame Matrix.CreateFromYawPitchRoll(yaw=Y, pitch=X, roll=Z)
        float sinP = 2f * (q.W * q.X - q.Y * q.Z);
        float pitch = MathF.Abs(sinP) >= 1f ? MathF.CopySign(MathF.PI * 0.5f, sinP) : MathF.Asin(sinP);
        float yaw = MathF.Atan2(2f * (q.W * q.Y + q.X * q.Z), 1f - 2f * (q.X * q.X + q.Y * q.Y));
        float roll = MathF.Atan2(2f * (q.W * q.Z + q.X * q.Y), 1f - 2f * (q.X * q.X + q.Z * q.Z));
        return new Vector3(pitch, yaw, roll);
    }

    public void Dispose() => PhysicsWorld.Dispose();
}
