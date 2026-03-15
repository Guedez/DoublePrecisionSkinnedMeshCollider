#define DISABLE_DEBUG_LINES

using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

public struct CollisionResult {
    public int SKIndex;
    public int MSKMIndex;
    public int TriangleIndex;
    public double3 TriangleBarycentric;
    public int ColliderIndex;
    public double3 TriangleSpeed;
    public double Distance;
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
    public bool AnyExists = false;
    public static readonly List<DoublePrecisionCPUSkinner> ActiveDoublePrecisionCPUSkinners = new List<DoublePrecisionCPUSkinner>();
    public static readonly List<ICollidableToTrack> TrackingCollidables = new List<ICollidableToTrack>();
    public static readonly List<ICollidableToTrack> LastTestCollidables = new List<ICollidableToTrack>();
    public static readonly List<RaycastRequest> Raycast = new List<RaycastRequest>();
    public static readonly List<Action<ManualSkinnedMesh, int, double3, CollisionResult>> LastTestRaycastCallbacks = new List<Action<ManualSkinnedMesh, int, double3, CollisionResult>>();
    public static CollisionResult[] RaycastCollectionList = new CollisionResult[128]; //Why only done to raycasts? Manually collecting collisions for colliders can be used to detect pinching, raycasts don't need that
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
            DoublePrecisionCPUSkinner SK = ActiveDoublePrecisionCPUSkinners[SKIndex];
            for (var MSKMIndex = 0; MSKMIndex < SK.SkinnedMeshes.Length; MSKMIndex++) {
                CollisionCheckingJob.MSKMIndex = MSKMIndex;
                ManualSkinnedMesh MSKM = SK.SkinnedMeshes[MSKMIndex];

                NativeDataHolder NH = MSKM.NativeDataHolder;

                NH.CollisionResult.Clear();
                NH.RaycastResult.Clear();

                CollisionCheckingJob.Bounds = NH.PartialBounds;
                CollisionCheckingJob.InfluenceBoneArray = MSKM.InfluenceBoneArray;
                CollisionCheckingJob.BoneBounds = NH.BoneBounds;

                CollisionCheckingJob.BoneToTriangles = NH.BoneToTriangles;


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

    public bool RaycastNow(double3 From, double3 To, out CollisionResult Result) {
        if (FixedUpdateRan) {
            CollectAndProcess();
        }
        NativeList<CollisionData> Raycast = new NativeList<CollisionData>(1, Allocator.TempJob);
        
        Raycast.Add(new CollisionData() { CurrentPosition = To, LastPosition = From, Type = ColliderType.Point });
        
        CollisionCheckingJob CollisionCheckingJob = new CollisionCheckingJob();
        CollisionCheckingJob.DT = Time.fixedDeltaTime;
        for (var SKIndex = 0; SKIndex < ActiveDoublePrecisionCPUSkinners.Count; SKIndex++) {
            CollisionCheckingJob.SKIndex = SKIndex;
            DoublePrecisionCPUSkinner SK = ActiveDoublePrecisionCPUSkinners[SKIndex];
            for (var MSKMIndex = 0; MSKMIndex < SK.SkinnedMeshes.Length; MSKMIndex++) {
                CollisionCheckingJob.MSKMIndex = MSKMIndex;
                ManualSkinnedMesh MSKM = SK.SkinnedMeshes[MSKMIndex];

                NativeDataHolder NH = MSKM.NativeDataHolder;

                NH.CollisionResult.Clear();
                NH.RaycastResult.Clear();

                CollisionCheckingJob.Bounds = NH.PartialBounds;
                CollisionCheckingJob.InfluenceBoneArray = MSKM.InfluenceBoneArray;
                CollisionCheckingJob.BoneBounds = NH.BoneBounds;

                CollisionCheckingJob.BoneToTriangles = NH.BoneToTriangles;


                CollisionCheckingJob.SkinnedPositionsDouble = NH.SkinnedPositionsDouble;
                CollisionCheckingJob.SkinnedPositionsDoubleLastFrame = NH.SkinnedPositionsDoubleLastFrame;
                CollisionCheckingJob.Triangles = NH.Triangles;

                CollisionCheckingJob.CollisionDataList = Raycast;
                CollisionCheckingJob.CollisionResult = NH.RaycastResult.AsParallelWriter();
                CollisionCheckingJob.Schedule(1, 1).Complete();
            }
        }
        Raycast.Dispose();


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

    [BurstCompile(FloatPrecision.High, FloatMode.Fast, OptimizeFor = OptimizeFor.Performance)]
    private struct CollisionCheckingJob : IJobParallelFor {
        public int SKIndex;
        public int MSKMIndex;
        public float DT;
        [WriteOnly] public NativeList<CollisionResult>.ParallelWriter CollisionResult;
        [ReadOnly] public NativeList<CollisionData> CollisionDataList;
        [ReadOnly] public NativeArray<double3x2> Bounds;
        [ReadOnly] public NativeArray<double3x2> BoneBounds;
        [ReadOnly] public NativeList<short> InfluenceBoneArray;
        [ReadOnly] public NativeParallelMultiHashMap<int, int> BoneToTriangles;
        [ReadOnly] public NativeArray<int> Triangles;
        [ReadOnly] public NativeArray<double3> SkinnedPositionsDoubleLastFrame;
        [ReadOnly] public NativeArray<double3> SkinnedPositionsDouble;

        public void Execute(int Collider) {
            CollisionData CD = CollisionDataList[Collider];
            double3 LP = CD.LastPosition;
            double3 CP = CD.CurrentPosition;
            double Width = CD.Type == ColliderType.Point ? 0 : CD.GetRadius;
            if (CD.Type == ColliderType.Capsule) {
                double3x2 C = CD.GetCapsulePoints;
                Width += math.length(C.c0 - C.c1);
            }
            if (!CollisionUtils.LineSegmentIntersectsOrInsideAABB(LP, CP, Bounds[0], Width)) return;
#if !DISABLE_DEBUG_LINES
            Debug.DrawLine((float3)CD.LastPosition, (float3)CD.CurrentPosition, Color.blue);
#endif
            double ClosestCollision = double.PositiveInfinity;
            int CTriangleIndex = -1;
            double3 CBary = default;
            foreach (short _B in InfluenceBoneArray) {
                switch (CD.Type) {
                    case ColliderType.Point: //Test Line triangle collisions 3 times for multiple circunstances
                        if (!CollisionUtils.LineSegmentIntersectsOrInsideAABB(LP, CP, BoneBounds[_B])) continue;
                        foreach (int T in BoneToTriangles.GetValuesForKey(_B)) {
                            ClosestCollision = TriangleLineSegmentTest(T, LP, CP, ClosestCollision, ref CTriangleIndex, ref CBary);
                        }
                        break;
                    case ColliderType.Sphere: //Test Spherecast triangle collisions 3 times for multiple circunstances
                        if (!CollisionUtils.LineSegmentIntersectsOrInsideAABB(LP, CP, BoneBounds[_B], Width)) continue;
                        foreach (int T in BoneToTriangles.GetValuesForKey(_B)) {
                            ClosestCollision = TriangleSphereCastTest(T, LP, CP, Width, ClosestCollision, ref CTriangleIndex, ref CBary);
                        }
                        break;
                    case ColliderType.Capsule: //Test Spherecast triangle collisions for each capsule sphere 3 times for multiple circunstances
                        double3x2 C = CD.GetCapsulePoints;
                        double3x2 LC = CD.GetLastCapsulePoints;
                        LP = C.c0;
                        CP = LC.c0;
                        if (CollisionUtils.LineSegmentIntersectsOrInsideAABB(LP, CP, BoneBounds[_B], CD.GetRadius)) {
                            foreach (int T in BoneToTriangles.GetValuesForKey(_B)) {
                                ClosestCollision = TriangleSphereCastTest(T, LP, CP, CD.GetRadius, ClosestCollision, ref CTriangleIndex, ref CBary);
                            }
                        }
                        LP = C.c1;
                        CP = LC.c1;
                        if (CollisionUtils.LineSegmentIntersectsOrInsideAABB(LP, CP, BoneBounds[_B], CD.GetRadius)) {
                            foreach (int T in BoneToTriangles.GetValuesForKey(_B)) {
                                ClosestCollision = TriangleSphereCastTest(T, LP, CP, CD.GetRadius, ClosestCollision, ref CTriangleIndex, ref CBary);
                            }
                        }
                        break;
                }
            }
            if (CTriangleIndex != -1) {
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

#if !DISABLE_DEBUG_LINES
                Debug.DrawLine((float3)A, (float3)B, Color.yellow);
                Debug.DrawLine((float3)B, (float3)C, Color.yellow);
                Debug.DrawLine((float3)C, (float3)A, Color.yellow);
                Debug.DrawLine((float3)A2, (float3)B2, Color.yellow);
                Debug.DrawLine((float3)B2, (float3)C2, Color.yellow);
                Debug.DrawLine((float3)C2, (float3)A2, Color.yellow);
#endif

                CollisionResult.AddNoResize(new CollisionResult() {
                    ColliderIndex = Collider,
                    MSKMIndex = MSKMIndex,
                    SKIndex = SKIndex,
                    TriangleIndex = CTriangleIndex,
                    TriangleBarycentric = CBary,
                    TriangleSpeed = triangleSpeed,
                    Distance = ClosestCollision
                });
            }
        }

        //Point triangle test
        private double TriangleLineSegmentTest(int T, double3 LP, double3 CP, double ClosestCollision, ref int CTriangleIndex, ref double3 CBary) {
            double3 A = SkinnedPositionsDouble[Triangles[T * 3 + 0]];
            double3 B = SkinnedPositionsDouble[Triangles[T * 3 + 1]];
            double3 C = SkinnedPositionsDouble[Triangles[T * 3 + 2]];
            bool earlyOut1 = SweptTriangleCollisions.EarlyOut(A, B, C, LP, CP);
            bool HitEither = false;
            if (!earlyOut1) { //Ray from past position to current against current skinned frame
                if (SweptTriangleCollisions.TryLineSegmentTriangleCollision(LP, CP, A, B, C, out double3 Bary, out double CT)) {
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
            bool earlyOut2 = SweptTriangleCollisions.EarlyOut(A2, B2, C2, LP, CP);
            if (!earlyOut2) { //Ray from past position to current against previous skinned frame
                if (SweptTriangleCollisions.TryLineSegmentTriangleCollision(LP, CP, A2, B2, C2, out double3 Bary, out double CT)) {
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
                if (SweptTriangleCollisions.TryLineSegmentTriangleCollision(CP + triangleSpeed, CP, A, B, C, out double3 Bary, out double CT)) {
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
}