#define DISABLE_DEBUG_LINES

using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;

public struct CollisionResult {
    //Which DoublePrecisionCPUSkinner was hit
    public int SKIndex;
    public byte SKVersion;

    //Which SkinnedMeshes in the DoublePrecisionCPUSkinner was hit
    public int MSKMIndex;
    public byte MSKMVersion;

    //Which Triangle was hit
    public int TriangleIndex;
    public double Distance;

    //Position in the hit triangle
    public double3 TriangleBarycentric;

    //Triangle movement since last frame
    public double3 TriangleDelta;

    //For internal use, to known whom to report the result
    internal int ColliderIndex;
    public bool Hit;

    public List<Transform> GetBonesHit() {
        ManualSkinnedMesh Mesh = GetMesh();
        NativeDataHolder NDH = Mesh.NativeDataHolder;
        List<Transform> Bones = new List<Transform>();
        if (NDH.TriangleToBones.TryGetFirstValue(TriangleIndex, out int R, out NativeParallelMultiHashMapIterator<int> IT)) {
            Bones.Add(Mesh.Original.bones[R]);
            while (NDH.TriangleToBones.TryGetNextValue(out R, ref IT)) {
                Bones.Add(Mesh.Original.bones[R]);
            }
        }
        return Bones;
    }

    public Vector3 Position() {
        ManualSkinnedMesh Mesh = GetMesh();
        NativeDataHolder NDH = Mesh.NativeDataHolder;
        double3 _A = NDH.SkinnedPositionsDouble[NDH.Triangles[TriangleIndex * 3 + 0]];
        double3 _B = NDH.SkinnedPositionsDouble[NDH.Triangles[TriangleIndex * 3 + 1]];
        double3 _C = NDH.SkinnedPositionsDouble[NDH.Triangles[TriangleIndex * 3 + 2]];
        return (float3)(TriangleBarycentric.x * _A + TriangleBarycentric.y * _B + TriangleBarycentric.z * _C);
    }

    public ManualSkinnedMesh GetMesh() {
        return CollisionCalculatorManager.GetMesh(SKIndex, MSKMIndex, SKVersion, MSKMVersion);
    }
}

public class RaycastRequest {
    public RaycastRequestS Request;
    public Action<ManualSkinnedMesh, int, double3, CollisionResult> Callback;

    public RaycastRequest(double3 From, double3 Direction, double Distance, Action<ManualSkinnedMesh, int, double3, CollisionResult> Callback) {
        Request = new RaycastRequestS() {
            StartPosition = From,
            EndPosition = From + math.normalize(Direction) * Distance
        };
        this.Callback = Callback;
    }
}

public struct RaycastRequestS {
    public double3 StartPosition;
    public double3 EndPosition;
}

public sealed class CollisionCalculatorManager : MonoBehaviour {
    private bool AnyExists = false;
    private static byte ActiveDoublePrecisionCPUSkinnersVersion;
    private static readonly List<DoublePrecisionCPUSkinner> ActiveDoublePrecisionCPUSkinners = new List<DoublePrecisionCPUSkinner>();
    private static readonly List<ICollidableToTrack> TrackingCollidables = new List<ICollidableToTrack>();
    private static readonly List<ICollidableToTrack> LastTestCollidables = new List<ICollidableToTrack>();
    private static readonly List<RaycastRequest> Raycast = new List<RaycastRequest>();
    private static readonly List<Action<ManualSkinnedMesh, int, double3, CollisionResult>> LastTestRaycastCallbacks = new List<Action<ManualSkinnedMesh, int, double3, CollisionResult>>();
    private static CollisionResult[] RaycastCollectionList = new CollisionResult[128]; //Why only done to raycasts? Manually collecting collisions for colliders can be used to detect pinching, raycasts don't need that
    private NativeList<CollisionData> CollisionDataList;
    private NativeList<CollisionData> RaycastDataList;
    private static JobHandle CollisionJobHandle;
    public static bool FixedUpdateRan;
    private static int LastSkinnedFrame;

    private void OnEnable() {
        if (AnyExists) {
            Debug.LogError("There can be only one CollisionCalculatorManager");
        }
        CollisionDataList = new NativeList<CollisionData>(1024, Allocator.Persistent);
        RaycastDataList = new NativeList<CollisionData>(1024, Allocator.Persistent);
        AnyExists = true;
        if (!TryGetComponent(out CollisionCalculatorManager2ElectricBoogaloo M2)) {
            gameObject.AddComponent<CollisionCalculatorManager2ElectricBoogaloo>();
        }

        //This scripts runs last at 32000 Script Execution Order, ensuring that it only queues Skinning and Collision after everything that may affect bone positions or request raycasts or be collided for have
        //been processed, and CollisionCalculatorManager2ElectricBoogaloo at -32000 Script Execution Order will complete the operation first thing in LateUpdate, so all other Monobehaviors will know for sure
        //that all collision checks were completed by the time LateUpdate starts for them
    }

