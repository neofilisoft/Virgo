using System.Buffers.Binary;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Virgo.Core.Animation;

namespace Virgo.Core.Assets;

public sealed record VrmMaterial(string Name, Vector4 BaseColor, float Metallic, float Roughness,
    int? BaseColorTexture, string AlphaMode, bool DoubleSided, Vector3 MToonShadeColor,
    float MToonShadingShift, float MToonShadingToony);

public sealed record VrmPrimitive(ImportedModel Geometry, int MaterialIndex, int[] Joints0, Vector4[] Weights0, int NodeIndex, int SkinIndex);

public sealed class VrmModel
{
    public required Skeleton Skeleton { get; init; }
    public required IReadOnlyList<VrmPrimitive> Primitives { get; init; }
    public required IReadOnlyList<VrmMaterial> Materials { get; init; }
    public required IReadOnlyList<AnimationClip3D> Animations { get; init; }
    public required IReadOnlyDictionary<string, int> HumanoidBones { get; init; }
}

/// <summary>Reads VRM 1.0 GLB skeleton, skinning, mesh, material and linear animation data.</summary>
public static class VrmModelImporter
{
    private sealed record Glb(JsonDocument Json, byte[] Binary);

    public static VrmModel Import(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var glb = ReadGlb(path);
        using var json = glb.Json;
        var root = json.RootElement;
        if (!root.TryGetProperty("extensions", out var extensions) || !extensions.TryGetProperty("VRMC_vrm", out var vrm))
            throw new InvalidDataException("The GLB does not contain the VRM 1.0 extension.");

        var nodes = root.GetProperty("nodes").EnumerateArray().ToArray();
        var parentByNode = BuildParents(nodes);
        if (!vrm.TryGetProperty("humanoid", out var humanoid) || !humanoid.TryGetProperty("humanBones", out var humanBones))
            throw new InvalidDataException("VRM humanoid bone mapping is missing.");
        var humanoidMap = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var bone in humanBones.EnumerateObject())
            if (bone.Value.TryGetProperty("node", out var node)) humanoidMap.Add(bone.Name, node.GetInt32());

