using Microsoft.Xna.Framework;
using Virgo.Core.ECS;
using Virgo.Runtime;

namespace Virgo.Core.Animation;

public sealed record BoneKeyframe(float Time, Vector3 Translation, Quaternion Rotation, Vector3 Scale);
public sealed record BoneTrack(int BoneIndex, IReadOnlyList<BoneKeyframe> Keys);

public sealed class AnimationClip3D
{
    public required string Name { get; init; }
    public required float DurationSeconds { get; init; }
    public required IReadOnlyList<BoneTrack> Tracks { get; init; }
    public bool Loop { get; init; } = true;

    public void Validate(Skeleton skeleton)
    {
        ArgumentNullException.ThrowIfNull(skeleton);
        if (string.IsNullOrWhiteSpace(Name) || !float.IsFinite(DurationSeconds) || DurationSeconds <= 0)
            throw new InvalidDataException("Animation clips need a name and a finite positive duration.");
        foreach (var track in Tracks)
        {
            if (track.BoneIndex < 0 || track.BoneIndex >= skeleton.Bones.Count || track.Keys.Count == 0)
                throw new InvalidDataException("Animation tracks must target an existing bone and contain keys.");
            var last = -1f;
            foreach (var key in track.Keys)
            {
                var rotationLengthSquared = key.Rotation.LengthSquared();
                if (!float.IsFinite(key.Time) || key.Time < 0 || key.Time > DurationSeconds || key.Time <= last ||
                    !float.IsFinite(key.Rotation.X) || !float.IsFinite(key.Rotation.Y) || !float.IsFinite(key.Rotation.Z) || !float.IsFinite(key.Rotation.W) ||
                    !float.IsFinite(rotationLengthSquared) || rotationLengthSquared <= 1e-12f)
                    throw new InvalidDataException("Animation key times must increase within the clip duration, and rotations must be finite and non-zero.");
                last = key.Time;
            }
        }
    }

    public Matrix[] Sample(Skeleton skeleton, float time)
    {
        Validate(skeleton);
        var locals = new Matrix[skeleton.Bones.Count];
        SampleInto(skeleton, time, locals);
        return locals;
    }

    /// <summary>Samples into caller-owned storage after the clip has been validated.</summary>
    public void SampleInto(Skeleton skeleton, float time, Span<Matrix> locals)
    {
        ArgumentNullException.ThrowIfNull(skeleton);
        if (locals.Length != skeleton.Bones.Count) throw new ArgumentException("One local transform per bone is required.", nameof(locals));
        if (!float.IsFinite(time)) throw new ArgumentOutOfRangeException(nameof(time));
        time = Loop ? MathF.Max(0, time) % DurationSeconds : MathHelper.Clamp(time, 0, DurationSeconds);
        locals.Fill(Matrix.Identity);
        foreach (var track in Tracks)
        {
            var a = track.Keys[0]; var b = track.Keys[^1];
            for (var i = 1; i < track.Keys.Count; i++) if (time <= track.Keys[i].Time) { a = track.Keys[i - 1]; b = track.Keys[i]; break; }
            var amount = b.Time <= a.Time ? 0 : MathHelper.Clamp((time - a.Time) / (b.Time - a.Time), 0, 1);
            var translation = Vector3.Lerp(a.Translation, b.Translation, amount);
            var rotation = Quaternion.Slerp(Quaternion.Normalize(a.Rotation), Quaternion.Normalize(b.Rotation), amount);
            var scale = Vector3.Lerp(a.Scale, b.Scale, amount);
            locals[track.BoneIndex] = Matrix.CreateScale(scale) * Matrix.CreateFromQuaternion(rotation) * Matrix.CreateTranslation(translation);
        }
    }
}

public enum AnimationConditionMode { BoolTrue, BoolFalse, Greater, GreaterOrEqual, Less, LessOrEqual, Equal }
public sealed record AnimationCondition(string Parameter, AnimationConditionMode Mode, float Threshold = 0);
/// <summary>Higher priority wins; equal-priority rules keep their authored list order.</summary>
public sealed record AnimationGraphTransition(string From, string To, IReadOnlyList<AnimationCondition> Conditions,
    bool HasExitTime = false, float ExitTimeNormalized = 1f, int Priority = 0, float CrossFadeDurationSeconds = AnimationGraph.DefaultCrossFadeDurationSeconds);
