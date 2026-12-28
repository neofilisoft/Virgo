using System.Buffers.Binary;

namespace Virgo.Core.Network;

/// <summary>One remote procedure call as it travels on the wire.</summary>
public readonly record struct RemoteCallMessage(int CallId, int Sequence, byte[] Arguments)
{
    public byte[] ToPayload()
    {
        var payload = new byte[12 + Arguments.Length];
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(0), CallId);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(4), Sequence);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(8), Arguments.Length);
        Arguments.CopyTo(payload, 12);
        return payload;
    }

    public static RemoteCallMessage FromPayload(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 12) throw new NetworkProtocolException("Remote call payload is truncated.");
        int callId = BinaryPrimitives.ReadInt32LittleEndian(payload);
        int sequence = BinaryPrimitives.ReadInt32LittleEndian(payload[4..]);
        int length = BinaryPrimitives.ReadInt32LittleEndian(payload[8..]);
        if (length < 0 || 12 + length != payload.Length)
            throw new NetworkProtocolException("Remote call argument length does not match the payload.");
        return new RemoteCallMessage(callId, sequence, payload[12..].ToArray());
    }
}

/// <summary>Reply to a <see cref="RemoteCallMessage"/>, correlated by sequence.</summary>
public readonly record struct RemoteResponseMessage(int Sequence, bool Success, string Error, byte[] Result)
{
    public byte[] ToPayload()
    {
        using var stream = new MemoryStream(16 + Result.Length);
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(Sequence);
            writer.Write(Success);
            NetworkPayload.WriteString(writer, Error);
            NetworkPayload.WriteBytes(writer, Result);
        }
        return stream.ToArray();
    }

    public static RemoteResponseMessage FromPayload(ReadOnlySpan<byte> payload)
    {
        try
        {
            using var reader = NetworkPayload.OpenReader(payload);
            int sequence = reader.ReadInt32();
            bool success = reader.ReadBoolean();
            string error = NetworkPayload.ReadString(reader);
            byte[] result = NetworkPayload.ReadBytes(reader);
            return new RemoteResponseMessage(sequence, success, error, result);
        }
        catch (EndOfStreamException exception)
        {
            throw new NetworkProtocolException("Remote response payload is truncated.", exception);
        }
    }
}

/// <summary>Context handed to a server-side RPC handler.</summary>
public readonly record struct RemoteCallContext(int CallerPlayerId, int CallId, int Sequence);

/// <summary>Server-side handler for one remote call id.</summary>
public delegate byte[] RemoteCallHandler(in RemoteCallContext context, ReadOnlySpan<byte> arguments);

/// <summary>
/// Data-driven RPC dispatch table: procedure ids map to handlers, so behaviour is registered as data
/// rather than reached through reflection or per-type switch statements.
/// </summary>
public sealed class RemoteCallRegistry
{
    public const int MaxCallId = 255;

    private readonly RemoteCallHandler?[] _handlers = new RemoteCallHandler?[MaxCallId + 1];

    public int RegisteredCount { get; private set; }

    public RemoteCallRegistry Register(int callId, RemoteCallHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (callId is < 0 or > MaxCallId) throw new ArgumentOutOfRangeException(nameof(callId), $"Call ids must be 0-{MaxCallId}.");
        if (_handlers[callId] is not null) throw new InvalidOperationException($"Call id {callId} is already registered.");
        _handlers[callId] = handler;
        RegisteredCount++;
        return this;
    }

    public bool TryRegister(int callId, RemoteCallHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (callId is < 0 or > MaxCallId || _handlers[callId] is not null) return false;
        _handlers[callId] = handler;
        RegisteredCount++;
        return true;
    }

    public bool IsRegistered(int callId) => callId is >= 0 and <= MaxCallId && _handlers[callId] is not null;

    public RemoteCallHandler? Get(int callId) => callId is >= 0 and <= MaxCallId ? _handlers[callId] : null;

    /// <summary>Dispatches a call. Returns false with <paramref name="error"/> when the id is unknown or the handler throws.</summary>
    public bool TryDispatch(in RemoteCallContext context, ReadOnlySpan<byte> arguments, out byte[] result, out string error)
    {
        var handler = Get(context.CallId);
        if (handler is null)
        {
            result = [];
            error = $"Unknown remote call id {context.CallId}.";
            return false;
        }

        try
        {
            result = handler(context, arguments) ?? [];
            error = string.Empty;
            return true;
        }
        catch (Exception exception)
        {
            result = [];
            error = $"{exception.GetType().Name}: {exception.Message}";
            return false;
        }
    }
}

/// <summary>Client-side bookkeeping that correlates remote call replies with the awaiting caller.</summary>
public sealed class RemoteCallTracker : IDisposable
{
    private readonly Dictionary<int, TaskCompletionSource<RemoteResponseMessage>> _pending = [];
    private readonly object _gate = new();
    private int _sequence;
    private bool _disposed;

    public int PendingCount
    {
        get { lock (_gate) return _pending.Count; }
    }

    /// <summary>Reserves a sequence number and returns the outgoing message plus the awaitable reply.</summary>
    public (RemoteCallMessage Message, Task<RemoteResponseMessage> Response) Create(int callId, ReadOnlySpan<byte> arguments)
    {
        ThrowIfDisposed();
        if (callId is < 0 or > RemoteCallRegistry.MaxCallId) throw new ArgumentOutOfRangeException(nameof(callId));
        if (arguments.Length > NetworkFrameHeader.MaxPayloadLength - 12) throw new ArgumentOutOfRangeException(nameof(arguments));

        int sequence = Interlocked.Increment(ref _sequence);
        var completion = new TaskCompletionSource<RemoteResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate) _pending[sequence] = completion;

        return (new RemoteCallMessage(callId, sequence, arguments.ToArray()), completion.Task);
    }

    /// <summary>Completes the awaiting task for a reply. Returns false when the sequence is unknown or already settled.</summary>
    public bool TryComplete(RemoteResponseMessage response)
    {
        TaskCompletionSource<RemoteResponseMessage>? completion;
        lock (_gate)
        {
            if (!_pending.Remove(response.Sequence, out completion)) return false;
        }

        return completion.TrySetResult(response);
    }

    /// <summary>Fails every outstanding call, used when the session drops.</summary>
    public void FailAll(string error)
    {
        List<TaskCompletionSource<RemoteResponseMessage>> pending;
        lock (_gate)
        {
            pending = [.. _pending.Values];
            _pending.Clear();
        }

        foreach (var completion in pending)
            completion.TrySetResult(new RemoteResponseMessage(0, false, error, []));
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(RemoteCallTracker));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        FailAll("The network client was disposed.");
    }
}

