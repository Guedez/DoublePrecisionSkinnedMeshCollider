using Unity.Mathematics;
using UnityEngine;

public enum ColliderType {
    Unitialized,
    Point,
    Sphere,
    Capsule
}

public struct CollisionData {
    public double3 LastPosition;
    public double3 CurrentPosition;
    public ColliderType Type;

    public double D1;
    public double3 D2;

    public double GetRadius => D1;
    public double3x2 GetCapsulePoints => new double3x2(CurrentPosition - D2, CurrentPosition + D2);
    public double3x2 GetLastCapsulePoints => new double3x2(LastPosition - D2, LastPosition + D2);


    public void PackPoint(double3 Position) {
        if (Type == ColliderType.Unitialized) {
            Type = ColliderType.Point;
            LastPosition = CurrentPosition = Position;
        }
        LastPosition = CurrentPosition;
        CurrentPosition = Position;
    }

    public void PackSphere(double3 Position, double Radius) {
        if (Type == ColliderType.Unitialized) {
            Type = ColliderType.Sphere;
            LastPosition = CurrentPosition = Position;
        }
        LastPosition = CurrentPosition;
        CurrentPosition = Position;
        D1 = Radius;
    }

    public void PackSphereCapsule(double3 A, double3 B, double Radius) {
        double3 Position = (A + B) / 2;
        if (Type == ColliderType.Unitialized) {
            Type = ColliderType.Sphere;
            LastPosition = CurrentPosition = Position;
        }
        LastPosition = CurrentPosition;
        CurrentPosition = Position;
        D1 = Radius;
        D2 = (Position - A);
    }
}

public interface ICollidableToTrack {
    CollisionData GetCollisionData();
    //Manually collecting collisions for colliders can be used to detect pinching
    void CollectCollision(ManualSkinnedMesh skinnedMesh, int cTriangleIndex, double3 cTriangleBarycentric, CollisionResult collisionResult);
    void PerformCollisions();
    void PrepareToCollect();
}