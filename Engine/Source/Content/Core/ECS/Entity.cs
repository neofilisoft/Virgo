namespace Virgo.Core.ECS;

public readonly struct Entity : IEquatable<Entity>
{
    private readonly int _encodedId;

    public int Id => _encodedId - 1;
    public int Generation { get; }
    public bool IsNone => _encodedId <= 0;

    public static readonly Entity None = default;

    public Entity(int id, int generation)
    {
        _encodedId = id < 0 ? 0 : id + 1;
        Generation = id < 0 ? 0 : generation;
    }

    public bool Equals(Entity other) => _encodedId == other._encodedId && Generation == other.Generation;
    public override bool Equals(object? obj) => obj is Entity other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(_encodedId, Generation);
    public override string ToString() => IsNone ? "Entity(None)" : $"Entity({Id}, gen:{Generation})";
    public static bool operator ==(Entity left, Entity right) => left.Equals(right);
    public static bool operator !=(Entity left, Entity right) => !left.Equals(right);
}
