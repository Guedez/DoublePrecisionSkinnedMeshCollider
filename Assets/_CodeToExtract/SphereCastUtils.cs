using Unity.Mathematics;

public static class SphereCastUtils
{
    /// <summary>
    /// Performs a sphere cast (swept sphere) against a triangle using double precision.
    /// Matches Unity Physics.SphereCast behavior: does NOT report a hit if the sphere already overlaps the triangle at the start point.
    /// Returns the earliest hit along the sweep (t in (0, 1]), with barycentric coordinates (weights for A, B, C) of the contact point on the triangle
    /// and the distance the sphere center traveled until contact.
    /// </summary>
    public static bool TrySphereCastToTriangleCollision(
        double3 sphereStartPoint,
        double3 sphereEndPoint,
        double radius,
        double3 triangleA,
        double3 triangleB,
        double3 triangleC,
        out double3 barycentric,
        out double distance)
    {
        barycentric = double3.zero;
        distance = 0.0;

        double3 dir = sphereEndPoint - sphereStartPoint;
        double lenSq = math.lengthsq(dir);
        if (lenSq <= 0.0)
            return false; // no movement = no cast hit

        double r2 = radius * radius;

        // === INITIAL OVERLAP CHECK (per Unity SphereCast: ignore if overlapping/touching at start) ===
        {
            double3 v0 = triangleB - triangleA;
            double3 v1 = triangleC - triangleA;
            double3 v2 = sphereStartPoint - triangleA;

            double d00 = math.dot(v0, v0);
            double d01 = math.dot(v0, v1);
            double d11 = math.dot(v1, v1);
            double d20 = math.dot(v2, v0);
            double d21 = math.dot(v2, v1);

            double denom = d00 * d11 - d01 * d01;
            if (math.abs(denom) < 1e-12)
                return false; // degenerate triangle

            double ub = (d11 * d20 - d01 * d21) / denom; // B
            double uc = (d00 * d21 - d01 * d20) / denom; // C
            double ua = 1.0 - ub - uc; // A

            double bu = math.max(ub, 0.0);
            double bv = math.max(uc, 0.0);
            double bw = math.max(ua, 0.0);
            double sum = bu + bv + bw;
            if (sum > 0.0)
            {
                bu /= sum;
                bv /= sum;
                bw /= sum;
            }

            double3 closest = bw * triangleA + bu * triangleB + bv * triangleC;
            if (math.lengthsq(sphereStartPoint - closest) <= r2 + 1e-9)
                return false; // overlapping at start → no hit reported
        }

        // === FUTURE CONTACT ONLY (t > 0) ===
        double minT = double.PositiveInfinity;
        double3 bestBary = double3.zero;

        // Plane data for face
        double3 ab = triangleB - triangleA;
        double3 ac = triangleC - triangleA;
        double3 n = math.cross(ab, ac);
        double nLenSq = math.lengthsq(n);
        if (nLenSq < 1e-12)
            return false; // degenerate
        n = n / math.sqrt(nLenSq);
        double planeD = math.dot(n, triangleA);
        double no = math.dot(n, sphereStartPoint) - planeD;
        double nd = math.dot(n, dir);

        // Face contacts (plane offset by ±radius + bary inside triangle)
        if (math.abs(nd) > 1e-12)
        {
            double t1 = (radius - no) / nd;
            double t2 = (-radius - no) / nd;

            double2 faceTs = new double2(t1, t2);
            for (int i = 0; i < 2; i++)
            {
                double t = faceTs[i];
                if (t > 1e-10 && t <= 1.0 && t < minT)
                {
                    double3 pt = sphereStartPoint + t * dir;
                    double sd = no + t * nd;
                    double3 proj = pt - sd * n;

                    // Barycentric of projection (exact because on plane)
                    double3 v0 = triangleB - triangleA;
                    double3 v1 = triangleC - triangleA;
                    double3 v2 = proj - triangleA;
                    double d00 = math.dot(v0, v0);
                    double d01 = math.dot(v0, v1);
                    double d11 = math.dot(v1, v1);
                    double d20 = math.dot(v2, v0);
                    double d21 = math.dot(v2, v1);
                    double denom = d00 * d11 - d01 * d01;
                    if (math.abs(denom) > 1e-12)
                    {
                        double ub = (d11 * d20 - d01 * d21) / denom;
                        double uc = (d00 * d21 - d01 * d20) / denom;
                        double ua = 1.0 - ub - uc;
                        if (ub >= -1e-9 && uc >= -1e-9 && ua >= -1e-9)
                        {
                            bestBary = new double3(ua, ub, uc);
                            minT = t;
                        }
                    }
                }
            }
        }

        // Vertex A (sphere vs point)
        {
            double3 diff = sphereStartPoint - triangleA;
            double a = lenSq;
            double b = 2.0 * math.dot(diff, dir);
            double c = math.lengthsq(diff) - r2;
            double disc = b * b - 4.0 * a * c;
            if (disc >= 0.0)
            {
                double sd = math.sqrt(disc);
                double t1 = (-b + sd) / (2.0 * a);
                double t2 = (-b - sd) / (2.0 * a);
                if (t1 > 1e-10 && t1 <= 1.0 && t1 < minT)
                {
                    bestBary = new double3(1.0, 0.0, 0.0);
                    minT = t1;
                }
                if (t2 > 1e-10 && t2 <= 1.0 && t2 < minT)
                {
                    bestBary = new double3(1.0, 0.0, 0.0);
                    minT = t2;
                }
            }
        }

        // Vertex B
        {
            double3 diff = sphereStartPoint - triangleB;
            double a = lenSq;
            double b = 2.0 * math.dot(diff, dir);
            double c = math.lengthsq(diff) - r2;
            double disc = b * b - 4.0 * a * c;
            if (disc >= 0.0)
            {
                double sd = math.sqrt(disc);
                double t1 = (-b + sd) / (2.0 * a);
                double t2 = (-b - sd) / (2.0 * a);
                if (t1 > 1e-10 && t1 <= 1.0 && t1 < minT)
                {
                    bestBary = new double3(0.0, 1.0, 0.0);
                    minT = t1;
                }
                if (t2 > 1e-10 && t2 <= 1.0 && t2 < minT)
                {
                    bestBary = new double3(0.0, 1.0, 0.0);
                    minT = t2;
                }
            }
        }

        // Vertex C
        {
            double3 diff = sphereStartPoint - triangleC;
            double a = lenSq;
            double b = 2.0 * math.dot(diff, dir);
            double c = math.lengthsq(diff) - r2;
            double disc = b * b - 4.0 * a * c;
            if (disc >= 0.0)
            {
                double sd = math.sqrt(disc);
                double t1 = (-b + sd) / (2.0 * a);
                double t2 = (-b - sd) / (2.0 * a);
                if (t1 > 1e-10 && t1 <= 1.0 && t1 < minT)
                {
                    bestBary = new double3(0.0, 0.0, 1.0);
                    minT = t1;
                }
                if (t2 > 1e-10 && t2 <= 1.0 && t2 < minT)
                {
                    bestBary = new double3(0.0, 0.0, 1.0);
                    minT = t2;
                }
            }
        }

        // Edge AB (cylinder)
        {
            double3 e0 = triangleA;
            double3 eDir = triangleB - triangleA;
            double eLenSq = math.lengthsq(eDir);
            if (eLenSq > 1e-12)
            {
                double3 l0 = sphereStartPoint - e0;
                double dd = lenSq;
                double de = math.dot(dir, eDir);
                double d0e = math.dot(l0, eDir);
                double ld = math.dot(l0, dir);
                double d0d0 = math.lengthsq(l0);
                double denomE = eLenSq;

                double aa = denomE * dd - de * de;
                double bb = 2.0 * (denomE * ld - d0e * de);
                double cc = denomE * d0d0 - d0e * d0e - r2 * denomE;

                if (math.abs(aa) > 1e-12)
                {
                    double disc = bb * bb - 4.0 * aa * cc;
                    if (disc >= 0.0)
                    {
                        double sd = math.sqrt(disc);
                        double t1 = (-bb + sd) / (2.0 * aa);
                        double t2 = (-bb - sd) / (2.0 * aa);
                        double2 ts = new double2(t1, t2);
                        for (int i = 0; i < 2; i++)
                        {
                            double t = ts[i];
                            if (t > 1e-10 && t <= 1.0 && t < minT)
                            {
                                double3 pt = sphereStartPoint + t * dir;
                                double3 l = pt - e0;
                                double u = math.dot(l, eDir) / denomE;
                                if (u >= 0.0 && u <= 1.0)
                                {
                                    bestBary = new double3(1.0 - u, u, 0.0);
                                    minT = t;
                                }
                            }
                        }
                    }
                }
                else if (math.abs(bb) > 1e-12) // linear case (parallel motion)
                {
                    double t = -cc / bb;
                    if (t > 1e-10 && t <= 1.0 && t < minT)
                    {
                        double3 pt = sphereStartPoint + t * dir;
                        double3 l = pt - e0;
                        double u = math.dot(l, eDir) / denomE;
                        if (u >= 0.0 && u <= 1.0)
                        {
                            bestBary = new double3(1.0 - u, u, 0.0);
                            minT = t;
                        }
                    }
                }
            }
        }

        // Edge BC
        {
            double3 e0 = triangleB;
            double3 eDir = triangleC - triangleB;
            double eLenSq = math.lengthsq(eDir);
            if (eLenSq > 1e-12)
            {
                double3 l0 = sphereStartPoint - e0;
                double dd = lenSq;
                double de = math.dot(dir, eDir);
                double d0e = math.dot(l0, eDir);
                double ld = math.dot(l0, dir);
                double d0d0 = math.lengthsq(l0);
                double denomE = eLenSq;

                double aa = denomE * dd - de * de;
                double bb = 2.0 * (denomE * ld - d0e * de);
                double cc = denomE * d0d0 - d0e * d0e - r2 * denomE;

                if (math.abs(aa) > 1e-12)
                {
                    double disc = bb * bb - 4.0 * aa * cc;
                    if (disc >= 0.0)
                    {
                        double sd = math.sqrt(disc);
                        double t1 = (-bb + sd) / (2.0 * aa);
                        double t2 = (-bb - sd) / (2.0 * aa);
                        double2 ts = new double2(t1, t2);
                        for (int i = 0; i < 2; i++)
                        {
                            double t = ts[i];
                            if (t > 1e-10 && t <= 1.0 && t < minT)
                            {
                                double3 pt = sphereStartPoint + t * dir;
                                double3 l = pt - e0;
                                double u = math.dot(l, eDir) / denomE;
                                if (u >= 0.0 && u <= 1.0)
                                {
                                    bestBary = new double3(0.0, 1.0 - u, u);
                                    minT = t;
                                }
                            }
                        }
                    }
                }
                else if (math.abs(bb) > 1e-12)
                {
                    double t = -cc / bb;
                    if (t > 1e-10 && t <= 1.0 && t < minT)
                    {
                        double3 pt = sphereStartPoint + t * dir;
                        double3 l = pt - e0;
                        double u = math.dot(l, eDir) / denomE;
                        if (u >= 0.0 && u <= 1.0)
                        {
                            bestBary = new double3(0.0, 1.0 - u, u);
                            minT = t;
                        }
                    }
                }
            }
        }

        // Edge CA
        {
            double3 e0 = triangleC;
            double3 eDir = triangleA - triangleC;
            double eLenSq = math.lengthsq(eDir);
            if (eLenSq > 1e-12)
            {
                double3 l0 = sphereStartPoint - e0;
                double dd = lenSq;
                double de = math.dot(dir, eDir);
                double d0e = math.dot(l0, eDir);
                double ld = math.dot(l0, dir);
                double d0d0 = math.lengthsq(l0);
                double denomE = eLenSq;

                double aa = denomE * dd - de * de;
                double bb = 2.0 * (denomE * ld - d0e * de);
                double cc = denomE * d0d0 - d0e * d0e - r2 * denomE;

                if (math.abs(aa) > 1e-12)
                {
                    double disc = bb * bb - 4.0 * aa * cc;
                    if (disc >= 0.0)
                    {
                        double sd = math.sqrt(disc);
                        double t1 = (-bb + sd) / (2.0 * aa);
                        double t2 = (-bb - sd) / (2.0 * aa);
                        double2 ts = new double2(t1, t2);
                        for (int i = 0; i < 2; i++)
                        {
                            double t = ts[i];
                            if (t > 1e-10 && t <= 1.0 && t < minT)
                            {
                                double3 pt = sphereStartPoint + t * dir;
                                double3 l = pt - e0;
                                double u = math.dot(l, eDir) / denomE;
                                if (u >= 0.0 && u <= 1.0)
                                {
                                    bestBary = new double3(u, 0.0, 1.0 - u);
                                    minT = t;
                                }
                            }
                        }
                    }
                }
                else if (math.abs(bb) > 1e-12)
                {
                    double t = -cc / bb;
                    if (t > 1e-10 && t <= 1.0 && t < minT)
                    {
                        double3 pt = sphereStartPoint + t * dir;
                        double3 l = pt - e0;
                        double u = math.dot(l, eDir) / denomE;
                        if (u >= 0.0 && u <= 1.0)
                        {
                            bestBary = new double3(u, 0.0, 1.0 - u);
                            minT = t;
                        }
                    }
                }
            }
        }

        if (minT < double.PositiveInfinity)
        {
            barycentric = bestBary;
            distance = minT * math.sqrt(lenSq);
            return true;
        }

        return false;
    }
}