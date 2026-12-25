using Microsoft.Xna.Framework.Graphics;
using System.Globalization;
using System.Text.Json;
using System.Buffers.Binary;

namespace Virgo.Core.Assets;

public enum AssetKind { Texture, Gltf, Glb, Fbx, Obj, Unknown }

public sealed class AssetLoader(GraphicsDevice graphicsDevice)
{
    private readonly int _graphicsThreadId = Environment.CurrentManagedThreadId;

    public static AssetKind Classify(string file) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".png" or ".jpg" or ".jpeg" => AssetKind.Texture,
        ".gltf" => AssetKind.Gltf, ".glb" => AssetKind.Glb, ".fbx" => AssetKind.Fbx, ".obj" => AssetKind.Obj,
        _ => AssetKind.Unknown
    };

    public Texture2D LoadTexture(string file)
    {
        EnsureGraphicsThread();
        if (Classify(file) != AssetKind.Texture) throw new NotSupportedException("Expected PNG or JPEG texture.");
        using var stream = File.OpenRead(file);
        return Texture2D.FromStream(graphicsDevice, stream);
    }

    public Texture2D LoadTextureFromBytes(byte[] data)
    {
        EnsureGraphicsThread();
        ArgumentNullException.ThrowIfNull(data);
        using var stream = new MemoryStream(data, writable: false);
        return Texture2D.FromStream(graphicsDevice, stream);
    }

    public Texture2D LoadTexture(AssetRegistry registry, string assetId)
    {
        ArgumentNullException.ThrowIfNull(registry);
        if (!registry.TryGet(assetId, out var asset)) throw new KeyNotFoundException($"Asset '{assetId}' is not registered.");
        if (asset.Kind != AssetKind.Texture) throw new InvalidDataException($"Asset '{assetId}' is not a texture.");
        return LoadTexture(registry.Resolve(asset));
    }

    public string[] Discover(string root) => Directory.Exists(root)
        ? Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(f => Classify(f) != AssetKind.Unknown).ToArray()
        : [];

    /// <summary>
    /// Imports the first mesh primitive found in an OBJ, glTF, or GLB source. The current glTF reader
    /// returns raw primitive geometry and does not combine scene nodes or apply node transforms.
    /// </summary>
    public ImportedModel ImportModel(string file)
    {
        return Classify(file) switch
        {
            AssetKind.Obj => ImportObj(file),
            AssetKind.Gltf => ImportGltf(file),
            AssetKind.Glb => ImportGlb(file),
            AssetKind.Fbx => throw new NotSupportedException("FBX import requires an installed FBX SDK importer."),
            _ => throw new NotSupportedException("Supported model formats: OBJ, glTF, GLB, FBX.")
        };
    }

    public ImportedModel ImportModel(AssetRegistry registry, string assetId)
    {
        ArgumentNullException.ThrowIfNull(registry);
        if (!registry.TryGet(assetId, out var asset)) throw new KeyNotFoundException($"Asset '{assetId}' is not registered.");
        if (asset.Kind is not (AssetKind.Obj or AssetKind.Gltf or AssetKind.Glb or AssetKind.Fbx))
            throw new InvalidDataException($"Asset '{assetId}' is not a model.");
        return ImportModel(registry.Resolve(asset));
    }

    private void EnsureGraphicsThread()
    {
        if (Environment.CurrentManagedThreadId != _graphicsThreadId)
            throw new InvalidOperationException("Textures must be created on the thread that created the AssetLoader and owns the GraphicsDevice.");
    }

    private static ImportedModel ImportObj(string file)
    {
        var vertices = new List<float>(); var indices = new List<int>();
        var positions = new List<float[]>(); var texcoords = new List<float[]>(); var normals = new List<float[]>();
        foreach (var raw in File.ReadLines(file))
        {
            var parts = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length == 0 || parts[0].StartsWith('#')) continue;
            static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);
            if (parts[0] == "v" && parts.Length >= 4) positions.Add([F(parts[1]), F(parts[2]), F(parts[3])]);
            else if (parts[0] == "vt" && parts.Length >= 3) texcoords.Add([F(parts[1]), F(parts[2])]);
            else if (parts[0] == "vn" && parts.Length >= 4) normals.Add([F(parts[1]), F(parts[2]), F(parts[3])]);
            else if (parts[0] == "f" && parts.Length >= 4)
            {
                var face = new List<int>();
                foreach (var part in parts.Skip(1))
                {
                    var ix = part.Split('/'); var p = Resolve(ix[0], positions.Count); var uv = ix.Length > 1 && ix[1].Length > 0 ? Resolve(ix[1], texcoords.Count) : -1; var n = ix.Length > 2 && ix[2].Length > 0 ? Resolve(ix[2], normals.Count) : -1;
                    var pos = positions[p]; var tex = uv >= 0 ? texcoords[uv] : [0f, 0f]; var norm = n >= 0 ? normals[n] : [0f, 1f, 0f];
                    vertices.Add(pos[0]); vertices.Add(pos[1]); vertices.Add(pos[2]);
                    vertices.Add(norm[0]); vertices.Add(norm[1]); vertices.Add(norm[2]);
                    vertices.Add(tex[0]); vertices.Add(tex[1]);
                    face.Add(vertices.Count / 8 - 1);
                }
                for (var i = 1; i < face.Count - 1; i++)
                {
                    indices.Add(face[0]);
                    indices.Add(face[i]);
                    indices.Add(face[i + 1]);
                }
            }
        }
        if (vertices.Count == 0) throw new InvalidDataException("OBJ contains no faces.");
        return new ImportedModel(vertices.ToArray(), indices.ToArray());
        static int Resolve(string raw, int count) { var n = int.Parse(raw, CultureInfo.InvariantCulture); var i = n > 0 ? n - 1 : count + n; if (i < 0 || i >= count) throw new InvalidDataException("OBJ index out of range."); return i; }
    }

    private static ImportedModel ImportGltf(string file)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        var root = Path.GetDirectoryName(Path.GetFullPath(file))!;
        var buffers = ReadBuffers(doc.RootElement, root, null);
        return DecodePrimitive(doc.RootElement, buffers);
    }

    private static ImportedModel ImportGlb(string file)
    {
        using var stream = File.OpenRead(file); using var reader = new BinaryReader(stream);
        if (reader.ReadUInt32() != 0x46546C67 || reader.ReadUInt32() != 2) throw new InvalidDataException("Invalid GLB header.");
        var length = reader.ReadUInt32(); if (length != stream.Length) throw new InvalidDataException("Invalid GLB length.");
        var chunkLength = reader.ReadUInt32(); var chunkType = reader.ReadUInt32();
        if (chunkType != 0x4E4F534A || chunkLength > stream.Length - stream.Position) throw new InvalidDataException("GLB has no valid JSON chunk.");
        using var json = JsonDocument.Parse(reader.ReadBytes((int)chunkLength));
        byte[]? binary = null;
        if (stream.Position + 8 <= stream.Length)
        {
            var binLength = reader.ReadUInt32(); var binType = reader.ReadUInt32();
            if (binType == 0x004E4942 && binLength <= stream.Length - stream.Position) binary = reader.ReadBytes((int)binLength);
        }
        var root = Path.GetDirectoryName(Path.GetFullPath(file))!;
        return DecodePrimitive(json.RootElement, ReadBuffers(json.RootElement, root, binary));
    }

    private static byte[][] ReadBuffers(JsonElement doc, string root, byte[]? glbBin)
    {
        var result = new List<byte[]>();
        if (!doc.TryGetProperty("buffers", out var buffers)) return [];
        foreach (var buffer in buffers.EnumerateArray())
        {
            byte[] data;
            if (!buffer.TryGetProperty("uri", out var uriElement)) data = glbBin ?? throw new InvalidDataException("GLB buffer has no BIN chunk.");
            else
            {
                var uri = uriElement.GetString() ?? throw new InvalidDataException("Buffer URI is invalid.");
                if (uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                {
                    var comma = uri.IndexOf(','); if (comma < 0 || !uri[..comma].Contains(";base64", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Only base64 data URIs are supported.");
                    data = Convert.FromBase64String(uri[(comma + 1)..]);
                }
                else
                {
                    var full = Path.GetFullPath(Path.Combine(root, Uri.UnescapeDataString(uri)));
                    if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("glTF buffer escapes the asset directory.");
                    data = File.ReadAllBytes(full);
                }
            }
            if (buffer.TryGetProperty("byteLength", out var n) && data.Length < n.GetInt32()) throw new InvalidDataException("Buffer is shorter than byteLength.");
            result.Add(data);
        }
        return result.ToArray();
    }

    private static ImportedModel DecodePrimitive(JsonElement doc, byte[][] buffers)
    {
        var meshes = doc.GetProperty("meshes");
        foreach (var mesh in meshes.EnumerateArray())
        foreach (var primitive in mesh.GetProperty("primitives").EnumerateArray())
        {
            if (primitive.TryGetProperty("extensions", out _)) throw new NotSupportedException("Compressed glTF primitives are not supported.");
            var attributes = primitive.GetProperty("attributes");
            var positions = ReadFloatAccessor(doc, buffers, attributes.GetProperty("POSITION").GetInt32(), 3);
            var count = positions.Length / 3;
            var normals = attributes.TryGetProperty("NORMAL", out var normal) ? ReadFloatAccessor(doc, buffers, normal.GetInt32(), 3) : new float[count * 3];
            var uvs = attributes.TryGetProperty("TEXCOORD_0", out var uv) ? ReadFloatAccessor(doc, buffers, uv.GetInt32(), 2) : new float[count * 2];
            if (normals.Length / 3 != count || uvs.Length / 2 != count) throw new InvalidDataException("glTF attribute counts do not match.");
            var vertices = new float[count * 8];
            for (var i = 0; i < count; i++) { Array.Copy(positions, i * 3, vertices, i * 8, 3); Array.Copy(normals, i * 3, vertices, i * 8 + 3, 3); Array.Copy(uvs, i * 2, vertices, i * 8 + 6, 2); }
            var indices = primitive.TryGetProperty("indices", out var index) ? ReadIndices(doc, buffers, index.GetInt32()) : Enumerable.Range(0, count).ToArray();
            if (indices.Any(i => i < 0 || i >= count)) throw new InvalidDataException("glTF index is out of bounds.");
            return new ImportedModel(vertices, indices);
        }
        throw new InvalidDataException("glTF contains no mesh primitive.");
    }

    private static float[] ReadFloatAccessor(JsonElement doc, byte[][] buffers, int accessorIndex, int expectedComponents)
    {
        var accessor = doc.GetProperty("accessors")[accessorIndex];
        if (accessor.GetProperty("componentType").GetInt32() != 5126 || accessor.GetProperty("type").GetString() != (expectedComponents == 3 ? "VEC3" : "VEC2")) throw new NotSupportedException("Only float VEC2/VEC3 attributes are supported.");
        var count = accessor.GetProperty("count").GetInt32();
        if (count < 0) throw new InvalidDataException("glTF accessor count cannot be negative.");
        if (count == 0) return [];
        var view = doc.GetProperty("bufferViews")[accessor.GetProperty("bufferView").GetInt32()];
        var data = buffers[view.GetProperty("buffer").GetInt32()]; var offset = view.TryGetProperty("byteOffset", out var vo) ? vo.GetInt32() : 0; offset += accessor.TryGetProperty("byteOffset", out var ao) ? ao.GetInt32() : 0;
        var packed = expectedComponents * 4; var stride = view.TryGetProperty("byteStride", out var s) ? s.GetInt32() : packed;
        if (stride < packed || (long)offset + (long)(count - 1) * stride + packed > data.Length) throw new InvalidDataException("glTF accessor exceeds buffer bounds.");
        var result = new float[count * expectedComponents];
        for (var i = 0; i < count; i++) for (var c = 0; c < expectedComponents; c++) result[i * expectedComponents + c] = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset + i * stride + c * 4, 4)));
        return result;
    }

    private static int[] ReadIndices(JsonElement doc, byte[][] buffers, int accessorIndex)
    {
        var accessor = doc.GetProperty("accessors")[accessorIndex]; if (accessor.GetProperty("type").GetString() != "SCALAR") throw new InvalidDataException("Index accessor must be SCALAR.");
        var component = accessor.GetProperty("componentType").GetInt32(); var size = component switch { 5121 => 1, 5123 => 2, 5125 => 4, _ => throw new NotSupportedException("Unsupported glTF index component type.") };
        var count = accessor.GetProperty("count").GetInt32(); var view = doc.GetProperty("bufferViews")[accessor.GetProperty("bufferView").GetInt32()]; var data = buffers[view.GetProperty("buffer").GetInt32()];
        var offset = (view.TryGetProperty("byteOffset", out var vo) ? vo.GetInt32() : 0) + (accessor.TryGetProperty("byteOffset", out var ao) ? ao.GetInt32() : 0);
        if ((long)offset + (long)count * size > data.Length) throw new InvalidDataException("glTF index accessor exceeds buffer bounds.");
        var result = new int[count]; for (var i = 0; i < count; i++) result[i] = size switch { 1 => data[offset + i], 2 => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset + i * 2, 2)), _ => checked((int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset + i * 4, 4))) };
        return result;
    }
}

