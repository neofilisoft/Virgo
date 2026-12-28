using System.Net;
using Microsoft.Xna.Framework;
using Virgo.Core.ECS;
using Virgo.Core.Network;

int failures = 0;

void Check(bool condition, string description)
{
    if (condition)
    {
        Console.WriteLine($"PASS {description}");
        return;
    }

    Console.WriteLine($"FAIL {description}");
    failures++;
}

using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

// ---------- 1. Snapshot serialization round trip ----------
var sample = new NetworkSnapshot(42, [
    new NetworkSnapshotEntity(7, new Vector3(1.5f, -2f, 3.25f), new Vector3(0.1f, 0f, -0.1f)),
    new NetworkSnapshotEntity(9, new Vector3(-4f, 0f, 8f), Vector3.Zero)
]);
var restored = NetworkSnapshot.FromPayload(sample.ToPayload());
Check(restored.Tick == 42, "snapshot tick survives serialization");
Check(restored.Entities.Count == 2, "snapshot entity count survives serialization");
Check(restored.Entities[0].Position == new Vector3(1.5f, -2f, 3.25f), "snapshot position survives serialization");
Check(restored.Entities[1].Velocity == Vector3.Zero, "snapshot velocity survives serialization");

// ---------- 2. Checksum rejects tampering ----------
var tampered = sample.ToPayload();
tampered[9] ^= 0xFF;
bool tamperDetected = false;
try { NetworkSnapshot.FromPayload(tampered); }
catch (NetworkProtocolException) { tamperDetected = true; }
Check(tamperDetected, "corrupted snapshot payload is rejected");

// ---------- 3. Join handshake over loopback ----------
await using var server = new NetworkServer(new NetworkServerOptions(ServerName: "Loopback", TickRate: 30));
var joinedSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
server.PeerJoined += (_, _) => joinedSignal.TrySetResult(true);

await server.StartAsync(port: 0, bindAddress: IPAddress.Loopback);
int port = ((IPEndPoint)server.LocalEndPoint!).Port;
Check(port > 0, "server binds an ephemeral loopback port");

await using var client = new NetworkClient();
var join = await client.ConnectAsync("127.0.0.1", port, new NetworkCredentials("alice"), timeout.Token);
Check(join is not null, "client joins the server");
Check(join?.PlayerId == 1, "server assigns player id 1");
Check(join?.TickRate == 30, "server reports its tick rate");
Check(join?.ServerName == "Loopback", "server reports its name");
Check(client.State == NetworkClientState.Joined, "client state is Joined");
Check(await joinedSignal.Task.WaitAsync(TimeSpan.FromSeconds(5)), "server raised PeerJoined");
Check(server.PlayerCount == 1, "server counts one player");

// ---------- 4. Input command reaches the server ----------
var commandSignal = new TaskCompletionSource<NetworkCommandEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
server.CommandReceived += (_, args) => commandSignal.TrySetResult(args);

int? sequence = await client.SendCommandAsync(new byte[] { 1, 2, 3, 4 }, timeout.Token);
Check(sequence == 1, "client stamps the first command with sequence 1");
var command = await commandSignal.Task.WaitAsync(TimeSpan.FromSeconds(5));
Check(command.Sequence == 1, "server receives the sequence number");
Check(command.Payload.AsSpan().SequenceEqual(new byte[] { 1, 2, 3, 4 }), "server receives the exact command payload");

// ---------- 5. Snapshot replication into the ECS ----------
server.SnapshotProvider = tick => new NetworkSnapshot(tick, [
    new NetworkSnapshotEntity(11, new Vector3(5f, 0f, 6f), new Vector3(1f, 0f, 0f)),
    new NetworkSnapshotEntity(12, new Vector3(-5f, 0f, -6f), Vector3.Zero)
]);

var snapshotSignal = new TaskCompletionSource<NetworkSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
client.SnapshotReceived += (_, args) => snapshotSignal.TrySetResult(args.Snapshot);

var sent = await server.BroadcastSnapshotAsync(timeout.Token);
Check(sent is not null && sent.Entities.Count == 2, "server broadcasts a two entity snapshot");

var received = await snapshotSignal.Task.WaitAsync(TimeSpan.FromSeconds(5));
Check(received.Tick == 0, "client receives tick 0 first");
Check(received.Entities.Count == 2, "client receives both entities");

var world = new World();
var bridge = new NetworkWorldBridge(world);
bridge.Apply(received);
Check(bridge.TrackedCount == 2, "bridge tracks two entities");
Check(world.EntityCount == 2, "bridge instantiated two entities in the world");

Entity first = bridge.Resolve(11);
Check(!first.IsNone, "bridge resolves net id 11");
Check(world.TryGet<Transform3D>(first, out var spawnTransform) && spawnTransform.Position == new Vector3(5f, 0f, 6f),
    "bridged entity has the authoritative position");

var moved = new NetworkSnapshot(1, [new NetworkSnapshotEntity(11, new Vector3(9f, 1f, 9f), Vector3.Zero)]);
bridge.Apply(moved);
Check(world.TryGet<Transform3D>(bridge.Resolve(11), out var movedTransform) && movedTransform.Position == new Vector3(9f, 1f, 9f),
    "second snapshot updates the existing entity in place");
Check(bridge.Resolve(12).IsNone, "entity missing from the snapshot is dropped");
Check(bridge.BuildSnapshot(2).Entities.Count == 1, "bridge builds a snapshot from live entities");

// ---------- 6. Wrong token is rejected ----------
await using var secureServer = new NetworkServer(
    new NetworkServerOptions(ServerName: "Secure"),
    authenticator: CreateAuthenticator());
await secureServer.StartAsync(port: 0, bindAddress: IPAddress.Loopback);
int securePort = ((IPEndPoint)secureServer.LocalEndPoint!).Port;

await using var badClient = new NetworkClient();
var badJoin = await badClient.ConnectAsync("127.0.0.1", securePort, new NetworkCredentials("bob", "wrong-token"), timeout.Token);
Check(badJoin is null, "client with a wrong token is refused");
Check(badClient.Rejection?.Reason == NetworkDisconnectReason.AuthenticationFailed, "rejection reason is AuthenticationFailed");

await using var goodClient = new NetworkClient();
var goodJoin = await goodClient.ConnectAsync("127.0.0.1", securePort, new NetworkCredentials("bob", "right-token"), timeout.Token);
Check(goodJoin is not null, "client with the right token joins");

// ---------- 7. Disconnect is observed ----------
var disconnected = new TaskCompletionSource<NetworkDisconnectReason>(TaskCreationOptions.RunContinuationsAsynchronously);
client.Disconnected += (_, args) => disconnected.TrySetResult(args.Reason);
await client.DisconnectAsync();
Check(await disconnected.Task.WaitAsync(TimeSpan.FromSeconds(5)) == NetworkDisconnectReason.ClientRequested,
    "client observes its own disconnect");

await Task.Delay(250);
Check(server.PlayerCount == 0, "server drops the disconnected player");

Console.WriteLine(failures == 0 ? "NETWORK LOOPBACK OK" : $"NETWORK LOOPBACK FAILURES {failures}");
return failures == 0 ? 0 : 1;

static INetworkAuthenticator CreateAuthenticator()
{
    var authenticator = new TokenNetworkAuthenticator();
    authenticator.RegisterPlayer("bob", "right-token");
    return authenticator;
}
