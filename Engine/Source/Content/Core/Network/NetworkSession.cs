using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace Virgo.Core.Network;

/// <summary>Credentials and identity sent during the authentication step of the handshake.</summary>
public sealed record NetworkCredentials(
    string PlayerName,
    string? AccessToken = null,
    string ClientVersion = "1.0.0")
{
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(PlayerName) || PlayerName.Length > 64)
            throw new ArgumentException("Player name must be 1-64 characters.", nameof(PlayerName));
        if (ClientVersion is null || ClientVersion.Length > 32)
            throw new ArgumentException("Client version must be at most 32 characters.", nameof(ClientVersion));
    }
}

/// <summary>Result of a successful join, including the authoritative identifier assigned by the server.</summary>
public sealed record NetworkJoinResult(int PlayerId, int TickRate, string ServerName);

/// <summary>Rejection details returned to a client that failed to join.</summary>
public sealed record NetworkJoinRejection(NetworkDisconnectReason Reason, string Message);

/// <summary>Validates client credentials on the server.</summary>
public interface INetworkAuthenticator
{
    /// <summary>Returns a player id greater than zero on success; otherwise a rejection reason and message.</summary>
    bool TryAuthenticate(NetworkCredentials credentials, EndPoint? remoteEndPoint, out int playerId, out NetworkJoinRejection? rejection);
}

/// <summary>Per-server configuration consumed by the handshake and tick loop.</summary>
public sealed record NetworkServerOptions(
    string ServerName = "Virgo Server",
    int TickRate = 30,
    int MaxPlayers = 16,
    int HandshakeTimeoutMs = 5000,
    int MaxSnapshotEntities = 512)
{
    public NetworkServerOptions Validate()
    {
        if (TickRate is < 1 or > 240) throw new ArgumentOutOfRangeException(nameof(TickRate), "Tick rate must be between 1 and 240.");
        if (MaxPlayers is < 1 or > 4096) throw new ArgumentOutOfRangeException(nameof(MaxPlayers), "Max players must be between 1 and 4096.");
        if (HandshakeTimeoutMs is < 100 or > 120_000) throw new ArgumentOutOfRangeException(nameof(HandshakeTimeoutMs), "Handshake timeout must be between 100 and 120000 ms.");
        if (MaxSnapshotEntities is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(MaxSnapshotEntities), "Max snapshot entities must be between 1 and 65535.");
        return this;
    }
}

/// <summary>Default authenticator: accepts any well formed name and assigns sequential ids.</summary>
public sealed class SequentialNetworkAuthenticator : INetworkAuthenticator
{
    private int _next;

    public bool TryAuthenticate(NetworkCredentials credentials, EndPoint? remoteEndPoint, out int playerId, out NetworkJoinRejection? rejection)
    {
        try
        {
            credentials.Validate();
        }
        catch (ArgumentException exception)
        {
            playerId = 0;
            rejection = new NetworkJoinRejection(NetworkDisconnectReason.ProtocolViolation, exception.Message);
            return false;
        }

        playerId = Interlocked.Increment(ref _next);
        rejection = null;
        return true;
    }
}

/// <summary>
/// Authenticator that requires an access token whose SHA-256 matches a registered hash.
/// Tokens are compared in constant time so timing cannot leak prefixes.
/// </summary>
public sealed class TokenNetworkAuthenticator : INetworkAuthenticator
{
    private readonly Dictionary<string, byte[]> _tokenHashes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _playerIds = new(StringComparer.Ordinal);
    private int _next;

    public void RegisterPlayer(string playerName, string accessToken, int? playerId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(playerName);
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        _tokenHashes[playerName] = SHA256.HashData(Encoding.UTF8.GetBytes(accessToken));
        _playerIds[playerName] = playerId ?? Interlocked.Increment(ref _next);
    }

    public bool TryAuthenticate(NetworkCredentials credentials, EndPoint? remoteEndPoint, out int playerId, out NetworkJoinRejection? rejection)
    {
        ArgumentNullException.ThrowIfNull(credentials);
        playerId = 0;
        rejection = null;

        try
        {
            credentials.Validate();
        }
        catch (ArgumentException exception)
        {
            rejection = new NetworkJoinRejection(NetworkDisconnectReason.ProtocolViolation, exception.Message);
            return false;
        }

        if (string.IsNullOrEmpty(credentials.AccessToken))
        {
            rejection = new NetworkJoinRejection(NetworkDisconnectReason.AuthenticationFailed, "An access token is required.");
            return false;
        }

        if (!_tokenHashes.TryGetValue(credentials.PlayerName, out var expected))
        {
            rejection = new NetworkJoinRejection(NetworkDisconnectReason.AuthenticationFailed, "Unknown player.");
            return false;
        }

        var actual = SHA256.HashData(Encoding.UTF8.GetBytes(credentials.AccessToken));
        if (!CryptographicOperations.FixedTimeEquals(expected, actual))
        {
            rejection = new NetworkJoinRejection(NetworkDisconnectReason.AuthenticationFailed, "Invalid access token.");
            return false;
        }

        playerId = _playerIds[credentials.PlayerName];
        return true;
    }
}
