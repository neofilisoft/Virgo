using System.Diagnostics;

namespace Virgo.Runtime.Performance;

public readonly record struct PerformanceSnapshot(
    double FrameTimeMilliseconds,
    double UpdateTimeMilliseconds,
    double DrawTimeMilliseconds,
    double AverageFrameTimeMilliseconds,
    double MaximumFrameTimeMilliseconds,
    double FramesPerSecond,
    long Frames,
    long UpdateCalls,
    long DrawCalls,
    int FixedUpdatesLastFrame);

/// <summary>Thread-safe rolling timing data for editor diagnostics and runtime telemetry.</summary>
public sealed class PerformanceMonitor
{
    private const int SampleCount = 120;
    private readonly object _gate = new();
    private readonly double[] _frameSamples = new double[SampleCount];
    private int _sampleHead;
    private int _sampleSize;
    private double _windowSeconds;
    private long _windowFrames;
    private double _frameMs;
    private double _updateMs;
    private double _drawMs;
    private double _maxFrameMs;
    private double _fps;
    private long _frames;
    private long _updateCalls;
    private long _drawCalls;
    private int _fixedUpdates;

    public void BeginFrame(double frameDeltaSeconds)
    {
        if (!double.IsFinite(frameDeltaSeconds) || frameDeltaSeconds < 0) throw new ArgumentOutOfRangeException(nameof(frameDeltaSeconds));
        lock (_gate)
        {
            _frameMs = frameDeltaSeconds * 1000;
            _updateMs = 0;
            _drawMs = 0;
            _fixedUpdates = 0;
            _frames++;
            _windowFrames++;
            _windowSeconds += frameDeltaSeconds;
            _frameSamples[_sampleHead] = _frameMs;
            _sampleHead = (_sampleHead + 1) % SampleCount;
            _sampleSize = Math.Min(_sampleSize + 1, SampleCount);
            _maxFrameMs = Math.Max(_maxFrameMs, _frameMs);
            if (_windowSeconds >= 0.5)
            {
                _fps = _windowSeconds > 0 ? _windowFrames / _windowSeconds : 0;
                _windowFrames = 0;
                _windowSeconds = 0;
            }
        }
    }

    public void RecordUpdate(TimeSpan elapsed, int fixedUpdates)
    {
        lock (_gate) { _updateMs = elapsed.TotalMilliseconds; _updateCalls++; _fixedUpdates = fixedUpdates; }
    }

    public void RecordDraw(TimeSpan elapsed)
    {
        lock (_gate) { _drawMs = elapsed.TotalMilliseconds; _drawCalls++; }
    }

    public PerformanceSnapshot Snapshot()
    {
        lock (_gate)
        {
            double total = 0;
            for (var i = 0; i < _sampleSize; i++) total += _frameSamples[i];
            var average = _sampleSize == 0 ? 0 : total / _sampleSize;
            return new(_frameMs, _updateMs, _drawMs, average, _maxFrameMs, _fps, _frames, _updateCalls, _drawCalls, _fixedUpdates);
        }
    }

    public static TimeSpan Measure(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        var timer = Stopwatch.StartNew();
        action();
        timer.Stop();
        return timer.Elapsed;
    }
}
