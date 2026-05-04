using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using Object = UnityEngine.Object;

[Serializable]
public sealed class ManualSkinnedMesh : IDisposable {
    public SkinnedMeshRenderer Original;
    public Mesh OutputMesh;
    public NativeDataHolder NativeDataHolder;
    public int VertexCount;
    public Mesh Mesh;

    public MeshFilter MeshFilter;
    public MeshRenderer MeshRenderer;
    public MeshCollider MeshCollider;
    public static bool Reinitializing;
    public NativeList<short> InfluenceBoneArray;

    public void Dispose() {
        if (NativeDataHolder != null) {
            NativeDataHolder.Dispose();
            InfluenceBoneArray.Dispose();
        }
        if (Mesh != null) {
            if (Application.isPlaying && !Reinitializing) {
                Object.Destroy(Mesh);
            } else {
                Object.DestroyImmediate(Mesh);
            }
        }
        if (MeshFilter != null) {
            if (Application.isPlaying && !Reinitializing) {
                Object.Destroy(MeshFilter);
                Object.Destroy(MeshRenderer);
            } else {
                Object.DestroyImmediate(MeshFilter);
                Object.DestroyImmediate(MeshRenderer);
            }
        }
        if (MeshCollider != null) {
            if (Application.isPlaying && !Reinitializing) {
                Object.Destroy(MeshCollider);
            } else {
                Object.DestroyImmediate(MeshCollider);
            }
        }
    }

    public JobHandle Initialize(SkinnedMeshRenderer smr, bool Visualizer, bool UseUnityMeshCollider, float MinBoneInfluence) {
        Original = smr;

        if (Visualizer || UseUnityMeshCollider) {
            Mesh = Object.Instantiate(smr.sharedMesh);
        }

        if (Visualizer) {
            MeshFilter = smr.gameObject.AddComponent<MeshFilter>();
            MeshRenderer = smr.gameObject.AddComponent<MeshRenderer>();

            MeshFilter.sharedMesh = Mesh;
            MeshRenderer.sharedMaterials = Original.sharedMaterials;
        }
        if (UseUnityMeshCollider) {
            MeshCollider = smr.gameObject.AddComponent<MeshCollider>();
            MeshCollider.sharedMesh = Mesh;
            MeshCollider.cookingOptions = MeshColliderCookingOptions.None;
        }

        NativeDataHolder = new NativeDataHolder();
        Mesh mesh = smr.sharedMesh;
        NativeDataHolder.Bindposes = new NativeArray<double4x4>(mesh.bindposes.Length, Allocator.Persistent);

        for (int i = 0; i < mesh.bindposes.Length; i++) {
            Matrix4x4 localToWorld = mesh.bindposes[i];
            double4x4 bindpose = new double4x4(
                localToWorld.m00, localToWorld.m01, localToWorld.m02, localToWorld.m03,
                localToWorld.m10, localToWorld.m11, localToWorld.m12, localToWorld.m13,
                localToWorld.m20, localToWorld.m21, localToWorld.m22, localToWorld.m23,
                localToWorld.m30, localToWorld.m31, localToWorld.m32, localToWorld.m33);
            NativeDataHolder.Bindposes[i] = bindpose;
        }

        VertexCount = mesh.vertexCount;
        int boneCount = smr.bones.Length;
        int BC = SkinningJob.BatchCount(VertexCount);

        NativeDataHolder.CollisionResult = new NativeList<CollisionResult>(128, Allocator.Persistent);
        NativeDataHolder.RaycastResult = new NativeList<CollisionResult>(128, Allocator.Persistent);

        NativeDataHolder.OriginalPositions = new NativeArray<Vector3>(mesh.vertices, Allocator.Persistent).Reinterpret<float3>();
        NativeDataHolder.BoneMatricesDouble = new NativeArray<double4x4>(boneCount, Allocator.Persistent);
        NativeDataHolder.BoneLocalToWorld = new NativeArray<double4x4>(boneCount, Allocator.Persistent);
        NativeDataHolder.BoneBounds = new NativeArray<double3x2>(boneCount * BC, Allocator.Persistent);
        NativeDataHolder.PartialBounds = new NativeArray<double3x2>(BC, Allocator.Persistent);
        NativeDataHolder.SkinnedPositionsDouble = new NativeArray<double3>(VertexCount, Allocator.Persistent);
        NativeDataHolder.SkinnedPositionsDoubleLastFrame = new NativeArray<double3>(VertexCount, Allocator.Persistent);
        NativeDataHolder.SkinnedPositionsFloat = new NativeArray<Vector3>(VertexCount, Allocator.Persistent);

        NativeDataHolder.BoneWeights = new NativeArray<BoneWeight>(mesh.boneWeights, Allocator.Persistent);
        NativeDataHolder.Triangles = new NativeArray<int>(mesh.triangles, Allocator.Persistent);

        return BuildInfluenceMaps(smr, mesh, NativeDataHolder, MinBoneInfluence);
    }


