using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;

namespace Virgo.Core.Audio;

public enum AudioSpeakerMode
{
    Stereo,
    Surround51,
    Surround71
}

public sealed record AudioSpatialSettings(
    float DefaultMaxDistance = 40f,
    float CenterChannelWeight = 0.7f,
    float LfeChannelWeight = 0.25f);
public readonly record struct SurroundChannelGains(
    float FrontLeft,
    float FrontRight,
    float Center,
    float Lfe,
    float SurroundLeft,
    float SurroundRight,
    float RearLeft = 0f,
    float RearRight = 0f);

public sealed class AudioListener3D
{
    public Vector3 Position { get; set; }
    public Vector3 Forward { get; set; } = Vector3.Forward;
    public Vector3 Up { get; set; } = Vector3.Up;
    public Vector3 Velocity { get; set; }

    internal AudioListener ToXnaListener() => new()
    {
        Position = Position,
        Forward = Forward.LengthSquared() > 1e-6f ? Vector3.Normalize(Forward) : Vector3.Forward,
        Up = Up.LengthSquared() > 1e-6f ? Vector3.Normalize(Up) : Vector3.Up,
        Velocity = Velocity
    };
}

public sealed class AudioEmitter3D
{
    public Vector3 Position { get; set; }
    public Vector3 Velocity { get; set; }
    public float MinDistance { get; set; } = 1f;
    public float MaxDistance { get; set; } = 40f;
    public float DopplerScale { get; set; } = 1f;

    internal AudioEmitter ToXnaEmitter() => new()
    {
        Position = Position,
        Velocity = Velocity,
        DopplerScale = Math.Max(0f, DopplerScale)
    };
}

public sealed class AudioEngine : IDisposable
{
    private readonly Dictionary<string, SoundEffect> _effects = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<SoundEffectInstance> _active3D = [];
    private readonly List<OggAudioStream> _streams = [];

    public AudioSpeakerMode SpeakerMode { get; set; } = AudioSpeakerMode.Stereo;
    public float MasterVolume { get; set; } = 1f;
    public AudioSpatialSettings SpatialSettings { get; set; } = new();
    public AudioListener3D Listener { get; } = new();

    public void Load(string id, string file)
    {
        if (Path.GetExtension(file).Equals(".ogg", StringComparison.OrdinalIgnoreCase))
        {
            using var fs = File.OpenRead(file);
            _effects[id] = OggAudioStream.DecodeToSoundEffect(fs);
            return;
        }
        _effects[id] = SoundEffect.FromFile(file);
    }

    public void LoadFromBytes(string id, byte[] data, string extension = ".wav")
    {
        ArgumentNullException.ThrowIfNull(data);
        using var ms = new MemoryStream(data, writable: false);
        _effects[id] = extension.Equals(".ogg", StringComparison.OrdinalIgnoreCase)
            ? OggAudioStream.DecodeToSoundEffect(ms)
            : SoundEffect.FromStream(ms);
    }

    public OggAudioStream OpenOggStream(string filePath, AudioStreamSettings? settings = null)
    {
        var effective = settings ?? new AudioStreamSettings(DefaultVolume: MasterVolume);
        var stream = new OggAudioStream(filePath, effective);
        _streams.Add(stream);
        return stream;
    }

    public OggAudioStream OpenOggStream(Stream oggStream, bool closeOnDispose = true, AudioStreamSettings? settings = null)
    {
        var effective = settings ?? new AudioStreamSettings(DefaultVolume: MasterVolume);
        var stream = new OggAudioStream(oggStream, closeOnDispose, effective);
        _streams.Add(stream);
        return stream;
    }

    public void Play(string id, float volume = 1f, float pitch = 0f, float pan = 0f)
    {
        if (_effects.TryGetValue(id, out var effect))
        {
            effect.Play(
                Math.Clamp(volume * MasterVolume, 0f, 1f),
                Math.Clamp(pitch, -1f, 1f),
                Math.Clamp(pan, -1f, 1f));
        }
    }

    /// <summary>Plays a 3D positioned sound using MonoGame spatialization and distance attenuation.</summary>
    public SoundEffectInstance? Play3D(string id, AudioEmitter3D emitter, float volume = 1f, float pitch = 0f, bool looped = false)
    {
        ArgumentNullException.ThrowIfNull(emitter);
        CleanupStoppedInstances();
        if (!_effects.TryGetValue(id, out var effect)) return null;

        var instance = effect.CreateInstance();
        instance.IsLooped = looped;
        instance.Pitch = Math.Clamp(pitch, -1f, 1f);
        instance.Volume = Math.Clamp(volume * MasterVolume * ComputeDistanceAttenuation(Listener.Position, emitter), 0f, 1f);
        instance.Apply3D(Listener.ToXnaListener(), emitter.ToXnaEmitter());
        instance.Play();
        _active3D.Add(instance);
        return instance;
    }

