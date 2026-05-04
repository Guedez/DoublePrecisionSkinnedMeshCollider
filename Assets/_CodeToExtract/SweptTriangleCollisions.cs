using Unity.Burst;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

public static class SweptTriangleCollisions {
    public static bool TryLineSegmentTriangleCollision(double3 segmentStart, double3 segmentEnd,
        double3 v0, double3 v1, double3 v2,
        out double3 barycentric, out double t) {
        barycentric = double3.zero;
        t = 0.0;

        double3 edge1 = v1 - v0;
        double3 edge2 = v2 - v0;
        double3 dir = segmentEnd - segmentStart;

        double3 h = math.cross(dir, edge2);
        double det = math.dot(edge1, h);

        const double epsilon = 1e-12; // Adjustable; smaller for stricter culling of near-parallel cases

        if (det <= epsilon)
            return false; // Parallel (or near-parallel) to triangle plane

        double invDet = 1.0 / det;

        double3 s = segmentStart - v0;
        double u = math.dot(s, h) * invDet;

        if (u < 0.0 || u > 1.0)
            return false;

        double3 q = math.cross(s, edge1);
        double v = math.dot(dir, q) * invDet;

        if (v < 0.0 || u + v > 1.0)
            return false;

        t = math.dot(edge2, q) * invDet;

        if (t < 0.0 || t > 1.0)
            return false; // Intersection is outside the segment

        t *= math.length(dir);
        double w = 1.0 - u - v;
        barycentric = new double3(w, u, v);

        return true;
    }

    public static bool EarlyOut(double3 A, double3 B, double3 C, double3 P1, double3 P2, double radius = 0) {
        double3 Center = (A + B + C) / 3;
        double R = math.max(math.max(math.distance(Center, A), math.distance(Center, B)), math.distance(Center, C));
        double R2 = math.distance(P1, P2) / 2 + radius;
        if (math.distance(Center, (P1 + P2) / 2) > R + R2) return true;
        return false;
    }
}