    [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
    public struct BuildBoneTriangleAssociationsJob : IJob {
        [ReadOnly] public NativeArray<float3> OriginalPositions;
        [ReadOnly] public NativeArray<int> Triangles;
        [ReadOnly] public NativeArray<BoneWeight> BoneWeights;
        public float MinBoneInfluence;

        public NativeParallelMultiHashMap<int, int> BoneToTrianglesWriter;
        public NativeParallelMultiHashMap<int, int> TriangleToBonesWriter;
        public NativeParallelMultiHashMap<int, int> UniqueBoneToTriangle;

        public void Execute() {
            int L = Triangles.Length / 3;
            for (int t = 0; t < L; t++) {
                FixedList128Bytes<int> bonesInTri = new FixedList128Bytes<int>();

                UniqueBoneToTriangle.Add(GetDominantBoneForTriangle(Triangles[t * 3], Triangles[t * 3 + 1], Triangles[t * 3 + 2]), t);
                for (int vLocal = 0; vLocal < 3; vLocal++) {
                    int vertIndex = Triangles[t * 3 + vLocal];
                    BoneWeight bw = BoneWeights[vertIndex];

                    if (bw.weight0 > MinBoneInfluence) TryAddUnique(ref bonesInTri, bw.boneIndex0);
                    if (bw.weight1 > MinBoneInfluence) TryAddUnique(ref bonesInTri, bw.boneIndex1);
                    if (bw.weight2 > MinBoneInfluence) TryAddUnique(ref bonesInTri, bw.boneIndex2);
                    if (bw.weight3 > MinBoneInfluence) TryAddUnique(ref bonesInTri, bw.boneIndex3);
                }

                foreach (int bone in bonesInTri) {
                    BoneToTrianglesWriter.Add(bone, t);
                    TriangleToBonesWriter.Add(t, bone);
                }
            }
        }

        [BurstCompile]
        private int GetDominantBoneForTriangle(int v0, int v1, int v2) {
            // Simple but effective: dominant bone across the three vertices
            // (boneIndex0 is usually the strongest since weights are sorted)
            int b0 = BoneWeights[v0].boneIndex0;
            int b1 = BoneWeights[v1].boneIndex0;
            int b2 = BoneWeights[v2].boneIndex0;

            // Could do weighted majority, but this is fast and sufficient for most cases
            if (b0 == b1 && b1 == b2) return b0;

            // Quick vote
            if (b0 == b1) return b0;
            if (b1 == b2) return b1;
            if (b0 == b2) return b0;

            return b0; // fallback to first vertex
        }

        [BurstCompile]
        static void TryAddUnique(ref FixedList128Bytes<int> list, int value) {
            for (int i = 0; i < list.Length; i++) {
                if (list[i] == value)
                    return;
            }
            list.Add(value);
        }
    }

    [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
    public struct SerializeTriangleToBoneAssociationsJob : IJob {
        public NativeParallelMultiHashMap<int, int> TempTriangleContainer;
        public NativeArray<int> UniqueBoneToTriangle;
        public NativeArray<int2> UniqueBoneToTriangleStartIndexAndSize;

        public void Execute() {
            (NativeArray<int> Array, int Count) = TempTriangleContainer.GetUniqueKeyArray(Allocator.Temp);
            int StartI = 0;
            for (int i = 0; i < Count; i++) {
                int CIndex = StartI;
                int TotalI = 0;
                if (TempTriangleContainer.TryGetFirstValue(Array[i], out int V, out NativeParallelMultiHashMapIterator<int> E)) {
                    do {
                        UniqueBoneToTriangle[CIndex++] = V;
                        TotalI++;
                    } while (TempTriangleContainer.TryGetNextValue(out V, ref E));
                    UniqueBoneToTriangleStartIndexAndSize[Array[i]] = new int2(StartI, TotalI);
                }
                StartI = CIndex;
            }
            Array.Dispose();
        }
    }

    private JobHandle BuildInfluenceMaps(SkinnedMeshRenderer smr, Mesh mesh, NativeDataHolder NativeDataHolder, float MinBoneInfluence) {
        int boneCount = smr.bones.Length;
        int triangleCount = mesh.triangles.Length / 3;

        // Allocate maps
        NativeDataHolder.BoneToTriangles = new NativeParallelMultiHashMap<int, int>(boneCount * 10, Allocator.Persistent); // rough estimate
        NativeDataHolder.TriangleToBones = new NativeParallelMultiHashMap<int, int>(triangleCount * 3, Allocator.Persistent);
        NativeDataHolder.UniqueBoneToTriangle = new NativeArray<int>(triangleCount, Allocator.Persistent);
        NativeDataHolder.UniqueBoneToTriangleStartIndexAndSize = new NativeArray<int2>(boneCount, Allocator.Persistent);

        NativeParallelMultiHashMap<int, int> TempTriangleContainer = new NativeParallelMultiHashMap<int, int>(triangleCount, Allocator.Persistent);

        var job = new BuildBoneTriangleAssociationsJob {
            OriginalPositions = NativeDataHolder.OriginalPositions,
            Triangles = NativeDataHolder.Triangles,
            BoneWeights = NativeDataHolder.BoneWeights,
            MinBoneInfluence = MinBoneInfluence,
            BoneToTrianglesWriter = NativeDataHolder.BoneToTriangles,
            TriangleToBonesWriter = NativeDataHolder.TriangleToBones,
            UniqueBoneToTriangle = TempTriangleContainer
        };

        var job2 = new SerializeTriangleToBoneAssociationsJob {
            TempTriangleContainer = TempTriangleContainer,
            UniqueBoneToTriangle = NativeDataHolder.UniqueBoneToTriangle,
            UniqueBoneToTriangleStartIndexAndSize = NativeDataHolder.UniqueBoneToTriangleStartIndexAndSize
        };

        return TempTriangleContainer.Dispose(job2.Schedule(job.Schedule()));
    }

    public JobHandle Skin(NativeArray<double4x4> BoneMatricesDouble, bool Visualizer, bool UseUnityMeshCollider, float MinBoneInfluence, double4x4 rootMatrixDouble, JobHandle Bone) {
        int Count = SkinningJob.BatchCount(NativeDataHolder.OriginalPositions.Length);
        SkinningJob _SkinningJob = new SkinningJob {
            OriginalPositions = NativeDataHolder.OriginalPositions,
            PartialBounds = NativeDataHolder.PartialBounds,
            BoneBounds = NativeDataHolder.BoneBounds,
            BoneWeights = NativeDataHolder.BoneWeights,
            BoneMatrices = BoneMatricesDouble,
            SkinnedPositionsDouble = NativeDataHolder.SkinnedPositionsDouble,
            SkinnedPositionsFloat = NativeDataHolder.SkinnedPositionsFloat,
            RootInverseMatrix = rootMatrixDouble,
            UpdateMesh = Visualizer || UseUnityMeshCollider,
            MinBoneInfluence = MinBoneInfluence
        };
        BoundsJob BoundsJob = new BoundsJob() {
            PartialBounds = NativeDataHolder.PartialBounds,
            C = Count,
            BC = BoneMatricesDouble.Length,
            InfluenceBoneArray = InfluenceBoneArray,
            BoneBounds = NativeDataHolder.BoneBounds
        };

        return BoundsJob.Schedule(_SkinningJob.Schedule(Count, 1, Bone));
    }

    [BurstCompile(FloatPrecision.High, FloatMode.Fast, OptimizeFor = OptimizeFor.Performance)]
    private struct BoundsJob : IJob {
        public NativeArray<double3x2> PartialBounds;
        public int C;
        public int BC;
        public NativeList<short> InfluenceBoneArray;
        public NativeArray<double3x2> BoneBounds;

        public void Execute() {
            {
                double3x2 B = PartialBounds[0];
                for (int i = 1; i < PartialBounds.Length; i++) {
                    B.c0 = math.min(B.c0, PartialBounds[i].c0);
                    B.c1 = math.max(B.c1, PartialBounds[i].c1);
                }
                PartialBounds[0] = B;
            }

            for (int b = 0; b < InfluenceBoneArray.Length; b++) {
                int BIndex = InfluenceBoneArray[b];
                double3x2 B = BoneBounds[BIndex];
                for (int i = 0; i < C; i++) {
                    double3x2 B2 = BoneBounds[BIndex + i * BC];
                    if (double.IsNaN(B.c0.x)) {
                        B = B2;
                    } else if (!double.IsNaN(B2.c0.x)) {
                        B.c0 = math.min(B.c0, B2.c0);
                        B.c1 = math.max(B.c1, B2.c1);
                    }
                }
                BoneBounds[BIndex] = B;
            }
        }
    }

    [BurstCompile(FloatPrecision.High, FloatMode.Fast, OptimizeFor = OptimizeFor.Performance)]
    private struct SkinningJob : IJobParallelFor {
        public static int BatchCount(int VertexCount) {
            return (int)math.ceil(VertexCount * 1f / SkinningJob.JOB_BATCH_SIZE);
        }

        const int JOB_BATCH_SIZE = 128;

        [ReadOnly, NativeDisableParallelForRestriction]
        public NativeArray<float3> OriginalPositions;

        [ReadOnly, NativeDisableParallelForRestriction]
        public NativeArray<BoneWeight> BoneWeights;

        [ReadOnly, NativeDisableParallelForRestriction]
        public NativeArray<double4x4> BoneMatrices;

        [WriteOnly, NativeDisableParallelForRestriction]
        public NativeArray<double3x2> PartialBounds;

        [NativeDisableParallelForRestriction] public NativeArray<double3x2> BoneBounds;

        [WriteOnly, NativeDisableParallelForRestriction]
        public NativeArray<double3> SkinnedPositionsDouble;

        [WriteOnly, NativeDisableParallelForRestriction]
        public NativeArray<Vector3> SkinnedPositionsFloat;

        [ReadOnly] public double4x4 RootInverseMatrix;
        [ReadOnly] public bool UpdateMesh;
        [ReadOnly] public float MinBoneInfluence;

        public void Execute(int batchIndex) {
            int StartIndex = batchIndex * JOB_BATCH_SIZE;
            int EndIndex = StartIndex + JOB_BATCH_SIZE;
            if (EndIndex > OriginalPositions.Length) {
                EndIndex = OriginalPositions.Length;
            }
            double3x2 B = default;
            int Bonecount = BoneMatrices.Length;

            for (int bbi = 0; bbi < Bonecount; bbi++) {
                BoneBounds[bbi + batchIndex * Bonecount] = double.NaN;
            }
            for (int index = StartIndex; index < EndIndex; index++) {
                float3 originalPos = OriginalPositions[index];
                double4 vert = new double4(originalPos.x, originalPos.y, originalPos.z, 1.0);

                BoneWeight bw = BoneWeights[index];

                int4 bi = new int4(bw.boneIndex0, bw.boneIndex1, bw.boneIndex2, bw.boneIndex3);

                double4x4 m0 = BoneMatrices[bi.x];
                double4x4 m1 = BoneMatrices[bi.y];
                double4x4 m2 = BoneMatrices[bi.z];
                double4x4 m3 = BoneMatrices[bi.w];

                double4 w0 = new double4(bw.weight0, bw.weight1, bw.weight2, bw.weight3);

                double4 skinned =
                    math.mul(m0, vert) * w0.x +
                    math.mul(m1, vert) * w0.y +
                    math.mul(m2, vert) * w0.z +
                    math.mul(m3, vert) * w0.w;

                double3 skinnedXYZ = skinned.xyz;
                for (int i = 0; i < 4; i++) {
                    if (w0[i] > MinBoneInfluence) {
                        int BIndex = bi[i];
                        int BBAIndex = bi[i] + batchIndex * Bonecount;
                        double3x2 BB = BoneBounds[BBAIndex];
                        if (!double.IsNaN(BB.c0.x)) {
                            BoneBounds[BBAIndex] = new double3x2(math.min(skinnedXYZ, BB.c0), math.max(skinnedXYZ, BB.c1));
                        } else {
                            BoneBounds[BBAIndex] = new double3x2(skinnedXYZ, skinnedXYZ);
                        }
                    }
                }

                SkinnedPositionsDouble[index] = skinnedXYZ;

                if (index == StartIndex) {
                    B = new double3x2(skinnedXYZ, skinnedXYZ);
                } else {
                    B.c0 = math.min(B.c0, skinnedXYZ);
                    B.c1 = math.max(B.c1, skinnedXYZ);
                }
                if (UpdateMesh) {
                    double4 skinnedLocal = math.mul(RootInverseMatrix, skinned);

                    SkinnedPositionsFloat[index] = new Vector3((float)skinnedLocal.x, (float)skinnedLocal.y, (float)skinnedLocal.z);
                }
            }
            PartialBounds[batchIndex] = B;
        }
    }
}