    public SurroundChannelGains ComputeSpatialGains(Vector3 sourcePosition, float? maxDistance = null)
    {
        float effectiveMaxDist = maxDistance ?? SpatialSettings.DefaultMaxDistance;
        var forward = Listener.Forward.LengthSquared() > 1e-6f ? Vector3.Normalize(Listener.Forward) : Vector3.Forward;
        var up = Listener.Up.LengthSquared() > 1e-6f ? Vector3.Normalize(Listener.Up) : Vector3.Up;
        var right = Vector3.Cross(forward, up);
        if (right.LengthSquared() < 1e-6f) right = Vector3.Right;
        else right.Normalize();

        var delta = sourcePosition - Listener.Position;
        float dist = delta.Length();
        float atten = effectiveMaxDist <= 0f ? 1f : Math.Clamp(1f - dist / effectiveMaxDist, 0f, 1f);
        if (dist < 1e-4f)
            return new SurroundChannelGains(atten, atten, SpeakerMode == AudioSpeakerMode.Stereo ? 0f : atten * 0.5f, atten * SpatialSettings.LfeChannelWeight, 0f, 0f);

        var dir = delta / dist;
        float x = Vector3.Dot(dir, right);   // -1 left, +1 right
        float z = Vector3.Dot(dir, forward); // +1 front, -1 back

        if (SpeakerMode == AudioSpeakerMode.Stereo)
        {
            float left = Math.Clamp(0.5f * (1f - x), 0f, 1f) * atten;
            float rightGain = Math.Clamp(0.5f * (1f + x), 0f, 1f) * atten;
            return new SurroundChannelGains(left, rightGain, 0f, 0f, 0f, 0f);
        }

        float frontWeight = Math.Clamp((z + 1f) * 0.5f, 0f, 1f);
        float rearWeight = 1f - frontWeight;
        float leftWeight = Math.Clamp(0.5f * (1f - x), 0f, 1f);
        float rightWeight = Math.Clamp(0.5f * (1f + x), 0f, 1f);
        float center = Math.Clamp(1f - MathF.Abs(x), 0f, 1f) * Math.Max(0f, z) * atten * SpatialSettings.CenterChannelWeight;
        float lfe = atten * SpatialSettings.LfeChannelWeight;

        if (SpeakerMode == AudioSpeakerMode.Surround51)
        {
            return new SurroundChannelGains(
                FrontLeft: leftWeight * frontWeight * atten,
                FrontRight: rightWeight * frontWeight * atten,
                Center: center,
                Lfe: lfe,
                SurroundLeft: leftWeight * rearWeight * atten,
                SurroundRight: rightWeight * rearWeight * atten);
        }

        float sideWeight = 1f - MathF.Abs(z);
        float backOnly = Math.Clamp(-z, 0f, 1f);
        return new SurroundChannelGains(
            FrontLeft: leftWeight * frontWeight * atten,
            FrontRight: rightWeight * frontWeight * atten,
            Center: center,
            Lfe: lfe,
            SurroundLeft: leftWeight * sideWeight * atten,
            SurroundRight: rightWeight * sideWeight * atten,
            RearLeft: leftWeight * backOnly * atten,
            RearRight: rightWeight * backOnly * atten);
    }

    public static float ComputeDistanceAttenuation(Vector3 listenerPos, AudioEmitter3D emitter)
    {
        float dist = Vector3.Distance(listenerPos, emitter.Position);
        if (dist <= emitter.MinDistance) return 1f;
        if (dist >= emitter.MaxDistance || emitter.MaxDistance <= emitter.MinDistance) return 0f;
        return 1f - (dist - emitter.MinDistance) / (emitter.MaxDistance - emitter.MinDistance);
    }

    private void CleanupStoppedInstances()
    {
        for (int i = _active3D.Count - 1; i >= 0; i--)
        {
            if (_active3D[i].State == SoundState.Stopped)
            {
                _active3D[i].Dispose();
                _active3D.RemoveAt(i);
            }
        }
    }

    public void Dispose()
    {
        foreach (var stream in _streams) stream.Dispose();
        _streams.Clear();
        foreach (var inst in _active3D) inst.Dispose();
        _active3D.Clear();
        foreach (var effect in _effects.Values) effect.Dispose();
        _effects.Clear();
    }
}
