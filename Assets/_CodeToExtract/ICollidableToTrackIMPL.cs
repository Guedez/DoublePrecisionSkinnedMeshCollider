using System;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

public sealed class ICollidableToTrackIMPL : MonoBehaviour, ICollidableToTrack {
    public bool Bounce = true;
    public bool Crawler;
    public bool Tracking;
    public CollisionData CollisionData;

    private void OnEnable() {
        CollisionCalculatorManager.TrackingCollidables.Add(this);
        Tracking = true;
    }

    private void OnDisable() {
        Untrack();
    }

    private void Untrack() {
        if (Tracking) {
            CollisionCalculatorManager.TrackingCollidables.Remove(this);
            Tracking = false;
        }
    }

    public CollisionData GetCollisionData() {
        CollisionData.PackPoint((float3)transform.position);
        return CollisionData;
    }

    private ManualSkinnedMesh SkinnedMesh;
    private CollisionResult C;
    private double ClosestCollision;

    public void PrepareToCollect() {
        SkinnedMesh = null;
        ClosestCollision = float.PositiveInfinity;
    }

    public void CollectCollision(ManualSkinnedMesh SkinnedMesh, int TriangleIndex, double3 TriangleBarycentric, CollisionResult C) {
        if (C.Distance < ClosestCollision) { //manual collection is done to enable pinching to be detected, which I don't, but it's possible to
            this.SkinnedMesh = SkinnedMesh;
            this.C = C;
            ClosestCollision = C.Distance;
        }
    }

    private double3 StickTriangleBarycentric;
    private int StickTriangleIndex;
    private ManualSkinnedMesh StickSkinnedMesh;

    private void LateUpdate() {
        if (Tracking && Crawler) {
            Vector3 directionToPrevious = (float3)(CollisionData.LastPosition - CollisionData.CurrentPosition);
            if (directionToPrevious.sqrMagnitude > 0.0001f) {
                Vector3 desiredForward = Vector3.Cross(directionToPrevious, Vector3.up);
                if (desiredForward.sqrMagnitude < 0.0001f) {
                    desiredForward = transform.right;
                }
                transform.rotation = Quaternion.LookRotation(desiredForward, directionToPrevious.normalized);
            }
        }
        if (StickSkinnedMesh != null) {
            NativeDataHolder NDH = StickSkinnedMesh.NativeDataHolder;
            double3 _A = NDH.SkinnedPositionsDouble[NDH.Triangles[StickTriangleIndex * 3 + 0]];
            double3 _B = NDH.SkinnedPositionsDouble[NDH.Triangles[StickTriangleIndex * 3 + 1]];
            double3 _C = NDH.SkinnedPositionsDouble[NDH.Triangles[StickTriangleIndex * 3 + 2]];
            float3 BaryPos = (float3)(StickTriangleBarycentric.x * _A + StickTriangleBarycentric.y * _B + StickTriangleBarycentric.z * _C);
            transform.position = BaryPos;
        }
        if (Crawler && !Tracking) {
            if (!Arm1.HasTarget || !Arm2.HasTarget || !Arm3.HasTarget) {
                DestroyIn -= Time.deltaTime;
                if (DestroyIn < 0) Destroy(gameObject);
                return;
            }
            double3 P1 = Arm1.SetWorld(out double3 N1);
            double3 P2 = Arm2.SetWorld(out double3 N2);
            double3 P3 = Arm3.SetWorld(out double3 N3);
            // Debug.DrawLine((float3)P1, (float3)(P1 + N1), Color.blue);
            // Debug.DrawLine((float3)P2, (float3)(P2 + N2), Color.blue);
            // Debug.DrawLine((float3)P3, (float3)(P3 + N3), Color.blue);
            double3 AVGN = math.normalize(N1 + N2 + N3);
            if (TryGetComponent(out OrganicSmoothMover OrganicSmoothMover)) {
                OrganicSmoothMover.enabled = true;
                OrganicSmoothMover.targetPosition = (float3)((P1 + P2 + P3) / 3 + AVGN * 2);
            }

            double3 Move = math.normalize((P1 + P2) / 2 - P3) + AVGN;
            if ((MoveTime -= Time.deltaTime) < 0) {
                MoveTime = 0.33f;

                LegTurn++;
                if (LegTurn == 3) LegTurn = 0;
                switch (LegTurn) {
                    case 0:
                        CollisionCalculatorManager.Raycast.Add(new RaycastRequest(P1 + N1 + Move, -AVGN, 4, Arm1.SetTarget));
                        break;
                    case 1:
                        CollisionCalculatorManager.Raycast.Add(new RaycastRequest(P2 + N2 + Move, -AVGN, 4, Arm2.SetTarget));
                        break;
                    case 2:
                        CollisionCalculatorManager.Raycast.Add(new RaycastRequest(P3 + N3 + Move, -AVGN, 4, Arm3.SetTarget));
                        break;
                }
            }
        }
    }