        var skins = root.GetProperty("skins").EnumerateArray().ToArray();
        if (skins.Length == 0) throw new InvalidDataException("VRM contains no skin.");
        var skin = skins[0];
        if (skins.Length != 1) throw new NotSupportedException("Only a single VRM skin is supported.");
        var jointOrder = skin.GetProperty("joints").EnumerateArray().Select(x => x.GetInt32()).ToArray();
        var jointNodes = jointOrder.ToHashSet();
        if (jointNodes.Count != jointOrder.Length) throw new InvalidDataException("VRM skin contains duplicate joints.");
        var orderedNodes = TopologicalJointOrder(jointNodes, parentByNode);
        var boneIndex = orderedNodes.Select((node, index) => (node, index)).ToDictionary(pair => pair.node, pair => pair.index);
        var jointRemap = jointOrder.Select(node => boneIndex[node]).ToArray();
        var bindIndexByNode = jointOrder.Select((node, index) => (node, index)).ToDictionary(pair => pair.node, pair => pair.index);
        var ibmAccessor = skin.TryGetProperty("inverseBindMatrices", out var ibm) ? ibm.GetInt32() : -1;
        var inverseBinds = ibmAccessor >= 0 ? ReadMatrices(root, glb.Binary, ibmAccessor) : Enumerable.Repeat(Matrix.Identity, orderedNodes.Length).ToArray();
        if (inverseBinds.Length != orderedNodes.Length) throw new InvalidDataException("Inverse bind matrix count does not match the skin joints.");
        var bones = new Bone[orderedNodes.Length];
        for (var i = 0; i < orderedNodes.Length; i++)
        {
            var nodeIndex = orderedNodes[i];
            var parent = parentByNode[nodeIndex];
            while (parent >= 0 && !boneIndex.ContainsKey(parent)) parent = parentByNode[parent];
            var name = nodes[nodeIndex].TryGetProperty("name", out var nameElement) ? nameElement.GetString() ?? $"Bone_{nodeIndex}" : $"Bone_{nodeIndex}";
            bones[i] = new Bone(name, parent < 0 ? -1 : boneIndex[parent], inverseBinds[bindIndexByNode[nodeIndex]]);
        }
        var skeleton = new Skeleton(bones);
        var materials = ReadMaterials(root);
        var primitives = ReadPrimitives(root, glb.Binary, jointRemap);
        var animations = ReadAnimations(root, glb.Binary, nodes, boneIndex, skeleton);
        return new VrmModel { Skeleton = skeleton, Primitives = primitives, Materials = materials, Animations = animations, HumanoidBones = humanoidMap };
    }

    private static Glb ReadGlb(string path)
    {
        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream);
        if (stream.Length < 20 || reader.ReadUInt32() != 0x46546C67 || reader.ReadUInt32() != 2) throw new InvalidDataException("Invalid GLB header.");
        var length = reader.ReadUInt32();
        if (length != stream.Length) throw new InvalidDataException("GLB file length does not match its header.");
        JsonDocument? json = null;
        byte[]? binary = null;
        while (stream.Position + 8 <= stream.Length)
        {
            var chunkLength = reader.ReadUInt32(); var type = reader.ReadUInt32();
            if (chunkLength > stream.Length - stream.Position) throw new InvalidDataException("GLB chunk exceeds file bounds.");
            var bytes = reader.ReadBytes(checked((int)chunkLength));
            if (type == 0x4E4F534A) json = JsonDocument.Parse(bytes);
            else if (type == 0x004E4942) binary = bytes;
        }
        if (json is null || binary is null) { json?.Dispose(); throw new InvalidDataException("VRM GLB requires JSON and binary chunks."); }
        return new Glb(json, binary);
    }

    private static int[] BuildParents(JsonElement[] nodes)
    {
        var parents = Enumerable.Repeat(-1, nodes.Length).ToArray();
        for (var i = 0; i < nodes.Length; i++)
            if (nodes[i].TryGetProperty("children", out var children))
                foreach (var child in children.EnumerateArray())
                {
                    var childIndex = child.GetInt32();
                    if (childIndex < 0 || childIndex >= nodes.Length || parents[childIndex] >= 0) throw new InvalidDataException("Invalid glTF node hierarchy.");
                    parents[childIndex] = i;
                }
        return parents;
    }

    private static int[] TopologicalJointOrder(HashSet<int> joints, int[] parents)
    {
        var result = new List<int>(joints.Count);
        var visiting = new HashSet<int>(); var visited = new HashSet<int>();
        void Visit(int node)
        {
            if (visited.Contains(node)) return;
            if (!visiting.Add(node)) throw new InvalidDataException("glTF node hierarchy has a cycle.");
            var parent = parents[node];
            while (parent >= 0 && !joints.Contains(parent)) parent = parents[parent];
            if (parent >= 0) Visit(parent);
            visiting.Remove(node); visited.Add(node); result.Add(node);
        }
        foreach (var node in joints) Visit(node);
        return result.ToArray();
    }

    private static IReadOnlyList<VrmMaterial> ReadMaterials(JsonElement root)
    {
        if (!root.TryGetProperty("materials", out var source)) return [];
        return source.EnumerateArray().Select((material, index) =>
        {
            var pbr = material.TryGetProperty("pbrMetallicRoughness", out var value) ? value : default;
            var color = pbr.ValueKind != JsonValueKind.Undefined && pbr.TryGetProperty("baseColorFactor", out var factor) ? ReadVector4(factor) : Vector4.One;
            var metallic = pbr.ValueKind != JsonValueKind.Undefined && pbr.TryGetProperty("metallicFactor", out var metal) ? metal.GetSingle() : 1f;
            var roughness = pbr.ValueKind != JsonValueKind.Undefined && pbr.TryGetProperty("roughnessFactor", out var rough) ? rough.GetSingle() : 1f;
            int? texture = pbr.ValueKind != JsonValueKind.Undefined && pbr.TryGetProperty("baseColorTexture", out var tex) ? tex.GetProperty("index").GetInt32() : null;
            var mtoon = material.TryGetProperty("extensions", out var materialExtensions) && materialExtensions.TryGetProperty("VRMC_materials_mtoon", out var extension) ? extension : default;
            var shade = mtoon.ValueKind != JsonValueKind.Undefined && mtoon.TryGetProperty("shadeColorFactor", out var shadeColor) ? ReadVector3(shadeColor) : Vector3.One;
            var shift = mtoon.ValueKind != JsonValueKind.Undefined && mtoon.TryGetProperty("shadingShiftFactor", out var shiftValue) ? shiftValue.GetSingle() : 0f;
            var toony = mtoon.ValueKind != JsonValueKind.Undefined && mtoon.TryGetProperty("shadingToonyFactor", out var toonyValue) ? toonyValue.GetSingle() : 0.9f;
            var name = material.TryGetProperty("name", out var label) ? label.GetString() ?? $"Material_{index}" : $"Material_{index}";
            var alpha = material.TryGetProperty("alphaMode", out var alphaValue) ? alphaValue.GetString() ?? "OPAQUE" : "OPAQUE";
            var doubleSided = material.TryGetProperty("doubleSided", out var ds) && ds.GetBoolean();
            return new VrmMaterial(name, color, metallic, roughness, texture, alpha, doubleSided, shade, shift, toony);
        }).ToArray();
    }

    private static IReadOnlyList<VrmPrimitive> ReadPrimitives(JsonElement root, byte[] binary, int[] jointRemap)
    {
        var result = new List<VrmPrimitive>();
        var meshes = root.GetProperty("meshes").EnumerateArray().ToArray();
        var nodes = root.GetProperty("nodes").EnumerateArray().ToArray();
        for (var nodeIndex = 0; nodeIndex < nodes.Length; nodeIndex++)
        {
            if (!nodes[nodeIndex].TryGetProperty("mesh", out var meshId)) continue;
            var skinIndex = nodes[nodeIndex].TryGetProperty("skin", out var skin) ? skin.GetInt32() : -1;
            if (skinIndex > 0) throw new NotSupportedException("Only a single VRM skin is supported.");
            foreach (var primitive in meshes[meshId.GetInt32()].GetProperty("primitives").EnumerateArray())
            {
                var attributes = primitive.GetProperty("attributes");
                var positions = ReadFloatAccessor(root, binary, attributes.GetProperty("POSITION").GetInt32(), 3);
                var count = positions.Length / 3;
                var normals = attributes.TryGetProperty("NORMAL", out var normal) ? ReadFloatAccessor(root, binary, normal.GetInt32(), 3) : new float[count * 3];
                var uvs = attributes.TryGetProperty("TEXCOORD_0", out var uv) ? ReadFloatAccessor(root, binary, uv.GetInt32(), 2) : new float[count * 2];
                var joints = attributes.TryGetProperty("JOINTS_0", out var jointAccessor) ? ReadIntegerVector4(root, binary, jointAccessor.GetInt32()) : new int[count * 4];
                var weights = attributes.TryGetProperty("WEIGHTS_0", out var weightAccessor) ? ReadWeightVector4(root, binary, weightAccessor.GetInt32()) : Enumerable.Repeat(new Vector4(1, 0, 0, 0), count).ToArray();
                if (normals.Length != count * 3 || uvs.Length != count * 2 || joints.Length != count * 4 || weights.Length != count) throw new InvalidDataException("VRM primitive vertex attributes have inconsistent counts.");
                if (skinIndex == 0)
                    for (var i = 0; i < joints.Length; i++)
                    {
                        if (joints[i] < 0 || joints[i] >= jointRemap.Length) throw new InvalidDataException("VRM joint index exceeds the skin joints.");
                        joints[i] = jointRemap[joints[i]];
                    }
                var vertices = new float[count * 8];
                for (var i = 0; i < count; i++) { Array.Copy(positions, i * 3, vertices, i * 8, 3); Array.Copy(normals, i * 3, vertices, i * 8 + 3, 3); Array.Copy(uvs, i * 2, vertices, i * 8 + 6, 2); }
                var indices = primitive.TryGetProperty("indices", out var indexAccessor) ? ReadIndices(root, binary, indexAccessor.GetInt32()) : Enumerable.Range(0, count).ToArray();
                var materialIndex = primitive.TryGetProperty("material", out var material) ? material.GetInt32() : -1;
                result.Add(new VrmPrimitive(new ImportedModel(vertices, indices), materialIndex, joints, weights, nodeIndex, skinIndex));
            }
        }
        return result;
    }

    private static IReadOnlyList<AnimationClip3D> ReadAnimations(JsonElement root, byte[] binary, JsonElement[] nodes, IReadOnlyDictionary<int, int> boneIndices, Skeleton skeleton)
    {
        if (!root.TryGetProperty("animations", out var animations)) return [];
        var result = new List<AnimationClip3D>();
        foreach (var animation in animations.EnumerateArray())
        {
            var samplers = animation.GetProperty("samplers").EnumerateArray().ToArray();
            var channels = animation.GetProperty("channels").EnumerateArray();
            var channelData = new Dictionary<(int Bone, string Path), (float[] Times, float[] Values)>();
            foreach (var channel in channels)
            {
                var target = channel.GetProperty("target");
                if (!boneIndices.TryGetValue(target.GetProperty("node").GetInt32(), out var bone)) continue;
                var path = target.GetProperty("path").GetString()!;
                if (path is not ("translation" or "rotation" or "scale")) continue;
                var sampler = samplers[channel.GetProperty("sampler").GetInt32()];
                if (sampler.TryGetProperty("interpolation", out var interpolation) && interpolation.GetString() != "LINEAR") throw new NotSupportedException("Only linear VRM animation interpolation is supported.");
                var input = ReadFloatAccessor(root, binary, sampler.GetProperty("input").GetInt32(), 1);
                var outputComponents = path == "rotation" ? 4 : 3;
                var output = ReadFloatAccessor(root, binary, sampler.GetProperty("output").GetInt32(), outputComponents);
                channelData[(bone, path)] = (input, output);
            }
            var tracks = new List<BoneTrack>(); float duration = 0;
            foreach (var group in channelData.Keys.GroupBy(key => key.Bone).OrderBy(group => group.Key))
            {
                var keys = new SortedSet<float>(); foreach (var channel in group) foreach (var time in channelData[channel].Times) keys.Add(time);
                duration = MathF.Max(duration, keys.Count == 0 ? 0 : keys.Max);
                var boneNode = boneIndices.First(pair => pair.Value == group.Key).Key;
                var defaultTranslation = ReadNodeVector(nodes[boneNode], "translation", Vector3.Zero);
                var defaultScale = ReadNodeVector(nodes[boneNode], "scale", Vector3.One);
                var defaultRotation = ReadNodeQuaternion(nodes[boneNode]);
                var frames = new List<BoneKeyframe>();
                foreach (var time in keys)
                {
                    var translation = SampleVector(channelData, group.Key, "translation", time, defaultTranslation);
                    var scale = SampleVector(channelData, group.Key, "scale", time, defaultScale);
                    var rotation = SampleQuaternion(channelData, group.Key, time, defaultRotation);
                    frames.Add(new BoneKeyframe(time, translation, rotation, scale));
                }
                tracks.Add(new BoneTrack(group.Key, frames));
            }
            if (duration <= 0) continue;
            var label = animation.TryGetProperty("name", out var name) ? name.GetString() ?? $"Animation_{result.Count}" : $"Animation_{result.Count}";
            var clip = new AnimationClip3D { Name = label, DurationSeconds = duration, Tracks = tracks };
            clip.Validate(skeleton); result.Add(clip);
        }
        return result;
    }

    private static Vector3 SampleVector(Dictionary<(int Bone, string Path), (float[] Times, float[] Values)> channels, int bone, string path, float time, Vector3 fallback)
    {
        if (!channels.TryGetValue((bone, path), out var channel)) return fallback;
        var components = 3; var index = FindKey(channel.Times, time); var next = Math.Min(index + 1, channel.Times.Length - 1);
        var amount = channel.Times[next] <= channel.Times[index] ? 0 : (time - channel.Times[index]) / (channel.Times[next] - channel.Times[index]);
        if (channel.Times.Length > 1) amount = MathHelper.Clamp(amount, 0, 1);
        var offset = index * components; var nextOffset = next * components;
        return Vector3.Lerp(new Vector3(channel.Values[offset], channel.Values[offset + 1], channel.Values[offset + 2]), new Vector3(channel.Values[nextOffset], channel.Values[nextOffset + 1], channel.Values[nextOffset + 2]), amount);
    }

    private static Quaternion SampleQuaternion(Dictionary<(int Bone, string Path), (float[] Times, float[] Values)> channels, int bone, float time, Quaternion fallback)
    {
        if (!channels.TryGetValue((bone, "rotation"), out var channel)) return fallback;
        var index = FindKey(channel.Times, time); var next = Math.Min(index + 1, channel.Times.Length - 1);
        var amount = channel.Times[next] <= channel.Times[index] ? 0 : MathHelper.Clamp((time - channel.Times[index]) / (channel.Times[next] - channel.Times[index]), 0, 1);
        var first = index * 4; var second = next * 4;
        return Quaternion.Slerp(new Quaternion(channel.Values[first], channel.Values[first + 1], channel.Values[first + 2], channel.Values[first + 3]), new Quaternion(channel.Values[second], channel.Values[second + 1], channel.Values[second + 2], channel.Values[second + 3]), amount);
    }

    private static int FindKey(float[] times, float time) { var index = Array.BinarySearch(times, time); return index >= 0 ? index : Math.Clamp(~index - 1, 0, times.Length - 1); }
    private static Vector3 ReadNodeVector(JsonElement node, string field, Vector3 fallback) => node.TryGetProperty(field, out var value) ? ReadVector3(value) : fallback;
    private static Quaternion ReadNodeQuaternion(JsonElement node) => node.TryGetProperty("rotation", out var value) ? new Quaternion(value[0].GetSingle(), value[1].GetSingle(), value[2].GetSingle(), value[3].GetSingle()) : Quaternion.Identity;
    private static Vector3 ReadVector3(JsonElement value) => new(value[0].GetSingle(), value[1].GetSingle(), value[2].GetSingle());
    private static Vector4 ReadVector4(JsonElement value) => new(value[0].GetSingle(), value[1].GetSingle(), value[2].GetSingle(), value[3].GetSingle());

    private static Matrix[] ReadMatrices(JsonElement root, byte[] binary, int accessorIndex)
    {
        var accessor = root.GetProperty("accessors")[accessorIndex];
        if (accessor.GetProperty("type").GetString() != "MAT4" || accessor.GetProperty("componentType").GetInt32() != 5126) throw new NotSupportedException("Inverse bind matrices must be float MAT4 values.");
        var view = root.GetProperty("bufferViews")[accessor.GetProperty("bufferView").GetInt32()];
        var offset = (view.TryGetProperty("byteOffset", out var viewOffset) ? viewOffset.GetInt32() : 0) + (accessor.TryGetProperty("byteOffset", out var accessorOffset) ? accessorOffset.GetInt32() : 0);
        var count = accessor.GetProperty("count").GetInt32();
        if ((long)offset + (long)count * 64 > binary.Length) throw new InvalidDataException("Inverse bind matrix data is truncated.");
        var matrices = new Matrix[count];
        for (var i = 0; i < count; i++)
        {
            var values = new float[16]; for (var j = 0; j < 16; j++) values[j] = ReadFloat(binary, offset + i * 64 + j * 4);
            matrices[i] = Matrix.Transpose(new Matrix(values[0], values[1], values[2], values[3], values[4], values[5], values[6], values[7], values[8], values[9], values[10], values[11], values[12], values[13], values[14], values[15]));
        }
        return matrices;
    }

    private static float[] ReadFloatAccessor(JsonElement root, byte[] binary, int accessorIndex, int components)
    {
        var accessor = root.GetProperty("accessors")[accessorIndex];
        var types = components switch { 1 => "SCALAR", 2 => "VEC2", 3 => "VEC3", 4 => "VEC4", _ => throw new ArgumentOutOfRangeException(nameof(components)) };
        if (accessor.GetProperty("componentType").GetInt32() != 5126 || accessor.GetProperty("type").GetString() != types) throw new NotSupportedException("Only float vector animation/vertex accessors are supported.");
        var count = accessor.GetProperty("count").GetInt32(); var view = root.GetProperty("bufferViews")[accessor.GetProperty("bufferView").GetInt32()];
        var offset = (view.TryGetProperty("byteOffset", out var viewOffset) ? viewOffset.GetInt32() : 0) + (accessor.TryGetProperty("byteOffset", out var accessorOffset) ? accessorOffset.GetInt32() : 0);
        var packed = components * 4; var stride = view.TryGetProperty("byteStride", out var strideValue) ? strideValue.GetInt32() : packed;
        if (count <= 0 || stride < packed || (long)offset + (long)(count - 1) * stride + packed > binary.Length) throw new InvalidDataException("glTF accessor exceeds binary buffer bounds.");
        var output = new float[count * components]; for (var i = 0; i < count; i++) for (var c = 0; c < components; c++) output[i * components + c] = ReadFloat(binary, offset + i * stride + c * 4);
        return output;
    }

    private static int[] ReadIntegerVector4(JsonElement root, byte[] binary, int accessorIndex)
    {
        var accessor = root.GetProperty("accessors")[accessorIndex];
        if (accessor.GetProperty("type").GetString() != "VEC4") throw new InvalidDataException("JOINTS_0 must be VEC4.");
        var component = accessor.GetProperty("componentType").GetInt32(); var componentSize = component switch { 5121 => 1, 5123 => 2, _ => throw new NotSupportedException("JOINTS_0 must use unsigned byte or unsigned short.") };
        var view = root.GetProperty("bufferViews")[accessor.GetProperty("bufferView").GetInt32()]; var count = accessor.GetProperty("count").GetInt32();
        var offset = (view.TryGetProperty("byteOffset", out var vo) ? vo.GetInt32() : 0) + (accessor.TryGetProperty("byteOffset", out var ao) ? ao.GetInt32() : 0); var stride = view.TryGetProperty("byteStride", out var st) ? st.GetInt32() : componentSize * 4;
        if (stride < componentSize * 4 || (long)offset + (long)(count - 1) * stride + componentSize * 4 > binary.Length) throw new InvalidDataException("JOINTS_0 accessor exceeds the binary buffer.");
        var output = new int[count * 4]; for (var i = 0; i < count; i++) for (var c = 0; c < 4; c++) output[i * 4 + c] = componentSize == 1 ? binary[offset + i * stride + c] : BinaryPrimitives.ReadUInt16LittleEndian(binary.AsSpan(offset + i * stride + c * 2, 2));
        return output;
    }

    private static Vector4[] ReadWeightVector4(JsonElement root, byte[] binary, int accessorIndex)
    {
        var accessor = root.GetProperty("accessors")[accessorIndex];
        if (accessor.GetProperty("type").GetString() != "VEC4") throw new InvalidDataException("WEIGHTS_0 must be VEC4.");
        var component = accessor.GetProperty("componentType").GetInt32(); var componentSize = component switch { 5126 => 4, 5121 => 1, 5123 => 2, _ => throw new NotSupportedException("Unsupported WEIGHTS_0 component type.") };
        var normalized = accessor.TryGetProperty("normalized", out var norm) && norm.GetBoolean(); var view = root.GetProperty("bufferViews")[accessor.GetProperty("bufferView").GetInt32()]; var count = accessor.GetProperty("count").GetInt32();
        var offset = (view.TryGetProperty("byteOffset", out var vo) ? vo.GetInt32() : 0) + (accessor.TryGetProperty("byteOffset", out var ao) ? ao.GetInt32() : 0); var stride = view.TryGetProperty("byteStride", out var st) ? st.GetInt32() : componentSize * 4;
        if (stride < componentSize * 4 || (long)offset + (long)(count - 1) * stride + componentSize * 4 > binary.Length) throw new InvalidDataException("WEIGHTS_0 accessor exceeds the binary buffer.");
        var output = new Vector4[count];
        for (var i = 0; i < count; i++)
        {
            float Read(int c) => component switch { 5126 => ReadFloat(binary, offset + i * stride + c * 4), 5121 => normalized ? binary[offset + i * stride + c] / 255f : binary[offset + i * stride + c], 5123 => normalized ? BinaryPrimitives.ReadUInt16LittleEndian(binary.AsSpan(offset + i * stride + c * 2, 2)) / 65535f : BinaryPrimitives.ReadUInt16LittleEndian(binary.AsSpan(offset + i * stride + c * 2, 2)), _ => 0 };
            output[i] = new Vector4(Read(0), Read(1), Read(2), Read(3));
            var sum = output[i].X + output[i].Y + output[i].Z + output[i].W;
            if (sum > 1e-8f) output[i] /= sum;
        }
        return output;
    }

    private static int[] ReadIndices(JsonElement root, byte[] binary, int accessorIndex)
    {
        var accessor = root.GetProperty("accessors")[accessorIndex]; if (accessor.GetProperty("type").GetString() != "SCALAR") throw new InvalidDataException("Indices must be SCALAR.");
        var component = accessor.GetProperty("componentType").GetInt32(); var size = component switch { 5121 => 1, 5123 => 2, 5125 => 4, _ => throw new NotSupportedException("Unsupported index type.") };
        var view = root.GetProperty("bufferViews")[accessor.GetProperty("bufferView").GetInt32()]; var count = accessor.GetProperty("count").GetInt32(); var offset = (view.TryGetProperty("byteOffset", out var vo) ? vo.GetInt32() : 0) + (accessor.TryGetProperty("byteOffset", out var ao) ? ao.GetInt32() : 0); var stride = view.TryGetProperty("byteStride", out var st) ? st.GetInt32() : size;
        if (stride < size || (long)offset + (long)(count - 1) * stride + size > binary.Length) throw new InvalidDataException("Index accessor exceeds binary buffer bounds.");
        var result = new int[count]; for (var i = 0; i < count; i++) result[i] = size switch { 1 => binary[offset + i * stride], 2 => BinaryPrimitives.ReadUInt16LittleEndian(binary.AsSpan(offset + i * stride, 2)), _ => checked((int)BinaryPrimitives.ReadUInt32LittleEndian(binary.AsSpan(offset + i * stride, 4))) };
        return result;
    }

    private static float ReadFloat(byte[] data, int offset) => BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset, 4)));
}