public sealed record ImportedModel
{
    public float[] VertexData { get; }
    public int[] Indices { get; }
    public Microsoft.Xna.Framework.Vector3 BoundsMin { get; }
    public Microsoft.Xna.Framework.Vector3 BoundsMax { get; }

    public ImportedModel(float[] vertexData, int[] indices)
    {
        ArgumentNullException.ThrowIfNull(vertexData);
        ArgumentNullException.ThrowIfNull(indices);
        if (vertexData.Length == 0 || vertexData.Length % 8 != 0)
            throw new InvalidDataException("Mesh vertices must contain position, normal and UV values.");
        if (indices.Length == 0 || indices.Length % 3 != 0)
            throw new InvalidDataException("Mesh indices must contain complete triangles.");

        var minimum = new Microsoft.Xna.Framework.Vector3(float.PositiveInfinity);
        var maximum = new Microsoft.Xna.Framework.Vector3(float.NegativeInfinity);
        var vertexCount = vertexData.Length / 8;
        for (var vertex = 0; vertex < vertexCount; vertex++)
        {
            var offset = vertex * 8;
            var position = new Microsoft.Xna.Framework.Vector3(vertexData[offset], vertexData[offset + 1], vertexData[offset + 2]);
            var normal = new Microsoft.Xna.Framework.Vector3(vertexData[offset + 3], vertexData[offset + 4], vertexData[offset + 5]);
            if (!IsFinite(position) || !IsFinite(normal) || !float.IsFinite(vertexData[offset + 6]) || !float.IsFinite(vertexData[offset + 7]))
                throw new InvalidDataException("Mesh vertex data must contain only finite values.");
            minimum = Microsoft.Xna.Framework.Vector3.Min(minimum, position);
            maximum = Microsoft.Xna.Framework.Vector3.Max(maximum, position);
        }
        if (indices.Any(index => index < 0 || index >= vertexCount))
            throw new InvalidDataException("Mesh index is outside the vertex array.");

        VertexData = vertexData;
        Indices = indices;
        BoundsMin = minimum;
        BoundsMax = maximum;
    }

    private static bool IsFinite(Microsoft.Xna.Framework.Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
}
