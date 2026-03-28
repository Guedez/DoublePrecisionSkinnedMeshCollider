using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;


public sealed class DoublePrecisionCPUSkinner : MonoBehaviour {
    private byte SkinnedVersion;
    private byte LastSkinnedVersion;

    private byte SkinnedMeshesVersion;
    public SkinnedMeshRenderer[] Original_SMR;
    public ManualSkinnedMesh[] SkinnedMeshes;

    [Header("Ignores next 3 options if enabled")]
    public bool AutoTestArmature = true;

    [Header("Manual override for bone optimization")]
    public bool AllUseSameArmature = true;

    public bool AlLSameBindPose = true;
    public bool AllUseSameBones = true;

    public float MinBoneInfluence = 0.25f;

    [Header("Sets up Mesh for visualization")]
    public bool Visualizer;

    public bool ShowBounds;
    public int MeshBoundIndex = -1;
    public int BoneBoundIndex = -1;
    public bool DrawTriangles = false;
    public Transform BoneName;
    public SkinnedMeshRenderer MeshName;

    [Header("Sets up Mesh for Collider")] public bool UseUnityMeshCollider;

    static readonly ProfilerMarker Initialization = new ProfilerMarker("DoublePrecisionCPUSkinner.Initialization");
    static readonly ProfilerMarker ArmatureCheck = new ProfilerMarker("DoublePrecisionCPUSkinner.ArmatureCheck");

    private void OnEnable() {
        CollisionCalculatorManager.Register(this);
        _LastFrameVisualizer = Visualizer;
        using (Initialization.Auto()) {
            SetMeshes();
        }

        if (AutoTestArmature) {
            using (ArmatureCheck.Auto()) {
                AllUseSameArmature = true;
                AlLSameBindPose = true;
                AllUseSameBones = true;
                for (var index = 1; index < SkinnedMeshes.Length; index++) {
                    ManualSkinnedMesh A = SkinnedMeshes[0];
                    ManualSkinnedMesh B = SkinnedMeshes[index];
                    if (AlLSameBindPose) {
                        NativeArray<double4x4> ABP = A.NativeDataHolder.Bindposes;
                        NativeArray<double4x4> BBP = B.NativeDataHolder.Bindposes;
                        int ABPL = ABP.Length;
                        if (ABPL != BBP.Length) {
                            Debug.LogError(A.Original + " uses different armature from " + B.Original);
                            AllUseSameArmature = false;
                            AlLSameBindPose = false;
                            break;
                        }
                        for (int i = 0; i < ABPL; i++) {
                            if (!ABP[i].Equals(BBP[i])) {
                                Debug.LogError($"{A.Original} uses different bind poses from {B.Original} at bone : {A.Original.bones[i]}");
                                AllUseSameArmature = false;
                                AlLSameBindPose = false;
                                break;
                            }
                        }
                    }
                    if (AllUseSameBones) {
                        Transform[] AB = A.Original.bones;
                        Transform[] BB = B.Original.bones;
                        int ABL = AB.Length;
                        if (ABL != BB.Length) {
                            Debug.LogError(A.Original + " uses different bones from " + B.Original);
                            AllUseSameArmature = false;
                            AllUseSameBones = false;
                            break;
                        }
                        for (int i = 0; i < ABL; i++) {
                            if (AB[i] != BB[i]) {
                                Debug.LogError(A.Original + " uses different bones from " + B.Original);
                                AllUseSameArmature = false;
                                AllUseSameBones = false;
                                break;
                            }
                        }
                    }
                }
            }
        }

        Skin().Complete();
        foreach (ManualSkinnedMesh SkinnedMesh in SkinnedMeshes) {
            SkinnedMesh.NativeDataHolder.SkinnedPositionsDoubleLastFrame.CopyFrom(SkinnedMesh.NativeDataHolder.SkinnedPositionsDouble);
        }
    }

