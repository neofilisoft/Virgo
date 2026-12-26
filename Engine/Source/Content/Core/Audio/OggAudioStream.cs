using Microsoft.Xna.Framework.Audio;
using NVorbis;

namespace Virgo.Core.Audio;

public sealed record AudioStreamSettings(
    int BufferSamples = 4096,
    int BufferCount = 3,
    bool Loop = true,
    float DefaultVolume = 1.0f);

/// <summary>Streams OGG Vorbis audio chunks via NVorbis and MonoGame DynamicSoundEffectInstance.</summary>
public sealed class OggAudioStream : IDisposable
{
    private readonly AudioStreamSettings _settings;
    private readonly VorbisReader _reader;
    private readonly DynamicSoundEffectInstance _instance;
    private readonly float[] _floatBuffer;
    private readonly byte[] _pcmBuffer;
    private readonly object _gate = new();
    private bool _disposed;

    public int SampleRate => _reader.SampleRate;
    public int Channels => _reader.Channels;
    public TimeSpan TotalTime => _reader.TotalTime;
    public TimeSpan Position
    {
        get { lock (_gate) return _reader.TimePosition; }
    }

    public bool IsLooping { get; set; }

    public float Volume
    {
        get => _instance.Volume;
        set => _instance.Volume = Math.Clamp(value, 0f, 1f);
    }

    public SoundState State => _instance.State;

    public OggAudioStream(string filePath, AudioStreamSettings? settings = null)
        : this(new VorbisReader(Path.GetFullPath(filePath)), settings)
    {
    }

    public OggAudioStream(Stream stream, bool closeOnDispose = true, AudioStreamSettings? settings = null)
        : this(new VorbisReader(stream, closeOnDispose), settings)
    {
    }

    private OggAudioStream(VorbisReader reader, AudioStreamSettings? settings)
    {
        _settings = settings ?? new AudioStreamSettings();
        if (_settings.BufferSamples <= 0)
            throw new ArgumentOutOfRangeException(nameof(settings), "BufferSamples must be positive.");
        if (_settings.BufferCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(settings), "BufferCount must be positive.");

        _reader = reader;
        IsLooping = _settings.Loop;

        var channels = _reader.Channels == 1 ? AudioChannels.Mono : AudioChannels.Stereo;
        _instance = new DynamicSoundEffectInstance(_reader.SampleRate, channels)
        {
            Volume = Math.Clamp(_settings.DefaultVolume, 0f, 1f)
        };

        int samplesPerBuffer = _settings.BufferSamples * _reader.Channels;
        _floatBuffer = new float[samplesPerBuffer];
        _pcmBuffer = new byte[samplesPerBuffer * 2];
        _instance.BufferNeeded += OnBufferNeeded;
    }

    public void Play()
    {
        ThrowIfDisposed();
        if (_instance.State == SoundState.Playing)
            return;

        while (_instance.PendingBufferCount < _settings.BufferCount)
        {
            if (!SubmitNextBuffer())
                break;
        }
        _instance.Play();
    }

    public void Pause()
    {
        ThrowIfDisposed();
        if (_instance.State == SoundState.Playing)
            _instance.Pause();
    }

    public void Stop()
    {
        ThrowIfDisposed();
        _instance.Stop(true);
        lock (_gate)
            _reader.TimePosition = TimeSpan.Zero;
    }

    public void Seek(TimeSpan position)
    {
        ThrowIfDisposed();
        lock (_gate)
        {
            var clamped = position < TimeSpan.Zero ? TimeSpan.Zero :
                position > _reader.TotalTime ? _reader.TotalTime : position;
            _reader.TimePosition = clamped;
        }
    }

    /// <summary>Decodes an entire short OGG Vorbis source into a reusable SoundEffect.</summary>
    public static SoundEffect DecodeToSoundEffect(Stream stream, bool closeOnDispose = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var reader = new VorbisReader(stream, closeOnDispose);
        var channels = reader.Channels == 1 ? AudioChannels.Mono : AudioChannels.Stereo;
        var floatChunk = new float[4096 * reader.Channels];
        using var ms = new MemoryStream();

        int read;
        while ((read = reader.ReadSamples(floatChunk, 0, floatChunk.Length)) > 0)
        {
            for (int i = 0; i < read; i++)
            {
                short s = FloatToInt16(floatChunk[i]);
                ms.WriteByte((byte)(s & 0xFF));
                ms.WriteByte((byte)((s >> 8) & 0xFF));
            }
        }

        return new SoundEffect(ms.ToArray(), reader.SampleRate, channels);
    }

    private void OnBufferNeeded(object? sender, EventArgs e)
    {
        if (_disposed) return;
        while (_instance.PendingBufferCount < _settings.BufferCount)
        {
            if (!SubmitNextBuffer())
                break;
        }
    }

    private bool SubmitNextBuffer()
    {
        int read;
        lock (_gate)
        {
            if (_disposed) return false;
            read = _reader.ReadSamples(_floatBuffer, 0, _floatBuffer.Length);
            if (read == 0 && IsLooping)
            {
                _reader.TimePosition = TimeSpan.Zero;
                read = _reader.ReadSamples(_floatBuffer, 0, _floatBuffer.Length);
            }
        }

        if (read <= 0)
            return false;

        int byteCount = read * 2;
        for (int i = 0; i < read; i++)
        {
            short s = FloatToInt16(_floatBuffer[i]);
            _pcmBuffer[i * 2] = (byte)(s & 0xFF);
            _pcmBuffer[i * 2 + 1] = (byte)((s >> 8) & 0xFF);
        }

        _instance.SubmitBuffer(_pcmBuffer, 0, byteCount);
        return true;
    }

    private static short FloatToInt16(float sample)
    {
        float clamped = Math.Clamp(sample, -1f, 1f);
        return (short)(clamped * short.MaxValue);
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(OggAudioStream));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _instance.BufferNeeded -= OnBufferNeeded;
        _instance.Stop(true);
        _instance.Dispose();
        _reader.Dispose();
    }
}