    private void OnDisable() {
        CollisionDataList.Dispose();
        RaycastDataList.Dispose();
        AnyExists = false;
        if (TryGetComponent(out CollisionCalculatorManager2ElectricBoogaloo M2)) {
            Destroy(M2);
        }
    }

    private void Update() {
        if (FixedUpdateRan) {
            CollectAndProcess();
        }
        FixedUpdateRan = true;
        JobHandle JH = default;
        foreach (DoublePrecisionCPUSkinner SK in ActiveDoublePrecisionCPUSkinners) {
            JH = JobHandle.CombineDependencies(JH, SK.Skin());
        }
        CollisionDataList.Clear();
        RaycastDataList.Clear();
        LastTestCollidables.Clear();
        LastTestRaycastCallbacks.Clear();

        if (RaycastCollectionList.Length < Raycast.Count) {
            RaycastCollectionList = new CollisionResult[Raycast.Count * 2];
        }

        foreach (RaycastRequest R in Raycast) {
            RaycastDataList.Add(new CollisionData() { CurrentPosition = R.Request.EndPosition, LastPosition = R.Request.StartPosition, Type = ColliderType.Point });
            LastTestRaycastCallbacks.Add(R.Callback);
        }
        Raycast.Clear();

        bool HasRaycast = RaycastDataList.Length > 0;

        foreach (ICollidableToTrack ICollidableToTrack in TrackingCollidables) {
            CollisionDataList.Add(ICollidableToTrack.GetCollisionData());
            LastTestCollidables.Add(ICollidableToTrack);
        }

        bool HasCollision = CollisionDataList.Length > 0;

        int COLDataSize = CollisionDataList.Length;
        int RAYDataSize = RaycastDataList.Length;

        CollisionCheckingJob CollisionCheckingJob = new CollisionCheckingJob();
        CollisionCheckingJob.DT = Time.fixedDeltaTime;

        if (!HasRaycast && !HasCollision) {
            JH.Complete();
            LastSkinnedFrame = Time.frameCount;
            FixedUpdateRan = false;
            return;
        }
        CollisionJobHandle = default;
        for (var SKIndex = 0; SKIndex < ActiveDoublePrecisionCPUSkinners.Count; SKIndex++) {
            CollisionCheckingJob.SKIndex = SKIndex;
            CollisionCheckingJob.SKVersion = ActiveDoublePrecisionCPUSkinnersVersion;
            DoublePrecisionCPUSkinner SK = ActiveDoublePrecisionCPUSkinners[SKIndex];
            for (var MSKMIndex = 0; MSKMIndex < SK.SkinnedMeshes.Length; MSKMIndex++) {
                CollisionCheckingJob.MSKMIndex = MSKMIndex;
                CollisionCheckingJob.MSKMVersion = SK.GetVersion();
                ManualSkinnedMesh MSKM = SK.SkinnedMeshes[MSKMIndex];

                NativeDataHolder NH = MSKM.NativeDataHolder;

                NH.CollisionResult.Clear();
                NH.RaycastResult.Clear();

                CollisionCheckingJob.Bounds = NH.PartialBounds;
                CollisionCheckingJob.InfluenceBoneArray = MSKM.InfluenceBoneArray;
                CollisionCheckingJob.BoneBounds = NH.BoneBounds;

                CollisionCheckingJob.UniqueBoneToTriangle = NH.UniqueBoneToTriangle;
                CollisionCheckingJob.UniqueBoneToTriangleStartIndexAndSize = NH.UniqueBoneToTriangleStartIndexAndSize;

                CollisionCheckingJob.SkinnedPositionsDouble = NH.SkinnedPositionsDouble;
                CollisionCheckingJob.SkinnedPositionsDoubleLastFrame = NH.SkinnedPositionsDoubleLastFrame;
                CollisionCheckingJob.Triangles = NH.Triangles;

                if (HasCollision) {
                    CollisionCheckingJob.CollisionDataList = CollisionDataList;
                    CollisionCheckingJob.CollisionResult = NH.CollisionResult.AsParallelWriter();
                    CollisionJobHandle = JobHandle.CombineDependencies(CollisionJobHandle, CollisionCheckingJob.Schedule(COLDataSize, 1, JH));
                }
                if (HasRaycast) {
                    CollisionCheckingJob.CollisionDataList = RaycastDataList;
                    CollisionCheckingJob.CollisionResult = NH.RaycastResult.AsParallelWriter();
                    CollisionJobHandle = JobHandle.CombineDependencies(CollisionJobHandle, CollisionCheckingJob.Schedule(RAYDataSize, 1, JH));
                }
            }
        }
    }

    static readonly ProfilerMarker _RaycastNow = new ProfilerMarker("RaycastNow");
    static readonly ProfilerMarker _BatchRaycastNow = new ProfilerMarker("BatchRaycastNow");
    static readonly ProfilerMarker CollisionCheckInstantBurstedMarker = new ProfilerMarker("CollisionCheckInstantBursted.Raycast");