    private void SetMeshes() {
        Original_SMR = GetComponentsInChildren<SkinnedMeshRenderer>();
        List<ManualSkinnedMesh> LSkinnedMeshes = new List<ManualSkinnedMesh>();
        JobHandle COMB = default;
        foreach (SkinnedMeshRenderer smr in Original_SMR) {
            if (Visualizer) smr.enabled = false;
            ManualSkinnedMesh ManualSkinnedMesh = new ManualSkinnedMesh();
            COMB = JobHandle.CombineDependencies(COMB, ManualSkinnedMesh.Initialize(smr, Visualizer, UseUnityMeshCollider, MinBoneInfluence));
            LSkinnedMeshes.Add(ManualSkinnedMesh);
        }
        SkinnedMeshes = LSkinnedMeshes.ToArray();
        SkinnedMeshesVersion++;
        COMB.Complete();
        foreach (ManualSkinnedMesh SkinnedMesh in SkinnedMeshes) {
            SkinnedMesh.InfluenceBoneArray = new NativeList<short>(0, Allocator.Persistent);
            (NativeArray<int>, int) K = SkinnedMesh.NativeDataHolder.BoneToTriangles.GetUniqueKeyArray(Allocator.TempJob);
            for (int i = 0; i < K.Item2; i++) {
                SkinnedMesh.InfluenceBoneArray.Add((short)K.Item1[i]);
            }
            K.Item1.Dispose();
        }
    }

    private bool _LastFrameVisualizer;
    private bool _LastFrameUseUnityMeshCollider;

    public void FixedUpdate() {
        if (Visualizer != _LastFrameVisualizer) {
            _LastFrameVisualizer = Visualizer;
            _LastFrameUseUnityMeshCollider = UseUnityMeshCollider;
            ManualSkinnedMesh.Reinitializing = true;
            OnDisable();
            OnEnable();
            ManualSkinnedMesh.Reinitializing = false;
        }
        if (UseUnityMeshCollider != _LastFrameUseUnityMeshCollider) {
            _LastFrameVisualizer = Visualizer;
            _LastFrameUseUnityMeshCollider = UseUnityMeshCollider;
            ManualSkinnedMesh.Reinitializing = true;
            OnDisable();
            OnEnable();
            ManualSkinnedMesh.Reinitializing = false;
        }
        if (LastSkinnedVersion != SkinnedVersion) {
            LastSkinnedVersion = SkinnedVersion;
            if (Visualizer || UseUnityMeshCollider) {
                foreach (ManualSkinnedMesh ManualSkinnedMesh in SkinnedMeshes) {
                    ManualSkinnedMesh.Mesh.SetVertices(ManualSkinnedMesh.NativeDataHolder.SkinnedPositionsFloat);
                    ManualSkinnedMesh.Mesh.RecalculateNormals();
                    ManualSkinnedMesh.Mesh.RecalculateBounds();
                    ManualSkinnedMesh.Mesh.UploadMeshData(false);
                    if (UseUnityMeshCollider) {
                        //Physics.BakeMesh(ManualSkinnedMesh.Mesh.GetEntityId(), false, MeshColliderCookingOptions.UseFastMidphase);
                        //does not solve it unfortunately. Baking the mesh is extremely slow and there seems to have no solution for it
                        ManualSkinnedMesh.MeshCollider.sharedMesh = null;
                        ManualSkinnedMesh.MeshCollider.sharedMesh = ManualSkinnedMesh.Mesh;
                    }
                }
            }
            if (ShowBounds) {
                if (MeshBoundIndex >= 0 && MeshBoundIndex < SkinnedMeshes.Length) {
                    DrawMeshBound(MeshBoundIndex);
                    MeshName = SkinnedMeshes[MeshBoundIndex].Original;
                } else {
                    for (var index = 0; index < SkinnedMeshes.Length; index++) {
                        DrawMeshBound(index);
                    }
                }
            }
        }
    }

    private void DrawMeshBound(int index) {
        var ManualSkinnedMesh = SkinnedMeshes[index];
        Color hsvToRGB = Color.HSVToRGB((index / 7.777f) % 1, 0.7f, 1);
        DrawAABB(ManualSkinnedMesh.NativeDataHolder.PartialBounds[0], hsvToRGB);
        if (BoneBoundIndex >= 0 && BoneBoundIndex < ManualSkinnedMesh.InfluenceBoneArray.Length) {
            short influenceBone = ManualSkinnedMesh.InfluenceBoneArray[BoneBoundIndex];
            double3x2 boneBound = ManualSkinnedMesh.NativeDataHolder.BoneBounds[influenceBone];
            DrawAABB(boneBound, hsvToRGB);
            BoneName = ManualSkinnedMesh.Original.bones[influenceBone];
            if (DrawTriangles) {
                foreach (int T in ManualSkinnedMesh.NativeDataHolder.BoneToTriangles.GetValuesForKey(influenceBone)) {
                    NativeArray<int> TRI = ManualSkinnedMesh.NativeDataHolder.Triangles;
                    NativeArray<double3> SKIN = ManualSkinnedMesh.NativeDataHolder.SkinnedPositionsDouble;
                    float3 A = (float3)SKIN[TRI[T * 3 + 0]];
                    float3 B = (float3)SKIN[TRI[T * 3 + 1]];
                    float3 C = (float3)SKIN[TRI[T * 3 + 2]];
                    Debug.DrawLine(A, B, hsvToRGB);
                    Debug.DrawLine(B, C, hsvToRGB);
                    Debug.DrawLine(C, A, hsvToRGB);
                }
            }
        } else {
            for (var i = 0; i < ManualSkinnedMesh.InfluenceBoneArray.Length; i++) {
                short B = ManualSkinnedMesh.InfluenceBoneArray[i];
                double3x2 boneBound = ManualSkinnedMesh.NativeDataHolder.BoneBounds[B];
                DrawAABB(boneBound, hsvToRGB);
            }
        }
    }

