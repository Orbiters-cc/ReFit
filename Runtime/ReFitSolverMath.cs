using System;
using UnityEngine;

namespace Orbiters.ReFit
{
    /// <summary>
    /// Arithmetic for the cloth kernels, with the rounding points of the editor's Mono implementation.
    /// Mono evaluates a scalar expression in double and rounds at float arguments, returns and stores.
    /// Burst's Strict mode prevents reassociation but would still round every float operation. Even one
    /// changed cross product can choose another contact after repeated relaxation. The BVH walks themselves
    /// retain Toolkit's float arithmetic, including their facing tests.
    /// </summary>
    internal static class ReFitSolverMath
    {
        private static double Sum(Vector3 a, Vector3 b) =>
            (double)a.x * b.x + (double)a.y * b.y + (double)a.z * b.z;

        public static float Dot(Vector3 a, Vector3 b) => (float)Sum(a, b);

        public static Vector3 Cross(Vector3 a, Vector3 b) => new Vector3(
            (float)((double)a.y * b.z - (double)a.z * b.y),
            (float)((double)a.z * b.x - (double)a.x * b.z),
            (float)((double)a.x * b.y - (double)a.y * b.x));

        // Vector3.magnitude calls Math.Sqrt(double). MeshSnapshot.Unit passes a float to Mathf.Sqrt.
        public static float Length(Vector3 a) => (float)Math.Sqrt(Sum(a, a));

        public static Vector3 Unit(Vector3 a)
        {
            float length = Mathf.Sqrt(Dot(a, a));
            return length > 1e-12f ? a / length : Vector3.zero;
        }

        public static Vector3 Normalized(Vector3 a)
        {
            float length = Length(a);
            return length > 1e-5f ? a / length : Vector3.zero;
        }
    }
}