    public static void BatchRaycastNow(RaycastRequest[] raycastRequests) {
        using (_BatchRaycastNow.Auto()) {
            if (FixedUpdateRan) {
                CollectAndProcess();
            }
            CollisionResult[] RaycastCollectionList = new CollisionResult[raycastRequests.Length];
            NativeList<CollisionData> Raycast = new NativeList<CollisionData>(raycastRequests.Length, Allocator.TempJob);
            for (int i = 0; i < raycastRequests.Length; i++) {
                Raycast.Add(new CollisionData() { CurrentPosition = raycastRequests[i].Request.EndPosition, LastPosition = raycastRequests[i].Request.StartPosition, Type = ColliderType.Point });
                RaycastCollectionList[i].Distance = float.MaxValue;
            }

            CollisionCheckingJob CollisionCheckingJob = new CollisionCheckingJob();
            CollisionCheckingJob.DT = Time.fixedDeltaTime;
            for (var SKIndex = 0; SKIndex < ActiveDoublePrecisionCPUSkinners.Count; SKIndex++) {
                CollisionCheckingJob.SKIndex = SKIndex;
                CollisionCheckingJob.SKVersion = ActiveDoublePrecisionCPUSkinnersVersion;
                DoublePrecisionCPUSkinner SK = ActiveDoublePrecisionCPUSkinners[SKIndex];
                for (var MSKMIndex = 0; MSKMIndex < SK.SkinnedMeshes.Length; MSKMIndex++) {
                    CollisionCheckingJob.MSKMIndex = MSKMIndex;
                    CollisionCheckingJob.MSKMVersion = SK.GetVersion();
                    ManualSkinnedMesh MSKM = SK.SkinnedMeshes[MSKMIndex];

                    NativeDataHolder NH = MSKM.NativeDataHolder;

                    NH.CollisionResult.Clear();
                    NH.RaycastResult.Clear();

                    CollisionCheckingJob.Bounds = NH.PartialBounds;
                    CollisionCheckingJob.InfluenceBoneArray = MSKM.InfluenceBoneArray;
                    CollisionCheckingJob.BoneBounds = NH.BoneBounds;

                    CollisionCheckingJob.UniqueBoneToTriangle = NH.UniqueBoneToTriangle;
                    CollisionCheckingJob.UniqueBoneToTriangleStartIndexAndSize = NH.UniqueBoneToTriangleStartIndexAndSize;

                    CollisionCheckingJob.SkinnedPositionsDouble = NH.SkinnedPositionsDouble;
                    CollisionCheckingJob.SkinnedPositionsDoubleLastFrame = NH.SkinnedPositionsDoubleLastFrame;
                    CollisionCheckingJob.Triangles = NH.Triangles;

                    CollisionCheckingJob.CollisionDataList = Raycast;
                    CollisionCheckingJob.CollisionResult = NH.RaycastResult.AsParallelWriter();

                    CollisionJobHandle = JobHandle.CombineDependencies(CollisionJobHandle, CollisionCheckingJob.Schedule(raycastRequests.Length, 3, default));
                    // CollisionResult C;
                    //     if (CollisionCheckInstantBursted.Raycast(ref CollisionCheckingJob, out C)) {
                    //         if (C.Distance < MaxDistance) { //manual collection is done to enable pinching to be detected, which I don't, but it's possible to
                    //             if (C.Distance < ClosestHit) { //manual collection is done to enable pinching to be detected, which I don't, but it's possible to
                    //                 ClosestHit = C.Distance;
                    //                 Result = C;
                    //                 AnyHit = true;
                    //             }
                    //         }
                    //     }
                }
            }
            using (CollisionCheckInstantBurstedMarker.Auto()) {
                CollisionJobHandle.Complete();
                for (var SKIndex = 0; SKIndex < ActiveDoublePrecisionCPUSkinners.Count; SKIndex++) {
                    DoublePrecisionCPUSkinner SK = ActiveDoublePrecisionCPUSkinners[SKIndex];
                    for (var MSKMIndex = 0; MSKMIndex < SK.SkinnedMeshes.Length; MSKMIndex++) {
                        ManualSkinnedMesh MSKM = SK.SkinnedMeshes[MSKMIndex];
                        NativeDataHolder NH = MSKM.NativeDataHolder;
                        for (int i = 0; i < NH.RaycastResult.Length; i++) {
                            CollisionResult C = NH.RaycastResult[i];
                            if (C.Distance < RaycastCollectionList[C.ColliderIndex].Distance) { //manual collection is done to enable pinching to be detected, which I don't, but it's possible to
                                RaycastCollectionList[C.ColliderIndex] = C;
                            }
                        }
                    }
                }

                for (int i = 0; i < raycastRequests.Length; i++) {
                    CollisionResult C = RaycastCollectionList[i];
                    if (C.Distance < Double.PositiveInfinity) {
                        raycastRequests[i].Callback(ActiveDoublePrecisionCPUSkinners[C.SKIndex].SkinnedMeshes[C.MSKMIndex], C.TriangleIndex, C.TriangleBarycentric, C);
                    }
                }
            }
            Raycast.Dispose();
        }
    }

