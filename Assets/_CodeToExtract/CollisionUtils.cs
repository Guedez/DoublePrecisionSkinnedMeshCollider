using Unity.Mathematics;

public static class CollisionUtils {
    public static bool LineSegmentIntersectsAABB(double3 segmentStart, double3 segmentEnd, double3x2 bounds) {
        double3 min = bounds.c0;
        double3 max = bounds.c1;

        // Direction vector
        double3 dir = segmentEnd - segmentStart;

        // To handle zero-length segments (points)
        if (math.all(dir == 0)) {
            // Point inside or on boundary?
            return math.all(segmentStart >= min) && math.all(segmentStart <= max);
        }

        // Inverse direction to avoid division by zero
        double3 invDir = math.select(1.0 / dir, double.PositiveInfinity, math.abs(dir) < 1e-15);

        // Compute t values for near and far planes per axis
        double3 t0 = (min - segmentStart) * invDir;
        double3 t1 = (max - segmentStart) * invDir;

        // Ensure t0 is the entry, t1 is the exit (swap if dir negative)
        double3 tEnter = math.min(t0, t1);
        double3 tExit = math.max(t0, t1);

        // Find the maximum entry and minimum exit across axes
        double tMin = math.cmax(tEnter);
        double tMax = math.cmin(tExit);

        // No overlap if entry > exit or if we miss the [0,1] segment range
        return tMin <= tMax && tMax >= 0.0 && tMin <= 1.0;
    }

    public static bool LineSegmentIntersectsOrInsideAABB(double3 a, double3 b, double3x2 bounds, double width = 0) {
        double3 min = bounds.c0 - (double3)width;
        double3 max = bounds.c1 + (double3)width;

        double3 center = (a + b) * 0.5;
        double3 half = math.abs(b - a) * 0.5;
        double3 boxCenter = (min + max) * 0.5;
        double3 boxHalf = (max - min) * 0.5;

        double3 diff = math.abs(center - boxCenter);

        // Quick reject if centers are too far apart
        if (math.any(diff > boxHalf + half))
            return false;

        bounds.c0 = min;
        bounds.c1 = max;
        // Full slab test for correctness
        return LineSegmentIntersectsAABB(a, b, bounds);
    }
}