/// <summary>Higher priority wins; equal-priority transitions keep their authored list order.</summary>
public sealed record AnimationTransition(string From, string To, string BoolParameter, int Priority = 0, float CrossFadeDurationSeconds = AnimationGraph.DefaultCrossFadeDurationSeconds);
public sealed class AnimationGraph
{
    public const float DefaultCrossFadeDurationSeconds = 0.12f;
    public required string InitialState { get; init; }
    public required IReadOnlyDictionary<string, AnimationClip3D> States { get; init; }
    public IReadOnlyList<AnimationTransition> Transitions { get; init; } = [];
    public IReadOnlyList<AnimationGraphTransition> Rules { get; init; } = [];
    public void Validate(Skeleton skeleton)
    {
        if (!States.ContainsKey(InitialState)) throw new InvalidDataException("Animation graph initial state is missing.");
        foreach (var (name, clip) in States) { if (string.IsNullOrWhiteSpace(name)) throw new InvalidDataException("Animation state names cannot be empty."); clip.Validate(skeleton); }
        foreach (var transition in Transitions) if (!States.ContainsKey(transition.From) || !States.ContainsKey(transition.To) || string.IsNullOrWhiteSpace(transition.BoolParameter) || !float.IsFinite(transition.CrossFadeDurationSeconds) || transition.CrossFadeDurationSeconds < 0) throw new InvalidDataException("Animation graph transition is invalid.");
        foreach (var rule in Rules)
        {
            if (!States.ContainsKey(rule.From) || !States.ContainsKey(rule.To) || !float.IsFinite(rule.ExitTimeNormalized) || rule.ExitTimeNormalized < 0 || rule.ExitTimeNormalized > 1 || !float.IsFinite(rule.CrossFadeDurationSeconds) || rule.CrossFadeDurationSeconds < 0)
                throw new InvalidDataException("Animation graph rule has an invalid state or exit time.");
            if (rule.Conditions.Any(condition => string.IsNullOrWhiteSpace(condition.Parameter) || !float.IsFinite(condition.Threshold)))
                throw new InvalidDataException("Animation graph conditions need named parameters and finite thresholds.");
        }
    }
}

public sealed class AnimationGraphPlayer
{
    private const float DefaultCrossFadeDurationSeconds = AnimationGraph.DefaultCrossFadeDurationSeconds;
    private readonly AnimationGraph _graph;
    private readonly Skeleton _skeleton;
    private readonly Matrix[] _previousPose;
    private float _blendElapsed;
    private float _blendDuration;
    private readonly Dictionary<string, bool> _bools = new(StringComparer.Ordinal);
    private readonly Dictionary<string, float> _floats = new(StringComparer.Ordinal);
    public string State { get; private set; }
    public float TimeSeconds { get; private set; }
    /// <summary>Reusable local-pose storage; its contents are overwritten by each Update call.</summary>
    public Matrix[] LocalPose { get; }