    public static bool RaycastNow(double3 From, double3 To, float MaxDistance, out CollisionResult Result) {
        using (_RaycastNow.Auto()) {
            Result = default;
            double ClosestHit = double.MaxValue;
            bool AnyHit = false;
            if (FixedUpdateRan) {
                CollectAndProcess();
            }
            NativeList<CollisionData> Raycast = new NativeList<CollisionData>(1, Allocator.TempJob);

            Raycast.Add(new CollisionData() { CurrentPosition = To, LastPosition = From, Type = ColliderType.Point });

            CollisionCheckingJob CollisionCheckingJob = new CollisionCheckingJob();
            CollisionCheckingJob.DT = Time.fixedDeltaTime;
            for (var SKIndex = 0; SKIndex < ActiveDoublePrecisionCPUSkinners.Count; SKIndex++) {
                CollisionCheckingJob.SKIndex = SKIndex;
                CollisionCheckingJob.SKVersion = ActiveDoublePrecisionCPUSkinnersVersion;
                DoublePrecisionCPUSkinner SK = ActiveDoublePrecisionCPUSkinners[SKIndex];
                for (var MSKMIndex = 0; MSKMIndex < SK.SkinnedMeshes.Length; MSKMIndex++) {
                    CollisionCheckingJob.MSKMIndex = MSKMIndex;
                    CollisionCheckingJob.MSKMVersion = SK.GetVersion();
                    ManualSkinnedMesh MSKM = SK.SkinnedMeshes[MSKMIndex];

                    NativeDataHolder NH = MSKM.NativeDataHolder;

                    NH.CollisionResult.Clear();
                    NH.RaycastResult.Clear();

                    CollisionCheckingJob.Bounds = NH.PartialBounds;
                    CollisionCheckingJob.InfluenceBoneArray = MSKM.InfluenceBoneArray;
                    CollisionCheckingJob.BoneBounds = NH.BoneBounds;

                    CollisionCheckingJob.UniqueBoneToTriangle = NH.UniqueBoneToTriangle;
                    CollisionCheckingJob.UniqueBoneToTriangleStartIndexAndSize = NH.UniqueBoneToTriangleStartIndexAndSize;

                    CollisionCheckingJob.SkinnedPositionsDouble = NH.SkinnedPositionsDouble;
                    CollisionCheckingJob.SkinnedPositionsDoubleLastFrame = NH.SkinnedPositionsDoubleLastFrame;
                    CollisionCheckingJob.Triangles = NH.Triangles;

                    CollisionCheckingJob.CollisionDataList = Raycast;
                    CollisionCheckingJob.CollisionResult = NH.RaycastResult.AsParallelWriter();

                    CollisionJobHandle = JobHandle.CombineDependencies(CollisionJobHandle, CollisionCheckingJob.Schedule(1, 1, default));
                    // CollisionResult C;
                    //     if (CollisionCheckInstantBursted.Raycast(ref CollisionCheckingJob, out C)) {
                    //         if (C.Distance < MaxDistance) { //manual collection is done to enable pinching to be detected, which I don't, but it's possible to
                    //             if (C.Distance < ClosestHit) { //manual collection is done to enable pinching to be detected, which I don't, but it's possible to
                    //                 ClosestHit = C.Distance;
                    //                 Result = C;
                    //                 AnyHit = true;
                    //             }
                    //         }
                    //     }
                }
            }
            using (CollisionCheckInstantBurstedMarker.Auto()) {
                CollisionJobHandle.Complete();
                for (var SKIndex = 0; SKIndex < ActiveDoublePrecisionCPUSkinners.Count; SKIndex++) {
                    DoublePrecisionCPUSkinner SK = ActiveDoublePrecisionCPUSkinners[SKIndex];
                    for (var MSKMIndex = 0; MSKMIndex < SK.SkinnedMeshes.Length; MSKMIndex++) {
                        ManualSkinnedMesh MSKM = SK.SkinnedMeshes[MSKMIndex];
                        NativeDataHolder NH = MSKM.NativeDataHolder;
                        for (int i = 0; i < NH.RaycastResult.Length; i++) {
                            CollisionResult C = NH.RaycastResult[i];
                            if (C.Distance < MaxDistance) {
                                if (C.Distance < ClosestHit) {
                                    ClosestHit = C.Distance;
                                    Result = C;
                                    AnyHit = true;
                                }
                            }
                        }
                    }
                }
            }
            Raycast.Dispose();
            return AnyHit;
        }
    }