    private float DestroyIn = 1;

    private float MoveTime = 0.33f;
    private int LegTurn = 1;

    public void PerformCollisions() {
        //This handling works specifically only for point collisions
        //I don't know how to handle sphere collisions
        if (SkinnedMesh == null) return;
        int TriangleIndex = C.TriangleIndex;
        double3 TriangleBarycentric = C.TriangleBarycentric;
        NativeDataHolder NDH = SkinnedMesh.NativeDataHolder;
        double3 _A = NDH.SkinnedPositionsDouble[NDH.Triangles[TriangleIndex * 3 + 0]];
        double3 _B = NDH.SkinnedPositionsDouble[NDH.Triangles[TriangleIndex * 3 + 1]];
        double3 _C = NDH.SkinnedPositionsDouble[NDH.Triangles[TriangleIndex * 3 + 2]];
        bool Any = false;
        Transform First = null;
        bool DidBounce = false;
        if (NDH.TriangleToBones.TryGetFirstValue(TriangleIndex, out int BoneIndex, out NativeParallelMultiHashMapIterator<int> IT)) {
            First = SkinnedMesh.Original.bones[BoneIndex];
            do {
                Transform HitBone = SkinnedMesh.Original.bones[BoneIndex];
                if (!DidBounce) {
                    BounceRotation BR = HitBone.GetComponentInParent<BounceRotation>();
                    if (BR != null) {
                        DidBounce = true;
                        BR.DoBounce();
                    }
                }
                if (HitBone.TryGetComponent(out GrowOnHit GOH)) {
                    GOH.Grow();
                    Any = true;
                    break;
                }
            } while (NDH.TriangleToBones.TryGetNextValue(out BoneIndex, ref IT));
        }
        if (!Any && First != null) {
            GrowOnHit GOH = First.GetComponentInParent<GrowOnHit>();
            if (GOH != null) {
                GOH.Grow();
            }
        }
        if (Bounce) {
            if (TryGetComponent(out Rigidbody R)) {
                double3 edgeAB = _B - _A;
                double3 edgeAC = _C - _A;
                double3 normalDouble = math.cross(edgeAB, edgeAC);
                float3 normal = math.normalize((float3)normalDouble);
                float3 v_triangle = (float3)C.TriangleSpeed;
                float3 v_r = R.linearVelocity;
                float3 v_rel = v_r - v_triangle;
                float v_rel_normal = math.dot(v_rel, normal);
                float3 v_rel_normal_vec = v_rel_normal * normal;
                float3 v_rel_tangential = v_rel - v_rel_normal_vec;
                float3 v_rel_after = v_rel_tangential - v_rel_normal_vec;
                float3 v_r_after = v_triangle * math.clamp(math.dot(math.normalize(v_rel_after), math.normalize(v_triangle)), 0, 1) + v_rel_after;


                float3 BaryPos = (float3)(TriangleBarycentric.x * _A + TriangleBarycentric.y * _B + TriangleBarycentric.z * _C);
                float3 NewPosition = BaryPos + v_r_after * Time.deltaTime * 0.05f;

                // Debug.DrawLine(transform.position, BaryPos, Color.green);
                // Debug.DrawLine(transform.position, NewPosition, Color.white);
                // Debug.DrawLine(NewPosition, NewPosition + v_r_after, Color.cyan);

                CollisionData.PackPoint(NewPosition);
                CollisionData.PackPoint(NewPosition);
                transform.position = NewPosition;
                R.MovePosition(NewPosition);

                R.linearVelocity = v_r_after;
            }
        } else {
            Untrack();
            if (Crawler) {
                double3 BaryPos = (TriangleBarycentric.x * _A + TriangleBarycentric.y * _B + TriangleBarycentric.z * _C);
                double3 edgeAB = _B - _A;
                double3 edgeAC = _C - _A;
                double3 normalDouble = math.cross(edgeAB, edgeAC);
                double3 normal = math.normalize(normalDouble);

                double3 TA = BaryPos + normal - (float3)transform.forward * 2;
                double3 TB = BaryPos + normal - (float3)(-transform.forward + transform.right * 2) * .66f;
                double3 TC = BaryPos + normal - (float3)(-transform.forward - transform.right * 2) * .66f;


                // Debug.DrawLine((float3)TA, (float3)(TA - normal * 4), Color.red, 4);
                // Debug.DrawLine((float3)TB, (float3)(TB - normal * 4), Color.red, 4);
                // Debug.DrawLine((float3)TC, (float3)(TC - normal * 4), Color.red, 4);

                CollisionCalculatorManager.Raycast.Add(new RaycastRequest(TA, -normal, 4, Arm1.SetTarget));
                CollisionCalculatorManager.Raycast.Add(new RaycastRequest(TB, -normal, 4, Arm2.SetTarget));
                CollisionCalculatorManager.Raycast.Add(new RaycastRequest(TC, -normal, 4, Arm3.SetTarget));
                Destroy(GetComponent<Rigidbody>());
            } else {
                StickTriangleBarycentric = TriangleBarycentric;
                StickTriangleIndex = TriangleIndex;
                StickSkinnedMesh = SkinnedMesh;
                Destroy(GetComponent<Rigidbody>());
            }
        }
        if (TryGetComponent(out DestroyInTimeOrSoonAfterCollide CC)) {
            CC.OnCollide();
        }
    }

