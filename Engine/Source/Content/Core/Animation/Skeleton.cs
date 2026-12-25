using Microsoft.Xna.Framework;

namespace Virgo.Core.Animation;

public sealed record Bone(string Name, int ParentIndex, Matrix InverseBindPose);

public sealed class Skeleton
{
    public IReadOnlyList<Bone> Bones { get; }
    public Skeleton(IReadOnlyList<Bone> bones)
    {
        ArgumentNullException.ThrowIfNull(bones);
        Bones = Array.AsReadOnly(bones.ToArray());
        for (var i = 0; i < bones.Count; i++)
            if (bones[i].ParentIndex >= i || bones[i].ParentIndex < -1)
                throw new ArgumentException("Bones must be parent-first, with root parent index -1.", nameof(bones));
    }

    public Matrix[] BuildPose(ReadOnlySpan<Matrix> localTransforms)
    {
        var world = new Matrix[Bones.Count];
        BuildPoseInto(localTransforms, world);
        return world;
    }

    public void BuildPoseInto(ReadOnlySpan<Matrix> localTransforms, Span<Matrix> worldTransforms)
    {
        if (localTransforms.Length != Bones.Count || worldTransforms.Length != Bones.Count)
            throw new ArgumentException("One local and world transform per bone is required.");
        for (var i = 0; i < Bones.Count; i++)
        {
            var parent = Bones[i].ParentIndex;
            // MonoGame transforms row vectors (position * matrix): apply the local transform first, then parent world.
            worldTransforms[i] = parent < 0 ? localTransforms[i] : localTransforms[i] * worldTransforms[parent];
        }
    }
}

public sealed class SkeletonAnimator
{
    private readonly Skeleton _skeleton;
    private readonly Matrix[] _local;
    private readonly Matrix[] _pose;
    private readonly Matrix[] _skinMatrices;

    public SkeletonAnimator(Skeleton skeleton)
    {
        _skeleton = skeleton ?? throw new ArgumentNullException(nameof(skeleton));
        _local = new Matrix[skeleton.Bones.Count];
        _pose = new Matrix[skeleton.Bones.Count];
        _skinMatrices = new Matrix[skeleton.Bones.Count];
        Array.Fill(_local, Matrix.Identity);
    }

    public void SetLocalTransform(int boneIndex, Matrix transform) => _local[boneIndex] = transform;
    /// <summary>Returns animator-owned storage that is overwritten by the next call.</summary>
    public Matrix[] SkinMatrices()
    {
        _skeleton.BuildPoseInto(_local, _pose);
        for (var i = 0; i < _pose.Length; i++) _skinMatrices[i] = _skeleton.Bones[i].InverseBindPose * _pose[i];
        return _skinMatrices;
    }
}