    public static void CollectAndProcess() {
        FixedUpdateRan = false;
        CollisionJobHandle.Complete();
        LastSkinnedFrame = Time.frameCount;

        foreach (var T in LastTestCollidables) {
            T.PrepareToCollect();
        }
        for (var index = 0; index < RaycastCollectionList.Length; index++) {
            RaycastCollectionList[index].Distance = Double.PositiveInfinity;
        }
        HashSet<int> Collected = new HashSet<int>();
        for (var SKIndex = 0; SKIndex < ActiveDoublePrecisionCPUSkinners.Count; SKIndex++) {
            DoublePrecisionCPUSkinner SK = ActiveDoublePrecisionCPUSkinners[SKIndex];
            for (var MSKMIndex = 0; MSKMIndex < SK.SkinnedMeshes.Length; MSKMIndex++) {
                ManualSkinnedMesh MSKM = SK.SkinnedMeshes[MSKMIndex];
                NativeDataHolder NH = MSKM.NativeDataHolder;
                foreach (CollisionResult C in NH.CollisionResult) {
                    LastTestCollidables[C.ColliderIndex].CollectCollision(ActiveDoublePrecisionCPUSkinners[C.SKIndex].SkinnedMeshes[C.MSKMIndex], C.TriangleIndex, C.TriangleBarycentric, C);
                }
                foreach (CollisionResult C in NH.RaycastResult) {
                    if (C.Distance < RaycastCollectionList[C.ColliderIndex].Distance) { //manual collection is done to enable pinching to be detected, which I don't, but it's possible to
                        RaycastCollectionList[C.ColliderIndex] = C;
                        Collected.Add(C.ColliderIndex);
                    }
                }
            }
        }
        foreach (int I in Collected) {
            CollisionResult C = RaycastCollectionList[I];
            if (C.Distance < Double.PositiveInfinity) {
                LastTestRaycastCallbacks[I](ActiveDoublePrecisionCPUSkinners[C.SKIndex].SkinnedMeshes[C.MSKMIndex], C.TriangleIndex, C.TriangleBarycentric, C);
            }
        }
        foreach (var T in LastTestCollidables) {
            T.PerformCollisions();
        }
    }

    // [BurstCompile(FloatPrecision.High, FloatMode.Fast, OptimizeFor = OptimizeFor.Performance)]
    // public static class CollisionCheckInstantBursted {
    //     [BurstCompile(FloatPrecision.High, FloatMode.Fast, OptimizeFor = OptimizeFor.Performance)]
    //     public static bool Raycast(ref CollisionCheckingJob Job, out CollisionResult Result) {
    //         Result = default;
    //         if (Job.GetClosestCollision(0, out double ClosestCollision, out int CTriangleIndex, out double3 CBary)) {
    //             double3 triangleSpeed = Job.GetCollisionData(CTriangleIndex);
    //             Result = new CollisionResult() {
    //                 ColliderIndex = 0,
    //                 MSKMIndex = Job.MSKMIndex,
    //                 SKIndex = Job.SKIndex,
    //                 SKVersion = Job.SKVersion,
    //                 MSKMVersion = Job.MSKMVersion,
    //                 TriangleIndex = CTriangleIndex,
    //                 TriangleBarycentric = CBary,
    //                 TriangleDelta = triangleSpeed,
    //                 Distance = ClosestCollision
    //             };
    //         }
    //         return false;
    //     }
    // }

    [BurstCompile(FloatPrecision.High, FloatMode.Fast, OptimizeFor = OptimizeFor.Performance)]
    public struct CollisionCheckingJob : IJobParallelFor {
        public int SKIndex;
        public int MSKMIndex;
        public float DT;
        [WriteOnly] public NativeList<CollisionResult>.ParallelWriter CollisionResult;
        [ReadOnly] public NativeList<CollisionData> CollisionDataList;
        [ReadOnly] public NativeArray<double3x2> Bounds;
        [ReadOnly] public NativeArray<double3x2> BoneBounds;
        [ReadOnly] public NativeList<short> InfluenceBoneArray;
        [ReadOnly] public NativeArray<int> UniqueBoneToTriangle;
        [ReadOnly] public NativeArray<int2> UniqueBoneToTriangleStartIndexAndSize;
        [ReadOnly] public NativeArray<int> Triangles;
        [ReadOnly] public NativeArray<double3> SkinnedPositionsDoubleLastFrame;
        [ReadOnly] public NativeArray<double3> SkinnedPositionsDouble;
        [ReadOnly] public byte SKVersion;
        [ReadOnly] public byte MSKMVersion;

        [BurstCompile]
        public void Execute(int Collider) {
            if (GetClosestCollision(Collider, out double ClosestCollision, out int CTriangleIndex, out double3 CBary)) {
                double3 triangleSpeed = GetCollisionData(CTriangleIndex);

                CollisionResult.AddNoResize(new CollisionResult() {
                    ColliderIndex = Collider,
                    MSKMIndex = MSKMIndex,
                    SKIndex = SKIndex,
                    SKVersion = SKVersion,
                    MSKMVersion = MSKMVersion,
                    TriangleIndex = CTriangleIndex,
                    TriangleBarycentric = CBary,
                    TriangleDelta = triangleSpeed,
                    Distance = ClosestCollision,
                    Hit = true
                });
            }
        }