    public AnimationGraphPlayer(AnimationGraph graph, Skeleton skeleton)
    {
        _graph = graph ?? throw new ArgumentNullException(nameof(graph));
        _skeleton = skeleton ?? throw new ArgumentNullException(nameof(skeleton));
        _graph.Validate(_skeleton);
        State = _graph.InitialState;
        LocalPose = new Matrix[_skeleton.Bones.Count];
        _previousPose = new Matrix[_skeleton.Bones.Count];
        _graph.States[State].SampleInto(_skeleton, 0, LocalPose);
        Array.Copy(LocalPose, _previousPose, LocalPose.Length);
    }
    public void SetBool(string name, bool value) => _bools[name] = value;
    public void SetFloat(string name, float value)
    {
        if (!float.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value));
        _floats[name] = value;
    }
    public bool GetBool(string name) => _bools.GetValueOrDefault(name);
    public float GetFloat(string name) => _floats.GetValueOrDefault(name);
    public void Play(string state, bool restart = false)
    {
        if (!_graph.States.ContainsKey(state)) throw new KeyNotFoundException($"Animation state '{state}' does not exist.");
        if (state == State && !restart) return;
        if (state == State)
        {
            Array.Copy(LocalPose, _previousPose, LocalPose.Length);
            TimeSeconds = 0;
            _blendElapsed = 0;
            _blendDuration = DefaultCrossFadeDurationSeconds;
            return;
        }
        BeginTransition(state, DefaultCrossFadeDurationSeconds);
    }
    public void Update(float deltaSeconds)
    {
        if (!float.IsFinite(deltaSeconds) || deltaSeconds < 0) throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
        var clip = _graph.States[State];
        var normalizedTime = clip.Loop
            ? (TimeSeconds % clip.DurationSeconds) / clip.DurationSeconds
            : MathHelper.Clamp(TimeSeconds / clip.DurationSeconds, 0f, 1f);
        AnimationGraphTransition? rule = null;
        foreach (var candidate in _graph.Rules)
            if (candidate.From == State && (rule is null || candidate.Priority > rule.Priority) &&
                (!candidate.HasExitTime || normalizedTime >= candidate.ExitTimeNormalized) && candidate.Conditions.All(Evaluate)) rule = candidate;
        AnimationTransition? transition = null;
        foreach (var candidate in _graph.Transitions)
            if (candidate.From == State && (transition is null || candidate.Priority > transition.Priority) && _bools.GetValueOrDefault(candidate.BoolParameter)) transition = candidate;

        if (rule is not null && (transition is null || rule.Priority >= transition.Priority))
            BeginTransition(rule.To, rule.CrossFadeDurationSeconds);
        else if (transition is not null)
            BeginTransition(transition.To, transition.CrossFadeDurationSeconds);
        clip = _graph.States[State];
        TimeSeconds += deltaSeconds;
        clip.SampleInto(_skeleton, TimeSeconds, LocalPose);
        if (_blendDuration > 0)
        {
            _blendElapsed = Math.Min(_blendDuration, _blendElapsed + deltaSeconds);
            var amount = _blendElapsed / _blendDuration;
            for (var i = 0; i < LocalPose.Length; i++) LocalPose[i] = Blend(_previousPose[i], LocalPose[i], amount);
            if (_blendElapsed >= _blendDuration) _blendDuration = 0;
        }
        else Array.Copy(LocalPose, _previousPose, LocalPose.Length);
    }

    private void BeginTransition(string nextState, float crossFadeDuration)
    {
        if (nextState == State) return;
        Array.Copy(LocalPose, _previousPose, LocalPose.Length);
        State = nextState;
        TimeSeconds = 0;
        _blendElapsed = 0;
        _blendDuration = crossFadeDuration;
    }

    private static Matrix Blend(Matrix from, Matrix to, float amount)
    {
        if (!from.Decompose(out var fromScale, out var fromRotation, out var fromTranslation) ||
            !to.Decompose(out var toScale, out var toRotation, out var toTranslation)) return to;
        return Matrix.CreateScale(Vector3.Lerp(fromScale, toScale, amount)) *
               Matrix.CreateFromQuaternion(Quaternion.Slerp(fromRotation, toRotation, amount)) *
               Matrix.CreateTranslation(Vector3.Lerp(fromTranslation, toTranslation, amount));
    }

    private bool Evaluate(AnimationCondition condition)
    {
        if (condition.Mode == AnimationConditionMode.BoolTrue) return _bools.GetValueOrDefault(condition.Parameter);
        if (condition.Mode == AnimationConditionMode.BoolFalse) return !_bools.GetValueOrDefault(condition.Parameter);
        var value = _floats.GetValueOrDefault(condition.Parameter);
        return condition.Mode switch
        {
            AnimationConditionMode.Greater => value > condition.Threshold,
            AnimationConditionMode.GreaterOrEqual => value >= condition.Threshold,
            AnimationConditionMode.Less => value < condition.Threshold,
            AnimationConditionMode.LessOrEqual => value <= condition.Threshold,
            AnimationConditionMode.Equal => MathF.Abs(value - condition.Threshold) < 1e-5f,
            _ => false
        };
    }
}

public struct AnimationPlayerComponent { public AnimationGraphPlayer? Player; }

public sealed class AnimationGraphSystem : IVirgoSystem
{
    public void Initialize(RuntimeHost runtime) => ArgumentNullException.ThrowIfNull(runtime);
    public void Update(RuntimeHost runtime, in FrameTime time)
    {
        var deltaSeconds = time.DeltaSeconds;
        runtime.World.ForEach<AnimationPlayerComponent, Transform3D>((Entity _, ref AnimationPlayerComponent player, ref Transform3D __) => player.Player?.Update(deltaSeconds));
    }
}