    public JobHandle Skin() {
        SkinnedVersion++;
        foreach (ManualSkinnedMesh ManualSkinnedMesh in SkinnedMeshes) {
            NativeDataHolder NDH = ManualSkinnedMesh.NativeDataHolder;
            (NDH.SkinnedPositionsDoubleLastFrame, NDH.SkinnedPositionsDouble) = (NDH.SkinnedPositionsDouble, NDH.SkinnedPositionsDoubleLastFrame); //Decomposition swap
        }
        JobHandle COMB = default;
        if (AllUseSameArmature) {
            GetBones(SkinnedMeshes[0]);
            JobHandle Bone = ScheduleCalculateBonesJob(SkinnedMeshes[0].NativeDataHolder.BoneLocalToWorld, SkinnedMeshes[0].NativeDataHolder);
            double4x4 rootMatrixDouble = default;
            if (Visualizer || UseUnityMeshCollider) {
                Matrix4x4 rootLocalToWorld = SkinnedMeshes[0].Original.worldToLocalMatrix;
                rootMatrixDouble = new double4x4(
                    rootLocalToWorld.m00, rootLocalToWorld.m01, rootLocalToWorld.m02, rootLocalToWorld.m03,
                    rootLocalToWorld.m10, rootLocalToWorld.m11, rootLocalToWorld.m12, rootLocalToWorld.m13,
                    rootLocalToWorld.m20, rootLocalToWorld.m21, rootLocalToWorld.m22, rootLocalToWorld.m23,
                    rootLocalToWorld.m30, rootLocalToWorld.m31, rootLocalToWorld.m32, rootLocalToWorld.m33);
            }
            NativeArray<double4x4> BMD = SkinnedMeshes[0].NativeDataHolder.BoneMatricesDouble;
            foreach (ManualSkinnedMesh ManualSkinnedMesh in SkinnedMeshes) {
                COMB = JobHandle.CombineDependencies(COMB, ManualSkinnedMesh.Skin(BMD, Visualizer, UseUnityMeshCollider, MinBoneInfluence, rootMatrixDouble, Bone));
            }
        } else if (AllUseSameBones) {
            GetBones(SkinnedMeshes[0]);
            double4x4 rootMatrixDouble = default;
            foreach (ManualSkinnedMesh ManualSkinnedMesh in SkinnedMeshes) {
                if (Visualizer || UseUnityMeshCollider) {
                    Matrix4x4 rootLocalToWorld = ManualSkinnedMesh.Original.worldToLocalMatrix; // or Original.rootBone if you prefer
                    rootMatrixDouble = new double4x4(
                        rootLocalToWorld.m00, rootLocalToWorld.m01, rootLocalToWorld.m02, rootLocalToWorld.m03,
                        rootLocalToWorld.m10, rootLocalToWorld.m11, rootLocalToWorld.m12, rootLocalToWorld.m13,
                        rootLocalToWorld.m20, rootLocalToWorld.m21, rootLocalToWorld.m22, rootLocalToWorld.m23,
                        rootLocalToWorld.m30, rootLocalToWorld.m31, rootLocalToWorld.m32, rootLocalToWorld.m33);
                }
                JobHandle Bone = ScheduleCalculateBonesJob(SkinnedMeshes[0].NativeDataHolder.BoneLocalToWorld, ManualSkinnedMesh.NativeDataHolder);
                COMB = JobHandle.CombineDependencies(COMB, ManualSkinnedMesh.Skin(ManualSkinnedMesh.NativeDataHolder.BoneMatricesDouble, Visualizer, UseUnityMeshCollider, MinBoneInfluence, rootMatrixDouble, Bone));
            }
        } else {
            foreach (ManualSkinnedMesh ManualSkinnedMesh in SkinnedMeshes) {
                GetBones(ManualSkinnedMesh);
                JobHandle Bone = ScheduleCalculateBonesJob(ManualSkinnedMesh.NativeDataHolder.BoneLocalToWorld, ManualSkinnedMesh.NativeDataHolder);
                double4x4 rootMatrixDouble = default;
                if (Visualizer || UseUnityMeshCollider) {
                    Matrix4x4 rootLocalToWorld = ManualSkinnedMesh.Original.worldToLocalMatrix; // or Original.rootBone if you prefer
                    rootMatrixDouble = new double4x4(
                        rootLocalToWorld.m00, rootLocalToWorld.m01, rootLocalToWorld.m02, rootLocalToWorld.m03,
                        rootLocalToWorld.m10, rootLocalToWorld.m11, rootLocalToWorld.m12, rootLocalToWorld.m13,
                        rootLocalToWorld.m20, rootLocalToWorld.m21, rootLocalToWorld.m22, rootLocalToWorld.m23,
                        rootLocalToWorld.m30, rootLocalToWorld.m31, rootLocalToWorld.m32, rootLocalToWorld.m33);
                }
                COMB = JobHandle.CombineDependencies(COMB, ManualSkinnedMesh.Skin(ManualSkinnedMesh.NativeDataHolder.BoneMatricesDouble, Visualizer, UseUnityMeshCollider, MinBoneInfluence, rootMatrixDouble, Bone));
            }
        }
        return COMB;
    }