        public double3 GetCollisionData(int CTriangleIndex) {
            double3 A = SkinnedPositionsDouble[Triangles[CTriangleIndex * 3 + 0]];
            double3 B = SkinnedPositionsDouble[Triangles[CTriangleIndex * 3 + 1]];
            double3 C = SkinnedPositionsDouble[Triangles[CTriangleIndex * 3 + 2]];
            double3 A2 = SkinnedPositionsDoubleLastFrame[Triangles[CTriangleIndex * 3 + 0]];
            double3 B2 = SkinnedPositionsDoubleLastFrame[Triangles[CTriangleIndex * 3 + 1]];
            double3 C2 = SkinnedPositionsDoubleLastFrame[Triangles[CTriangleIndex * 3 + 2]];

            double3 velA = A - A2;
            double3 velB = B - B2;
            double3 velC = C - C2;

            double3 triangleSpeed = (velA + velB + velC) / 3.0 / DT;
            return triangleSpeed;
        }

        public bool GetClosestCollision(int Collider, out double ClosestCollision, out int CTriangleIndex, out double3 CBary) {
            ClosestCollision = default;
            CTriangleIndex = default;
            CBary = default;
            CollisionData CD = CollisionDataList[Collider];
            double3 LP = CD.LastPosition;
            double3 CP = CD.CurrentPosition;
            double Width = CD.Type == ColliderType.Point ? 0 : CD.GetRadius;
            if (CD.Type == ColliderType.Capsule) {
                double3x2 C = CD.GetCapsulePoints;
                Width += math.length(C.c0 - C.c1);
            }
            if (!CollisionUtils.LineSegmentIntersectsOrInsideAABB(LP, CP, Bounds[0], Width)) return false;
// #if !DISABLE_DEBUG_LINES
//             Debug.DrawLine((float3)CD.LastPosition, (float3)CD.CurrentPosition, Color.blue);
// #endif
            ClosestCollision = double.PositiveInfinity;
            CTriangleIndex = -1;
            CBary = default;
            int2 SS;
            foreach (short _B in InfluenceBoneArray) {
                switch (CD.Type) {
                    case ColliderType.Point: //Test Line triangle collisions 3 times for multiple circunstances
                        if (!CollisionUtils.LineSegmentIntersectsOrInsideAABB(LP, CP, BoneBounds[_B])) continue;
                        SS = UniqueBoneToTriangleStartIndexAndSize[_B];
                        for (int tt = 0; tt < SS.y; tt++) {
                            int T = UniqueBoneToTriangle[SS.x + tt];
                            ClosestCollision = TriangleLineSegmentTest(T, LP, CP, ClosestCollision, ref CTriangleIndex, ref CBary);
                        }
                        break;
                    case ColliderType.Sphere: //Test Spherecast triangle collisions 3 times for multiple circunstances
                        if (!CollisionUtils.LineSegmentIntersectsOrInsideAABB(LP, CP, BoneBounds[_B], Width)) continue;
                        SS = UniqueBoneToTriangleStartIndexAndSize[_B];
                        for (int tt = 0; tt < SS.y; tt++) {
                            int T = UniqueBoneToTriangle[SS.x + tt];
                            ClosestCollision = TriangleSphereCastTest(T, LP, CP, Width, ClosestCollision, ref CTriangleIndex, ref CBary);
                        }
                        break;
                    case ColliderType.Capsule: //Test Spherecast triangle collisions for each capsule sphere 3 times for multiple circunstances
                        double3x2 C = CD.GetCapsulePoints;
                        double3x2 LC = CD.GetLastCapsulePoints;
                        LP = C.c0;
                        CP = LC.c0;
                        if (CollisionUtils.LineSegmentIntersectsOrInsideAABB(LP, CP, BoneBounds[_B], CD.GetRadius)) {
                            SS = UniqueBoneToTriangleStartIndexAndSize[_B];
                            for (int tt = 0; tt < SS.y; tt++) {
                                int T = UniqueBoneToTriangle[SS.x + tt];
                                ClosestCollision = TriangleSphereCastTest(T, LP, CP, CD.GetRadius, ClosestCollision, ref CTriangleIndex, ref CBary);
                            }
                        }
                        LP = C.c1;
                        CP = LC.c1;
                        if (CollisionUtils.LineSegmentIntersectsOrInsideAABB(LP, CP, BoneBounds[_B], CD.GetRadius)) {
                            SS = UniqueBoneToTriangleStartIndexAndSize[_B];
                            for (int tt = 0; tt < SS.y; tt++) {
                                int T = UniqueBoneToTriangle[SS.x + tt];
                                ClosestCollision = TriangleSphereCastTest(T, LP, CP, CD.GetRadius, ClosestCollision, ref CTriangleIndex, ref CBary);
                            }
                        }
                        break;
                }
            }
            return CTriangleIndex != -1;
        }

