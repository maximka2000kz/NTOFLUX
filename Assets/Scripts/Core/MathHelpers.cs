using UnityEngine;

namespace RadiationSim.Core
{
    public static class MathHelpers
    {
        /// <summary>
        /// Exact analytical Kay-Kajiya slab intersection between world segment [p0, p1]
        /// and an oriented bounding box (fast path without world normal computation).
        /// </summary>
        public static bool IntersectSegmentOBB(
            Vector3 p0,
            Vector3 p1,
            Vector3 boxCenter,
            Quaternion invBoxRot,
            Vector3 halfExtents,
            out float tEnter,
            out float tExit)
        {
            return IntersectSegmentOBBCore(p0, p1, boxCenter, invBoxRot, halfExtents, out tEnter, out tExit, out _, out _);
        }

        /// <summary>
        /// Exact analytical Kay-Kajiya slab intersection between world segment [p0, p1]
        /// and an oriented bounding box, also computing the world-space entry normal.
        /// </summary>
        public static bool IntersectSegmentOBB(
            Vector3 p0,
            Vector3 p1,
            Vector3 boxCenter,
            Quaternion invBoxRot,
            Quaternion boxRot,
            Vector3 halfExtents,
            out float tEnter,
            out float tExit,
            out Vector3 worldNormalEnter)
        {
            if (!IntersectSegmentOBBCore(p0, p1, boxCenter, invBoxRot, halfExtents, out tEnter, out tExit, out int hitAxis, out float hitSign))
            {
                worldNormalEnter = Vector3.zero;
                return false;
            }

            if (hitAxis >= 0)
            {
                Vector3 localNormal = Vector3.zero;
                localNormal[hitAxis] = hitSign;
                worldNormalEnter = (boxRot * localNormal).normalized;
            }
            else
            {
                worldNormalEnter = (p0 - p1).normalized;
            }
            return true;
        }

        private static bool IntersectSegmentOBBCore(
            Vector3 p0,
            Vector3 p1,
            Vector3 boxCenter,
            Quaternion invBoxRot,
            Vector3 halfExtents,
            out float tEnter,
            out float tExit,
            out int hitAxis,
            out float hitSign)
        {
            Vector3 localOrigin = invBoxRot * (p0 - boxCenter);
            Vector3 localDir = invBoxRot * (p1 - p0);

            float tMin = 0f;
            float tMax = 1f;
            hitAxis = -1;
            hitSign = 0f;

            for (int axis = 0; axis < 3; axis++)
            {
                float o = localOrigin[axis];
                float d = localDir[axis];
                float e = halfExtents[axis];

                if (Mathf.Abs(d) < 1e-7f)
                {
                    if (o < -e || o > e)
                    {
                        tEnter = 0f;
                        tExit = 0f;
                        return false;
                    }
                    continue;
                }

                float invD = 1f / d;
                float t1 = (-e - o) * invD;
                float t2 = (e - o) * invD;
                float sign = -1f;

                if (t1 > t2)
                {
                    (t1, t2) = (t2, t1);
                    sign = 1f;
                }

                if (t1 > tMin)
                {
                    tMin = t1;
                    hitAxis = axis;
                    hitSign = sign;
                }
                if (t2 < tMax) tMax = t2;

                if (tMin > tMax)
                {
                    tEnter = 0f;
                    tExit = 0f;
                    return false;
                }
            }

            tEnter = tMin;
            tExit = tMax;
            return tExit >= tEnter && tExit > 0f;
        }

        public static bool IntersectSegmentSphere(
            Vector3 p0,
            Vector3 p1,
            Vector3 center,
            float radius,
            out float tEnter,
            out float tExit)
        {
            Vector3 d = p1 - p0;
            Vector3 f = p0 - center;
            float rSq = radius * radius;
            float a = Vector3.Dot(d, d);
            if (a < 1e-9f)
            {
                tEnter = 0f;
                tExit = 1f;
                return f.sqrMagnitude <= rSq;
            }

            float b = 2f * Vector3.Dot(f, d);
            float c = Vector3.Dot(f, f) - rSq;
            float disc = b * b - 4f * a * c;
            if (disc < 0f)
            {
                tEnter = 0f;
                tExit = 0f;
                return false;
            }

            float sqrtD = Mathf.Sqrt(disc);
            float inv2A = 0.5f / a;
            float t1 = (-b - sqrtD) * inv2A;
            float t2 = (-b + sqrtD) * inv2A;

            if (t2 < 0f || t1 > 1f)
            {
                tEnter = 0f;
                tExit = 0f;
                return false;
            }

            tEnter = Mathf.Clamp01(t1);
            tExit = Mathf.Clamp01(t2);
            return tExit >= tEnter;
        }

        /// <summary>
        /// Energy-conserving Boris rotation for Lorentz force F = q * (v x B).
        /// Preserves speed |v| exactly under pure magnetic fields.
        /// </summary>
        public static Vector3 ApplyLorentzMagneticStep(Vector3 velocity, float charge, Vector3 bField, float dt)
        {
            if (Mathf.Abs(charge) < 1e-5f || bField.sqrMagnitude < 1e-10f)
                return velocity;

            Vector3 tVec = bField * (0.5f * charge * dt);
            float tSq = Vector3.Dot(tVec, tVec);
            Vector3 sVec = tVec * (2f / (1f + tSq));
            Vector3 vPrime = velocity + Vector3.Cross(velocity, tVec);
            return velocity + Vector3.Cross(vPrime, sVec);
        }

        public static Vector3 SampleUniformSphere(System.Random rng)
        {
            float z = (float)(rng.NextDouble() * 2.0 - 1.0);
            float phi = (float)(rng.NextDouble() * Mathf.PI * 2.0);
            float r = Mathf.Sqrt(Mathf.Max(0f, 1f - z * z));
            return new Vector3(r * Mathf.Cos(phi), z, r * Mathf.Sin(phi));
        }

        public static Vector3 SampleConeDirection(Vector3 forward, float halfAngleDeg, System.Random rng)
        {
            float maxRad = Mathf.Clamp(halfAngleDeg, 0.01f, 89.5f) * Mathf.Deg2Rad;
            float cosMin = Mathf.Cos(maxRad);
            float cosTheta = Mathf.Lerp(cosMin, 1f, (float)rng.NextDouble());
            float sinTheta = Mathf.Sqrt(Mathf.Max(0f, 1f - cosTheta * cosTheta));
            float phi = (float)(rng.NextDouble() * Mathf.PI * 2.0);

            Vector3 localDir = new Vector3(sinTheta * Mathf.Cos(phi), sinTheta * Mathf.Sin(phi), cosTheta);
            Quaternion align = Quaternion.FromToRotation(Vector3.forward, forward.normalized);
            return (align * localDir).normalized;
        }
    }
}