    private void GetBones(ManualSkinnedMesh ManualSkinnedMesh) {
        Transform[] bones = ManualSkinnedMesh.Original.bones;
        NativeArray<double4x4> nativeArray = ManualSkinnedMesh.NativeDataHolder.BoneLocalToWorld;

        int BL = bones.Length;
        for (int i = 0; i < BL; i++) {
            if (bones[i] != null) {
                Matrix4x4 localToWorld = bones[i].localToWorldMatrix;
                nativeArray[i] = new double4x4(
                    localToWorld.m00, localToWorld.m01, localToWorld.m02, localToWorld.m03,
                    localToWorld.m10, localToWorld.m11, localToWorld.m12, localToWorld.m13,
                    localToWorld.m20, localToWorld.m21, localToWorld.m22, localToWorld.m23,
                    localToWorld.m30, localToWorld.m31, localToWorld.m32, localToWorld.m33);
            } else {
                nativeArray[i] = new double4x4(
                    1, 0, 0, 0,
                    0, 1, 0, 0,
                    0, 0, 1, 0,
                    0, 0, 0, 1);
            }
        }
    }

    [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
    public struct CalculateBonesJob : IJobParallelFor {
        [ReadOnly] public NativeArray<double4x4> BoneLocalToWorld;
        [ReadOnly] public NativeArray<double4x4> Bindposes;
        public NativeArray<double4x4> BoneMatricesDouble;

        public void Execute(int i) {
            double4x4 skinMatrix = math.mul(BoneLocalToWorld[i], Bindposes[i]);
            BoneMatricesDouble[i] = skinMatrix;
        }
    }

    private JobHandle ScheduleCalculateBonesJob(NativeArray<double4x4> boneLocalToWorld, NativeDataHolder nh) {
        var job = new CalculateBonesJob {
            BoneLocalToWorld = boneLocalToWorld,
            Bindposes = nh.Bindposes,
            BoneMatricesDouble = nh.BoneMatricesDouble
        };

        // Schedule with a reasonable batch size (e.g., 32-64) for good load balancing
        return job.Schedule(boneLocalToWorld.Length, 16);
    }

    private void OnDisable() {
        CollisionCalculatorManager.Unregister(this);
        foreach (ManualSkinnedMesh ManualSkinnedMesh in SkinnedMeshes) {
            ManualSkinnedMesh.Original.enabled = true;
            ManualSkinnedMesh.Dispose();
        }
    }

    public static void DrawAABB(double3x2 bounds, Color color = default, float duration = 0f) {
        if (color == default) color = Color.white;

        // Extract min and max as double3
        double3 min = bounds.c0;
        double3 max = bounds.c1;

        // Convert to Vector3 (Debug.DrawLine uses float/Vector3)
        Vector3 vMin = new Vector3((float)min.x, (float)min.y, (float)min.z);
        Vector3 vMax = new Vector3((float)max.x, (float)max.y, (float)max.z);

        // Define the 8 corners
        Vector3[] corners = new Vector3[8] {
            new Vector3(vMin.x, vMin.y, vMin.z), // 0: bottom-front-left
            new Vector3(vMax.x, vMin.y, vMin.z), // 1: bottom-front-right
            new Vector3(vMax.x, vMin.y, vMax.z), // 2: bottom-back-right
            new Vector3(vMin.x, vMin.y, vMax.z), // 3: bottom-back-left
            new Vector3(vMin.x, vMax.y, vMin.z), // 4: top-front-left
            new Vector3(vMax.x, vMax.y, vMin.z), // 5: top-front-right
            new Vector3(vMax.x, vMax.y, vMax.z), // 6: top-back-right
            new Vector3(vMin.x, vMax.y, vMax.z) // 7: top-back-left
        };

        // Draw the 12 edges
        // Bottom face
        Debug.DrawLine(corners[0], corners[1], color, duration);
        Debug.DrawLine(corners[1], corners[2], color, duration);
        Debug.DrawLine(corners[2], corners[3], color, duration);
        Debug.DrawLine(corners[3], corners[0], color, duration);

        // Top face
        Debug.DrawLine(corners[4], corners[5], color, duration);
        Debug.DrawLine(corners[5], corners[6], color, duration);
        Debug.DrawLine(corners[6], corners[7], color, duration);
        Debug.DrawLine(corners[7], corners[4], color, duration);

        // Vertical edges
        Debug.DrawLine(corners[0], corners[4], color, duration);
        Debug.DrawLine(corners[1], corners[5], color, duration);
        Debug.DrawLine(corners[2], corners[6], color, duration);
        Debug.DrawLine(corners[3], corners[7], color, duration);
    }

    private void DrawWireSphere(Vector3 pos, float rad, Color col, float dur, int segs, int lats, int lons) {
        // 1. Three main orthogonal great circles
        DrawCircle(pos, rad, Vector3.up, Vector3.forward, col, dur, segs); // XY plane (equator if up=Y)
        DrawCircle(pos, rad, Vector3.forward, Vector3.right, col, dur, segs); // XZ plane
        DrawCircle(pos, rad, Vector3.right, Vector3.up, col, dur, segs); // YZ plane

        // 2. Additional latitude circles (parallel to XY plane)
        float latStep = Mathf.PI / (lats + 1);
        for (int i = 1; i <= lats; i++) {
            float phi = i * latStep;
            float y = rad * Mathf.Cos(phi);
            float r = rad * Mathf.Sin(phi);
            Vector3 circleCenter = pos + Vector3.up * y;
            DrawCircle(circleCenter, r, Vector3.up, Vector3.forward, col, dur, segs);
        }

        // 3. Additional longitude circles (meridians)
        float lonStep = 2f * Mathf.PI / lons;
        for (int i = 1; i < lons; i++) // Skip i=0 to avoid duplicating the YZ plane circle
        {
            float theta = i * lonStep;
            Vector3 normal = new Vector3(Mathf.Cos(theta), 0f, Mathf.Sin(theta));
            Vector3 from = new Vector3(-Mathf.Sin(theta), 0f, Mathf.Cos(theta));
            DrawCircle(pos, rad, normal, from, col, dur, segs);
        }
    }

    private void DrawCircle(Vector3 pos, float rad, Vector3 normal, Vector3 fromDir, Color col, float dur, int segs) {
        float angleStep = 360f / segs;
        Vector3 prev = pos + (Quaternion.AngleAxis(0f, normal) * fromDir) * rad;

        for (int i = 1; i <= segs; i++) {
            float angle = i * angleStep;
            Vector3 current = pos + (Quaternion.AngleAxis(angle, normal) * fromDir) * rad;
            Debug.DrawLine(prev, current, col, dur);
            prev = current;
        }
    }

    public ManualSkinnedMesh GetMesh(int MSKMIndex, byte MSKMVersion) {
        if (SkinnedMeshesVersion != MSKMVersion) {
            throw new Exception("Index no longer valid. The list of tracked SkinnedMeshes has changed");
        }
        return SkinnedMeshes[MSKMIndex];
    }

    public byte GetVersion() {
        return SkinnedMeshesVersion;
    }
}