        //Point triangle test
        private double TriangleLineSegmentTest(int T, double3 LP, double3 CP, double ClosestCollision, ref int CTriangleIndex, ref double3 CBary) {
            double3 A = SkinnedPositionsDouble[Triangles[T * 3 + 0]];
            double3 B = SkinnedPositionsDouble[Triangles[T * 3 + 1]];
            double3 C = SkinnedPositionsDouble[Triangles[T * 3 + 2]];

            double3 A2 = SkinnedPositionsDoubleLastFrame[Triangles[T * 3 + 0]];
            double3 B2 = SkinnedPositionsDoubleLastFrame[Triangles[T * 3 + 1]];
            double3 C2 = SkinnedPositionsDoubleLastFrame[Triangles[T * 3 + 2]];

            double3x2 bounds = new double3x2(
                math.min(math.min(A, B), C),
                math.max(math.max(A, B), C)
            );

            double3x2 bounds2 = new double3x2(
                math.min(math.min(A2, B2), C2),
                math.max(math.max(A2, B2), C2)
            );

            double3x2 bounds3 = new double3x2(
                math.min(bounds.c0, bounds2.c0),
                math.max(bounds.c1, bounds2.c1)
            );

            if (!CollisionUtils.LineSegmentIntersectsOrInsideAABB(LP, CP, bounds3, 0, ClosestCollision)) {
                return ClosestCollision;
            }

            bool earlyOut1 = SweptTriangleCollisions.EarlyOut(A, B, C, LP, CP) || !CollisionUtils.LineSegmentIntersectsOrInsideAABB(LP, CP, bounds);
            bool HitEither = false;
            if (!earlyOut1) { //Ray from past position to current against current skinned frame
                if (SweptTriangleCollisions.TryLineSegmentTriangleCollision(LP, CP, A, B, C, out double3 Bary, out double CT)) {
                    if (CT < ClosestCollision) {
                        ClosestCollision = CT;
                        CTriangleIndex = T;
                        CBary = Bary;
#if !DISABLE_DEBUG_LINES
                        Debug.DrawLine((float3)(A + (float3)Vector3.up * 0.00001f), (float3)B, Color.green);
                        Debug.DrawLine((float3)(B + (float3)Vector3.up * 0.00001f), (float3)C, Color.green);
                        Debug.DrawLine((float3)(C + (float3)Vector3.up * 0.00001f), (float3)A, Color.green);
#endif
                    }
                    HitEither = true;
                }
#if !DISABLE_DEBUG_LINES
                else {
                    Debug.DrawLine((float3)A, (float3)B, Color.red);
                    Debug.DrawLine((float3)B, (float3)C, Color.red);
                    Debug.DrawLine((float3)C, (float3)A, Color.red);
                }
#endif
            }

            bounds = new double3x2(A2, A2);
            bounds.c0 = math.min(bounds.c0, B2);
            bounds.c1 = math.max(bounds.c1, B2);
            bounds.c0 = math.min(bounds.c0, C2);
            bounds.c1 = math.max(bounds.c1, C2);
            bool earlyOut2 = SweptTriangleCollisions.EarlyOut(A2, B2, C2, LP, CP) || !CollisionUtils.LineSegmentIntersectsOrInsideAABB(LP, CP, bounds);
            if (!earlyOut2) { //Ray from past position to current against previous skinned frame
                if (SweptTriangleCollisions.TryLineSegmentTriangleCollision(LP, CP, A2, B2, C2, out double3 Bary, out double CT)) {
                    if (CT < ClosestCollision) {
                        ClosestCollision = CT;
                        CTriangleIndex = T;
                        CBary = Bary;
#if !DISABLE_DEBUG_LINES
                        Debug.DrawLine((float3)(A + (float3)Vector3.up * 0.00002f), (float3)B, Color.yellow);
                        Debug.DrawLine((float3)(B + (float3)Vector3.up * 0.00002f), (float3)C, Color.yellow);
                        Debug.DrawLine((float3)(C + (float3)Vector3.up * 0.00002f), (float3)A, Color.yellow);
#endif
                    }
                    HitEither = true;
                }
            }
            if (!(earlyOut1 && earlyOut2) && !HitEither) {
                double3 velA = A - A2;
                double3 velB = B - B2;
                double3 velC = C - C2;

                double3 triangleSpeed = (velA + velB + velC) / 3.0;
                //Ray from (Current position + triangle movement) to current against current skinned frame
                if (SweptTriangleCollisions.TryLineSegmentTriangleCollision(CP + triangleSpeed, CP, A, B, C, out double3 Bary, out double CT)) {
                    Debug.DrawLine((float3)CP, (float3)(CP + triangleSpeed), Color.magenta);
                    if (CT < ClosestCollision) {
                        ClosestCollision = CT;
                        CTriangleIndex = T;
                        CBary = Bary;
#if !DISABLE_DEBUG_LINES
                        Debug.DrawLine((float3)(A + (float3)Vector3.up * 0.00003f), (float3)B, Color.cyan);
                        Debug.DrawLine((float3)(B + (float3)Vector3.up * 0.00003f), (float3)C, Color.cyan);
                        Debug.DrawLine((float3)(C + (float3)Vector3.up * 0.00003f), (float3)A, Color.cyan);
#endif
                    }
                }
#if !DISABLE_DEBUG_LINES
                else {
                    Debug.DrawLine((float3)A, (float3)A2, Color.purple);
                    Debug.DrawLine((float3)B, (float3)B2, Color.purple);
                    Debug.DrawLine((float3)C, (float3)C2, Color.purple);
                }
#endif
            }
            return ClosestCollision;
        }

