using System;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

public sealed class NativeDataHolder : IDisposable {
    public NativeArray<double4x4> Bindposes;
    public NativeArray<double4x4> BoneMatricesDouble;
    public NativeArray<float3> OriginalPositions;
    public NativeArray<double3x2> PartialBounds;
    public NativeList<CollisionResult> CollisionResult;
    public NativeList<CollisionResult> RaycastResult;

    public NativeArray<double3> SkinnedPositionsDouble;
    public NativeArray<double3> SkinnedPositionsDoubleLastFrame;
    public NativeArray<Vector3> SkinnedPositionsFloat;
    public NativeArray<BoneWeight> BoneWeights;
    public NativeArray<int> Triangles;
    public NativeArray<double4x4> BoneLocalToWorld;
    public NativeArray<double3x2> BoneBounds;
    public NativeParallelMultiHashMap<int, int> BoneToTriangles;
    public NativeParallelMultiHashMap<int, int> TriangleToBones;
    public NativeArray<int> UniqueBoneToTriangle;
    public NativeArray<int2> UniqueBoneToTriangleStartIndexAndSize;

    public void Dispose() {
        Bindposes.Dispose();
        BoneMatricesDouble.Dispose();
        OriginalPositions.Dispose();
        PartialBounds.Dispose();
        CollisionResult.Dispose();
        RaycastResult.Dispose();

        SkinnedPositionsDouble.Dispose();
        SkinnedPositionsDoubleLastFrame.Dispose();
        SkinnedPositionsFloat.Dispose();
        BoneWeights.Dispose();
        Triangles.Dispose();
        BoneBounds.Dispose();
        BoneLocalToWorld.Dispose();
        BoneToTriangles.Dispose();
        TriangleToBones.Dispose();
        UniqueBoneToTriangle.Dispose();
    }
}