    public ArmTracking Arm1 = new ArmTracking();
    public ArmTracking Arm2 = new ArmTracking();
    public ArmTracking Arm3 = new ArmTracking();

    [Serializable]
    public class ArmTracking {
        public struct TriangleCoord {
            public ManualSkinnedMesh SkinnedMesh;
            public int TriangleIndex;
            public double3 TriangleBarycentric;

            public double3 GetWorldPosition(out double3 Normal) {
                NativeDataHolder NDH = SkinnedMesh.NativeDataHolder;
                double3 _A = NDH.SkinnedPositionsDouble[NDH.Triangles[TriangleIndex * 3 + 0]];
                double3 _B = NDH.SkinnedPositionsDouble[NDH.Triangles[TriangleIndex * 3 + 1]];
                double3 _C = NDH.SkinnedPositionsDouble[NDH.Triangles[TriangleIndex * 3 + 2]];

                double3 edgeAB = _B - _A;
                double3 edgeAC = _C - _A;
                double3 normalDouble = math.cross(edgeAB, edgeAC);
                Normal = math.normalize(normalDouble);

                return (TriangleBarycentric.x * _A + TriangleBarycentric.y * _B + TriangleBarycentric.z * _C);
            }
        }

        public TriangleCoord CurrentTarget;
        public TriangleCoord LastTarget;
        public Transform ArmTarget;
        private double TimeToTarget;

        public bool HasTarget => CurrentTarget.SkinnedMesh != null;
        public bool HadTarget => LastTarget.SkinnedMesh != null;

        public double3 SetWorld(out double3 Normal) {
            if (!HadTarget) {
                if (HasTarget) {
                    double3 WP = CurrentTarget.GetWorldPosition(out Normal);
                    ArmTarget.transform.position = (float3)WP;
                    return WP;
                }
            } else if (HasTarget) {
                double3 A = LastTarget.GetWorldPosition(out double3 NormalA);
                double t = 1 - ((TimeToTarget - Time.realtimeSinceStartupAsDouble) / 0.25);
                double3 B = CurrentTarget.GetWorldPosition(out double3 NormalB);
                if (t >= 1) {
                    ArmTarget.transform.position = (float3)B;
                    Normal = NormalB;
                    return B;
                }
                double3 C = (A + B + (float3)ArmTarget.up * 4) / 2;
                double oneMinusT = 1f - t;
                Normal = (NormalA + NormalB) / 2;
                double3 WP = ((oneMinusT * oneMinusT) * A + (2f * oneMinusT * t) * B + (t * t) * C);
                ArmTarget.transform.position = (float3)WP;
                return WP;
            }
            return Normal = default;
        }

        public void SetTarget(ManualSkinnedMesh SkinnedMesh, int TriangleIndex, double3 TriangleBarycentric, CollisionResult C) {
            LastTarget = CurrentTarget;
            CurrentTarget = new TriangleCoord() {
                SkinnedMesh = SkinnedMesh,
                TriangleIndex = TriangleIndex,
                TriangleBarycentric = TriangleBarycentric
            };
            TimeToTarget = Time.realtimeSinceStartupAsDouble + 0.25;
        }
    }
}