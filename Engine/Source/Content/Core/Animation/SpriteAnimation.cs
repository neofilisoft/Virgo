using Microsoft.Xna.Framework;

namespace Virgo.Core.Animation;

public readonly record struct SpriteFrame(Rectangle Source, float DurationSeconds);

public sealed class SpriteClip
{
    public required string Name { get; init; }
    public required IReadOnlyList<SpriteFrame> Frames { get; init; }
    public bool Loop { get; init; } = true;
    public float Duration => Frames.Sum(frame => frame.DurationSeconds);
}

public sealed class SpriteAnimator
{
    private float _time;
    private float _duration;
    public SpriteClip? Clip { get; private set; }
    public int FrameIndex { get; private set; }
    public bool Finished { get; private set; }

    public void Play(SpriteClip clip, bool restart = false)
    {
        ArgumentNullException.ThrowIfNull(clip);
        if (clip.Frames.Count == 0 || clip.Frames.Any(frame => frame.DurationSeconds <= 0))
            throw new ArgumentException("A clip needs frames with positive durations.", nameof(clip));
        if (!restart && ReferenceEquals(Clip, clip)) return;
        _duration = clip.Duration;
        if (!float.IsFinite(_duration) || _duration <= 0) throw new ArgumentException("A clip needs a finite positive duration.", nameof(clip));
        Clip = clip; _time = 0; FrameIndex = 0; Finished = false;
    }

    public SpriteFrame Update(float deltaSeconds)
    {
        var clip = Clip ?? throw new InvalidOperationException("No sprite clip is playing.");
        if (deltaSeconds < 0 || !float.IsFinite(deltaSeconds)) throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
        if (clip.Frames.Count == 0 || !float.IsFinite(_duration) || _duration <= 0)
        {
            FrameIndex = 0;
            Finished = true;
            _time = 0;
            return default;
        }
        if (!Finished) _time += deltaSeconds;
        if (clip.Loop) _time %= _duration;
        else if (_time >= _duration) { _time = _duration; Finished = true; }
        var t = 0f; FrameIndex = clip.Frames.Count - 1;
        for (var i = 0; i < clip.Frames.Count; i++) { t += clip.Frames[i].DurationSeconds; if (_time < t) { FrameIndex = i; break; } }
        return clip.Frames[FrameIndex];
    }
}
