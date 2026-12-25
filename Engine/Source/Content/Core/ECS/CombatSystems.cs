using Microsoft.Xna.Framework;
using Virgo.Runtime;

namespace Virgo.Core.ECS;

public enum CombatState { Idle, Sprinting, Jumping, Dashing, Dodging, Parrying, Attacking, Stunned }

public sealed class CombatStateMachine
{
    private readonly Dictionary<CombatState, HashSet<CombatState>> _allowed = new()
    {
        [CombatState.Idle] = [CombatState.Sprinting, CombatState.Jumping, CombatState.Dashing, CombatState.Dodging, CombatState.Parrying, CombatState.Attacking, CombatState.Stunned],
        [CombatState.Sprinting] = [CombatState.Idle, CombatState.Jumping, CombatState.Dashing, CombatState.Dodging, CombatState.Parrying, CombatState.Attacking, CombatState.Stunned],
        [CombatState.Jumping] = [CombatState.Idle, CombatState.Dashing, CombatState.Dodging, CombatState.Parrying, CombatState.Attacking, CombatState.Stunned],
        [CombatState.Dashing] = [CombatState.Idle, CombatState.Jumping, CombatState.Dodging, CombatState.Attacking, CombatState.Stunned],
        [CombatState.Dodging] = [CombatState.Idle, CombatState.Sprinting, CombatState.Jumping, CombatState.Stunned],
        [CombatState.Parrying] = [CombatState.Idle, CombatState.Attacking, CombatState.Stunned],
        [CombatState.Attacking] = [CombatState.Idle, CombatState.Sprinting, CombatState.Jumping, CombatState.Dashing, CombatState.Dodging, CombatState.Parrying, CombatState.Stunned],
        [CombatState.Stunned] = [CombatState.Idle]
    };

    public CombatState Current { get; private set; } = CombatState.Idle;
    public float StateTime { get; private set; }
    public bool TryTransition(CombatState next)
    {
        if (next == Current) return true;
        if (!_allowed[Current].Contains(next)) return false;
        Current = next; StateTime = 0; return true;
    }
    public void Update(float dt) => StateTime += dt;
}

public sealed record DodgeConfig(float DodgeDuration = 0.3f, float IFrameStart = 0.066f,
    float IFrameDuration = 0.2f, int MaxCharges = 2, float RechargeTime = 3f, float Distance = 150f)
{
    public DodgeConfig Validate()
    {
        if (!float.IsFinite(DodgeDuration) || DodgeDuration <= 0 || !float.IsFinite(IFrameStart) || IFrameStart < 0 ||
            !float.IsFinite(IFrameDuration) || IFrameDuration < 0 || IFrameStart + IFrameDuration > DodgeDuration ||
            MaxCharges < 1 || !float.IsFinite(RechargeTime) || RechargeTime <= 0 || !float.IsFinite(Distance) || Distance < 0)
            throw new ArgumentOutOfRangeException(nameof(DodgeDuration), "Dodge settings must be finite and fit within the dodge duration.");
        return this;
    }
}

public sealed class DodgeController
{
    private readonly DodgeConfig _config;
    private float _timer, _recharge;
    public int Charges { get; private set; }
    public bool IsDodging { get; private set; }
    public bool IsInvincible { get; private set; }
    public Vector3 Velocity { get; private set; }
    public bool CanDodge => Charges > 0 && !IsDodging;
    public DodgeController(DodgeConfig config) { _config = config.Validate(); Charges = config.MaxCharges; }
    public bool TryStart(Vector3 direction)
    {
        if (!CanDodge) return false;
        if (direction.LengthSquared() < 1e-8f) direction = Vector3.UnitX;
        direction.Normalize(); Velocity = direction * (_config.Distance / _config.DodgeDuration);
        _timer = 0; IsDodging = true; IsInvincible = false; Charges--; return true;
    }
    public void Update(float dt)
    {
        if (!float.IsFinite(dt) || dt < 0) throw new ArgumentOutOfRangeException(nameof(dt));
        if (Charges < _config.MaxCharges)
        {
            _recharge += dt;
            while (_recharge >= _config.RechargeTime && Charges < _config.MaxCharges) { _recharge -= _config.RechargeTime; Charges++; }
        }
        if (!IsDodging) return;
        _timer += dt;
        IsInvincible = _timer >= _config.IFrameStart && _timer < _config.IFrameStart + _config.IFrameDuration;
        if (_timer >= _config.DodgeDuration) { IsDodging = false; IsInvincible = false; Velocity = Vector3.Zero; }
    }
}