        //sphere triangle test
        private double TriangleSphereCastTest(int T, double3 LP, double3 CP, double radius, double ClosestCollision, ref int CTriangleIndex, ref double3 CBary) {
            double3 A = SkinnedPositionsDouble[Triangles[T * 3 + 0]];
            double3 B = SkinnedPositionsDouble[Triangles[T * 3 + 1]];
            double3 C = SkinnedPositionsDouble[Triangles[T * 3 + 2]];
            bool earlyOut1 = SweptTriangleCollisions.EarlyOut(A, B, C, LP, CP, radius);
            bool HitEither = false;
            if (!earlyOut1) { //Ray from past position to current against current skinned frame
                if (SphereCastUtils.TrySphereCastToTriangleCollision(LP, CP, radius, A, B, C, out double3 Bary, out double CT)) {
                    if (CT < ClosestCollision) {
                        ClosestCollision = CT;
                        CTriangleIndex = T;
                        CBary = Bary;
                    }
                    HitEither = true;
                }
#if !DISABLE_DEBUG_LINES
                else {
                    Debug.DrawLine((float3)A, (float3)B, Color.red);
                    Debug.DrawLine((float3)B, (float3)C, Color.red);
                    Debug.DrawLine((float3)C, (float3)A, Color.red);
                }
#endif
            }
            double3 A2 = SkinnedPositionsDoubleLastFrame[Triangles[T * 3 + 0]];
            double3 B2 = SkinnedPositionsDoubleLastFrame[Triangles[T * 3 + 1]];
            double3 C2 = SkinnedPositionsDoubleLastFrame[Triangles[T * 3 + 2]];
            bool earlyOut2 = SweptTriangleCollisions.EarlyOut(A2, B2, C2, LP, CP, radius);
            if (!earlyOut2) { //Ray from past position to current against previous skinned frame
                if (SphereCastUtils.TrySphereCastToTriangleCollision(LP, CP, radius, A2, B2, C2, out double3 Bary, out double CT)) {
                    if (CT < ClosestCollision) {
                        ClosestCollision = CT;
                        CTriangleIndex = T;
                        CBary = Bary;
                    }
                    HitEither = true;
                }
            }
            if (!(earlyOut1 && earlyOut2) && !HitEither) {
                double3 velA = A - A2;
                double3 velB = B - B2;
                double3 velC = C - C2;

                double3 triangleSpeed = (velA + velB + velC) / 3.0;
                //Ray from (Current position + triangle movement) to current against current skinned frame
                if (SphereCastUtils.TrySphereCastToTriangleCollision(CP + triangleSpeed, CP, radius, A, B, C, out double3 Bary, out double CT)) {
                    Debug.DrawLine((float3)CP, (float3)(CP + triangleSpeed), Color.magenta);
                    if (CT < ClosestCollision) {
                        ClosestCollision = CT;
                        CTriangleIndex = T;
                        CBary = Bary;
                    }
                }
#if !DISABLE_DEBUG_LINES
                else {
                    Debug.DrawLine((float3)A, (float3)A2, Color.purple);
                    Debug.DrawLine((float3)B, (float3)B2, Color.purple);
                    Debug.DrawLine((float3)C, (float3)C2, Color.purple);
                }
#endif
            }
            return ClosestCollision;
        }
    }

    public static void Track(ICollidableToTrackIMPL ToTrack) {
        TrackingCollidables.Add(ToTrack);
    }

    public static void Untrack(ICollidableToTrackIMPL ToUntrack) {
        TrackingCollidables.Remove(ToUntrack);
    }

    public static void QueuedRaycast(RaycastRequest RaycastRequest) {
        Raycast.Add(RaycastRequest);
    }

    public static ManualSkinnedMesh GetMesh(int SKIndex, int MSKMIndex, byte SKVersion, byte MSKMVersion) {
        if (SKVersion != ActiveDoublePrecisionCPUSkinnersVersion) {
            throw new Exception("Index no longer valid. The list of tracked DoublePrecisionCPUSkinners has changed");
        }
        return ActiveDoublePrecisionCPUSkinners[SKIndex].GetMesh(MSKMIndex, MSKMVersion);
    }

    public static void Register(DoublePrecisionCPUSkinner DoublePrecisionCPUSkinner) {
        ActiveDoublePrecisionCPUSkinners.Add(DoublePrecisionCPUSkinner);
        ActiveDoublePrecisionCPUSkinnersVersion++;
    }

    public static void Unregister(DoublePrecisionCPUSkinner DoublePrecisionCPUSkinner) {
        ActiveDoublePrecisionCPUSkinners.Remove(DoublePrecisionCPUSkinner);
        ActiveDoublePrecisionCPUSkinnersVersion++;
    }
}