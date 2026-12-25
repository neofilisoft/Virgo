using System.Collections.Concurrent;

namespace Virgo.Core.Jobs;

public enum JobPriority
{
    High = 0,
    Normal = 1,
    Low = 2
}

public sealed record JobSystemSettings(
    int? WorkerCount = null,
    int MaxQueueCapacity = 4096,
    int ShutdownTimeoutMs = 3000)
{
    public int ResolvedWorkerCount => WorkerCount is > 0
        ? WorkerCount.Value
        : Math.Max(1, Environment.ProcessorCount - 1);
}

/// <summary>Lightweight completion handle for a scheduled job or batch of jobs.</summary>
public sealed class JobHandle
{
    private readonly ManualResetEventSlim _done = new(false);
    private Exception? _exception;
    private int _remaining;

    public static JobHandle Completed { get; } = CreateCompleted();

    public bool IsCompleted => Volatile.Read(ref _remaining) == 0;

    internal JobHandle(int count)
    {
        _remaining = Math.Max(0, count);
        if (_remaining == 0)
            _done.Set();
    }

    private static JobHandle CreateCompleted() => new(0);

    internal void SignalSuccess()
    {
        if (Interlocked.Decrement(ref _remaining) <= 0)
            _done.Set();
    }

    internal void SignalFault(Exception ex)
    {
        Interlocked.CompareExchange(ref _exception, ex, null);
        if (Interlocked.Decrement(ref _remaining) <= 0)
            _done.Set();
    }

    public bool TryGetException(out Exception? exception)
    {
        exception = Volatile.Read(ref _exception);
        return exception is not null;
    }

    public void Wait()
    {
        _done.Wait();
        var ex = Volatile.Read(ref _exception);
        if (ex is not null)
            throw new AggregateException("One or more jobs faulted during execution.", ex);
    }

    public bool Wait(TimeSpan timeout)
    {
        if (!_done.Wait(timeout)) return false;
        var ex = Volatile.Read(ref _exception);
        if (ex is not null)
            throw new AggregateException("One or more jobs faulted during execution.", ex);
        return true;
    }
}

/// <summary>Priority-aware, dependency-supporting multi-threaded job scheduler.</summary>
public sealed class JobSystem : IDisposable
{
    private readonly JobSystemSettings _settings;
    private readonly ConcurrentQueue<JobItem>[] _queues;
    private readonly SemaphoreSlim _signal = new(0);
    private readonly CancellationTokenSource _cts = new();
    private readonly Thread[] _workers;
    private int _queuedCount;
    private bool _disposed;

    public int WorkerCount => _workers.Length;

    public JobSystem(JobSystemSettings? settings = null)
    {
        _settings = settings ?? new JobSystemSettings();
        if (_settings.MaxQueueCapacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(settings), "MaxQueueCapacity must be positive.");

        _queues =
        [
            new ConcurrentQueue<JobItem>(),
            new ConcurrentQueue<JobItem>(),
            new ConcurrentQueue<JobItem>()
        ];

        int count = _settings.ResolvedWorkerCount;
        _workers = new Thread[count];
        for (int i = 0; i < count; i++)
        {
            var thread = new Thread(WorkerLoop)
            {
                IsBackground = true,
                Name = $"VirgoJobWorker-{i}"
            };
            thread.Start();
            _workers[i] = thread;
        }
    }

    public JobHandle Schedule(Action work, JobPriority priority = JobPriority.Normal, params JobHandle[] dependencies)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(work);

        var handle = new JobHandle(1);
        Action wrapped = dependencies is { Length: > 0 }
            ? () =>
            {
                foreach (var dep in dependencies)
                    dep.Wait();
                work();
            }
            : work;

        Enqueue(new JobItem(wrapped, handle), priority);
        return handle;
    }

    public JobHandle ParallelFor(int count, int batchSize, Action<int> body, JobPriority priority = JobPriority.Normal)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(body);
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        if (batchSize <= 0) throw new ArgumentOutOfRangeException(nameof(batchSize));
        if (count == 0) return JobHandle.Completed;

        int batchCount = (count + batchSize - 1) / batchSize;
        var handle = new JobHandle(batchCount);

        for (int b = 0; b < batchCount; b++)
        {
            int start = b * batchSize;
            int end = Math.Min(count, start + batchSize);
            Enqueue(new JobItem(() =>
            {
                for (int i = start; i < end; i++)
                    body(i);
            }, handle), priority);
        }

        return handle;
    }

    public static JobHandle Combine(params JobHandle[] handles)
    {
        if (handles is null || handles.Length == 0)
            return JobHandle.Completed;

        var combined = new JobHandle(handles.Length);
        foreach (var h in handles)
        {
            if (h.IsCompleted)
            {
                if (h.TryGetException(out var ex) && ex is not null) combined.SignalFault(ex);
                else combined.SignalSuccess();
            }
            else
            {
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        h.Wait();
                        combined.SignalSuccess();
                    }
                    catch (Exception ex)
                    {
                        combined.SignalFault(ex);
                    }
                });
            }
        }
        return combined;
    }

    private void Enqueue(JobItem item, JobPriority priority)
    {
        if (Interlocked.Increment(ref _queuedCount) > _settings.MaxQueueCapacity)
        {
            Interlocked.Decrement(ref _queuedCount);
            throw new InvalidOperationException("JobSystem queue capacity exceeded.");
        }

        int idx = Math.Clamp((int)priority, 0, _queues.Length - 1);
        _queues[idx].Enqueue(item);
        _signal.Release();
    }

    private void WorkerLoop()
    {
        var token = _cts.Token;
        while (!token.IsCancellationRequested)
        {
            try
            {
                _signal.Wait(token);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            if (TryDequeue(out var item))
            {
                Interlocked.Decrement(ref _queuedCount);
                try
                {
                    item.Work();
                    item.Handle.SignalSuccess();
                }
                catch (Exception ex)
                {
                    item.Handle.SignalFault(ex);
                }
            }
        }
    }

    private bool TryDequeue(out JobItem item)
    {
        for (int i = 0; i < _queues.Length; i++)
        {
            if (_queues[i].TryDequeue(out item))
                return true;
        }
        item = default;
        return false;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(JobSystem));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts.Cancel();
        foreach (var thread in _workers)
            thread.Join(_settings.ShutdownTimeoutMs);
        _signal.Dispose();
        _cts.Dispose();
    }

    private readonly record struct JobItem(Action Work, JobHandle Handle);
}