public struct CombatBody3D
{
    public int Health;
    public bool Grounded;
    public bool Sprinting;
    public bool JumpPressed;
    public bool DashPressed;
    public bool DodgePressed;
    public bool ParryPressed;
    public Vector3 MoveDirection;
    public float MoveSpeed;
    public float SprintMultiplier;
    public float JumpSpeed;
    public float DashSpeed;
    public float DashDuration;
    public float ParryDuration;
    public Vector3 HitboxHalfExtents;
    public Vector3 HurtboxHalfExtents;
    public int AttackDamage;
    public float AttackDuration;
    public bool AttackPressed;
    public bool HitboxEnabled;
    public Vector3 HitboxOffset;
    public CombatStateMachine? StateMachine;
    public DodgeController? Dodge;
}

/// <summary>Fixed-step input/action and hurtbox resolution for ECS combat bodies.</summary>
public sealed class CombatSystem : IVirgoSystem
{
    public void Initialize(RuntimeHost runtime) => ArgumentNullException.ThrowIfNull(runtime);
    public void Update(RuntimeHost runtime, in FrameTime time)
    {
        var dt = time.DeltaSeconds;
        runtime.World.ForEach<CombatBody3D, Transform3D>((Entity _, ref CombatBody3D body, ref Transform3D transform) =>
        {
            body.StateMachine ??= new CombatStateMachine(); body.Dodge ??= new DodgeController(new DodgeConfig());
            body.StateMachine.Update(dt); body.Dodge.Update(dt);
            var sm = body.StateMachine;
            if (body.DodgePressed && body.Dodge.TryStart(body.MoveDirection) && sm.TryTransition(CombatState.Dodging)) body.HitboxEnabled = false;
            else if (body.ParryPressed && sm.TryTransition(CombatState.Parrying)) { body.HitboxEnabled = false; }
            else if (body.AttackPressed && sm.TryTransition(CombatState.Attacking)) body.HitboxEnabled = true;
            else if (body.DashPressed && sm.TryTransition(CombatState.Dashing)) body.HitboxEnabled = false;
            else if (body.JumpPressed && body.Grounded && sm.TryTransition(CombatState.Jumping)) { transform.Position.Y += body.JumpSpeed * dt; body.Grounded = false; }
            else if (body.Sprinting && sm.TryTransition(CombatState.Sprinting)) transform.Position += body.MoveDirection * body.MoveSpeed * body.SprintMultiplier * dt;
            else if (sm.Current == CombatState.Idle) transform.Position += body.MoveDirection * body.MoveSpeed * dt;

            if (sm.Current == CombatState.Dodging) transform.Position += body.Dodge.Velocity * dt;
            else if (sm.Current == CombatState.Dashing) transform.Position += Vector3.Normalize(body.MoveDirection == Vector3.Zero ? Vector3.UnitX : body.MoveDirection) * body.DashSpeed * dt;
            if ((sm.Current == CombatState.Dashing && sm.StateTime >= body.DashDuration) || (sm.Current == CombatState.Attacking && sm.StateTime >= body.AttackDuration) || (sm.Current == CombatState.Parrying && sm.StateTime >= body.ParryDuration) || (sm.Current == CombatState.Dodging && !body.Dodge.IsDodging))
            { sm.TryTransition(CombatState.Idle); body.HitboxEnabled = false; }
        });
        ResolveHits(runtime.World);
    }

    private static void ResolveHits(World world)
    {
        var bodies = new List<(Entity Entity, CombatBody3D Body, Transform3D Transform)>();
        world.ForEach<CombatBody3D, Transform3D>((Entity entity, ref CombatBody3D body, ref Transform3D transform) => bodies.Add((entity, body, transform)));
        foreach (var attacker in bodies)
        {
            if (!attacker.Body.HitboxEnabled || attacker.Body.AttackDamage <= 0) continue;
            var center = attacker.Transform.Position + attacker.Body.HitboxOffset;
            foreach (var target in bodies)
            {
                if (target.Entity == attacker.Entity || target.Body.Health <= 0 || target.Body.Dodge?.IsInvincible == true) continue;
                var offset = center - target.Transform.Position;
                var delta = new Vector3(MathF.Abs(offset.X), MathF.Abs(offset.Y), MathF.Abs(offset.Z));
                if (delta.X > attacker.Body.HitboxHalfExtents.X + target.Body.HurtboxHalfExtents.X || delta.Y > attacker.Body.HitboxHalfExtents.Y + target.Body.HurtboxHalfExtents.Y || delta.Z > attacker.Body.HitboxHalfExtents.Z + target.Body.HurtboxHalfExtents.Z) continue;
                if (world.TryGet<CombatBody3D>(target.Entity, out var updated)) { updated.Health = Math.Max(0, updated.Health - attacker.Body.AttackDamage); world.Set(target.Entity, updated); }
            }
        }
    }
}
