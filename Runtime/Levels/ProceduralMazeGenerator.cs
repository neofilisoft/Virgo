using Microsoft.Xna.Framework;

namespace Virgo.Runtime.Levels;

public sealed record MazeOptions
{
    public string Name { get; init; } = "Maze";
    public int Width { get; init; } = 31;
    public int Depth { get; init; } = 31;
    public int Seed { get; init; }
    public float CellSize { get; init; } = 4f;
    public float WallHeight { get; init; } = 4f;
    public float FloorThickness { get; init; } = 0.1f;
    public int ExtraPassages { get; init; } = 20;
    public int Rooms { get; init; } = 2;
    public Vector3 Origin { get; init; }
    public int? WallMeshId { get; init; } = 0;
    public int? FloorMeshId { get; init; } = 0;
    public string WallTint { get; init; } = "#FFFFFF";
    public string FloorTint { get; init; } = "#FFFFFF";
}

public readonly record struct MazeCell(int X, int Z);

public sealed record GeneratedMaze(GridLevelDefinition Level, MazeCell Start, MazeCell Farthest);

/// <summary>Generates a connected, bounded grid using a private seeded random sequence.</summary>
public static class ProceduralMazeGenerator
{
    private static readonly (int X, int Z)[] Directions = [(0, -1), (1, 0), (0, 1), (-1, 0)];

    public static GeneratedMaze Generate(MazeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.Name) || options.Width is < 7 or > 257 || options.Depth is < 7 or > 257 ||
            options.ExtraPassages < 0 || options.Rooms is < 0 or > 256 ||
            !Positive(options.CellSize) || !Positive(options.WallHeight) || !Positive(options.FloorThickness) ||
            !float.IsFinite(options.Origin.X) || !float.IsFinite(options.Origin.Y) || !float.IsFinite(options.Origin.Z))
            throw new ArgumentOutOfRangeException(nameof(options), "Maze dimensions and measurements must be valid.");

        var width = options.Width | 1;
        var depth = options.Depth | 1;
        var open = new bool[depth, width];
        var random = new MazeRandom(options.Seed);
        var start = new MazeCell(1, 1);
        var stack = new Stack<MazeCell>();
        open[1, 1] = true;
        stack.Push(start);
        var candidates = new int[4];
        while (stack.TryPeek(out var current))
        {
            var count = 0;
            for (var i = 0; i < Directions.Length; i++)
            {
                var (dx, dz) = Directions[i];
                var x = current.X + dx * 2;
                var z = current.Z + dz * 2;
                if (x > 0 && x < width - 1 && z > 0 && z < depth - 1 && !open[z, x]) candidates[count++] = i;
            }
            if (count == 0) { stack.Pop(); continue; }
            var (stepX, stepZ) = Directions[candidates[random.Next(count)]];
            var next = new MazeCell(current.X + stepX * 2, current.Z + stepZ * 2);
            open[current.Z + stepZ, current.X + stepX] = true;
            open[next.Z, next.X] = true;
            stack.Push(next);
        }

        for (var room = 0; room < options.Rooms; room++)
        {
            var roomWidth = 3 + random.Next(Math.Min(5, width - 2) - 2);
            var roomDepth = 3 + random.Next(Math.Min(5, depth - 2) - 2);
            var x0 = 1 + random.Next(width - roomWidth - 1);
            var z0 = 1 + random.Next(depth - roomDepth - 1);
            for (var z = z0; z < z0 + roomDepth; z++)
                for (var x = x0; x < x0 + roomWidth; x++) open[z, x] = true;
        }

        var passages = new List<MazeCell>();
        for (var z = 1; z < depth - 1; z++)
            for (var x = 1; x < width - 1; x++)
                if (!open[z, x] && ((open[z, x - 1] && open[z, x + 1]) || (open[z - 1, x] && open[z + 1, x])))
                    passages.Add(new MazeCell(x, z));
        for (var i = 0; i < Math.Min(options.ExtraPassages, passages.Count); i++)
        {
            var j = i + random.Next(passages.Count - i);
            (passages[i], passages[j]) = (passages[j], passages[i]);
            var cell = passages[i];
            open[cell.Z, cell.X] = true;
        }

        var rows = new string[depth];
        var row = new char[width];
        for (var z = 0; z < depth; z++)
        {
            for (var x = 0; x < width; x++) row[x] = open[z, x] ? '.' : '#';
            rows[z] = new string(row);
        }
        var level = new GridLevelDefinition
        {
            Name = options.Name, CellSize = options.CellSize, Origin = options.Origin, Rows = rows,
            Tiles = new Dictionary<string, GridTileDefinition>
            {
                ["#"] = new() { MeshId = options.WallMeshId, Height = options.WallHeight, Elevation = 0, TintHex = options.WallTint },
                ["."] = new() { MeshId = options.FloorMeshId, Height = options.FloorThickness, Elevation = -options.FloorThickness, TintHex = options.FloorTint }
            }
        };
        GridLevelLoader.Validate(level);
        return new GeneratedMaze(level, start, FindFarthest(open, width, depth, start));
    }

    private static MazeCell FindFarthest(bool[,] open, int width, int depth, MazeCell start)
    {
        var seen = new bool[depth, width];
        var queue = new Queue<MazeCell>();
        queue.Enqueue(start);
        seen[start.Z, start.X] = true;
        var farthest = start;
        while (queue.TryDequeue(out var cell))
        {
            farthest = cell;
            foreach (var (dx, dz) in Directions)
            {
                var x = cell.X + dx;
                var z = cell.Z + dz;
                if (x < 0 || x >= width || z < 0 || z >= depth || !open[z, x] || seen[z, x]) continue;
                seen[z, x] = true;
                queue.Enqueue(new MazeCell(x, z));
            }
        }
        return farthest;
    }

    private static bool Positive(float value) => float.IsFinite(value) && value > 0;

    private sealed class MazeRandom(int seed)
    {
        private uint _state = SeedState(seed);

        private static uint SeedState(int value)
        {
            var state = unchecked((uint)value + 0x9E3779B9u);
            return state == 0 ? 0x6D2B79F5u : state;
        }

        public int Next(int exclusiveMaximum)
        {
            if (exclusiveMaximum <= 0) throw new ArgumentOutOfRangeException(nameof(exclusiveMaximum));
            var bound = (uint)exclusiveMaximum;
            var threshold = unchecked(0u - bound) % bound;
            uint value;
            do
            {
                value = _state;
                value ^= value << 13;
                value ^= value >> 17;
                value ^= value << 5;
                _state = value;
            } while (value < threshold);
            return (int)(value % bound);
        }
    }
}
