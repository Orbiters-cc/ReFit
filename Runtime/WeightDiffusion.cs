using System;
using Unity.Burst;
using UnityEngine;

namespace Orbiters.ReFit
{
    /// <summary>
    /// Evens a per-bone field out over a surface, each node over its own length: minimises Σ wᵢ (xᵢ − givenᵢ)² + xᵀLx, with L
    /// the cotangent Laplacian and wᵢ = trust · area / length². Where the given values already change slowly nothing moves;
    /// where neighbours were given unlike values the change is spread over about that length, whatever the mesh's density; a
    /// node given a value of little trust takes its surroundings'. Values stay between the given ones and their sum over the
    /// bones is kept. Read-only once built (thread safe).
    /// </summary>
    internal sealed class WeightDiffusion
    {
        // Cotangents are clamped: obtuse angles give negative ones, slivers huge ones.
        private const float MinCotangent = 1e-3f, MaxCotangent = 1000f;
        // Nodes of (almost) no area still hold on to their value: at least this share of the mean area.
        private const double MinAreaShare = 1e-3;
        private const int MaxIterations = 1000;
        // The squared residual a solve stops at, as a share of the squared right-hand side.
        private const double Tolerance = 1e-10;

        // Row i of the edges: [start[i], start[i + 1]), the node across and the edge's weight.
        private readonly int[] start, across;
        private readonly double[] edge, hold, diagonal;

        /// <param name="positions">Node positions.</param>
        /// <param name="triangles">Node triangles (indices into <paramref name="positions"/>).</param>
        /// <param name="lengths">Per node, the length its value is evened out over.</param>
        /// <param name="trust">Per node, how far its value counts (above 0).</param>
        public WeightDiffusion(Vector3[] positions, int[] triangles, float[] lengths, float[] trust)
        {
            int count = positions.Length;
            // Each triangle adds half the cotangent at each corner to the edge opposite it, in both of its nodes' rows. An edge
            // shared by two triangles stays two entries: the product adds them up.
            start = new int[count + 1];
            for (int t = 0; t < triangles.Length; t++) start[triangles[t] + 1] += 2;
            for (int i = 0; i < count; i++) start[i + 1] += start[i];
            across = new int[start[count]];
            edge = new double[start[count]];
            diagonal = new double[count];
            var area = new double[count];
            var next = new int[count];
            Array.Copy(start, next, count);
            void Add(int i, int j, double weight)
            {
                across[next[i]] = j;
                edge[next[i]++] = weight;
                diagonal[i] += weight;
            }
            for (int t = 0; t + 2 < triangles.Length; t += 3)
                for (int corner = 0; corner < 3; corner++)
                {
                    int p = triangles[t + corner], a = triangles[t + (corner + 1) % 3], b = triangles[t + (corner + 2) % 3];
                    var u = positions[a] - positions[p];
                    var v = positions[b] - positions[p];
                    float cross = Vector3.Cross(u, v).magnitude;
                    double weight = .5 * Mathf.Clamp(cross > 1e-12f ? Vector3.Dot(u, v) / cross : MaxCotangent, MinCotangent, MaxCotangent);
                    Add(a, b, weight);
                    Add(b, a, weight);
                    area[p] += cross / 6.0;
                }
            double sum = 0;
            for (int i = 0; i < count; i++) sum += area[i];
            double least = Math.Max(sum / Math.Max(1, count) * MinAreaShare, 1e-14);
            hold = new double[count];
            for (int i = 0; i < count; i++)
            {
                hold[i] = trust[i] * Math.Max(area[i], least) / ((double)lengths[i] * lengths[i]);
                diagonal[i] += hold[i];
            }
        }

        /// <summary>One bone's field, evened out in place. False when it stopped at its iteration limit (at the best it reached).</summary>
        public unsafe bool Solve(double[] values)
        {
            int count = hold.Length;
            var r = new double[count]; var z = new double[count]; var d = new double[count]; var q = new double[count];
            fixed (int* pstart = start, pacross = across)
            fixed (double* pedge = edge, phold = hold, pdiagonal = diagonal, px = values, pr = r, pz = z, pd = d, pq = q)
                return (managed
                    ? WeightDiffusionKernels.Code.Solve(count, pstart, pacross, pedge, phold, pdiagonal, px, pr, pz, pd, pq, MaxIterations, Tolerance)
                    : WeightDiffusionKernels.Solve(count, pstart, pacross, pedge, phold, pdiagonal, px, pr, pz, pd, pq, MaxIterations, Tolerance)) != 0;
        }

        /// <summary>Tests comparing the two ways to the solve: run by Mono instead of the Burst entry.</summary>
        internal static bool managed;

        /// <summary>The entry once, over no node, on this thread (see <see cref="ReFitRegistrationLoops.WarmUp"/>).</summary>
        public static unsafe void WarmUp() => WeightDiffusionKernels.Solve(0, null, null, null, null, null, null, null, null, null, null, 0, 0);
    }

    /// <summary>
    /// The diffusion's solve, written once and reached through Burst or Mono with the same bits: doubles only, Strict, in a
    /// fixed order (see <see cref="ReFitRegistrationKernels"/>).
    /// </summary>
    [BurstCompile]
    internal static unsafe class WeightDiffusionKernels
    {
        [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.Standard, CompileSynchronously = true)]
        public static int Solve(int count, int* start, int* across, double* edge, double* hold, double* diagonal,
            double* x, double* r, double* z, double* d, double* q, int maxIterations, double tolerance) =>
            Code.Solve(count, start, across, edge, hold, diagonal, x, r, z, d, q, maxIterations, tolerance);

        internal static class Code
        {
            /// <summary>Conjugate gradients with a diagonal preconditioner, from the given values (in x) to the answer; 1 when converged.</summary>
            public static int Solve(int count, int* start, int* across, double* edge, double* hold, double* diagonal,
                double* x, double* r, double* z, double* d, double* q, int maxIterations, double tolerance)
            {
                double norm = 0, residual = 0, rz = 0;
                for (int i = 0; i < count; i++)
                {
                    // hold·given − (hold + L)·given: what the edges pull.
                    double pull = 0, held = hold[i] * x[i];
                    for (int e = start[i]; e < start[i + 1]; e++) pull += edge[e] * (x[across[e]] - x[i]);
                    r[i] = pull;
                    z[i] = pull / diagonal[i];
                    d[i] = z[i];
                    norm += held * held;
                    residual += pull * pull;
                    rz += pull * z[i];
                }
                double limit = norm * tolerance;
                for (int iteration = 0; iteration < maxIterations && residual > limit; iteration++)
                {
                    double dq = 0;
                    for (int i = 0; i < count; i++)
                    {
                        double sum = diagonal[i] * d[i];
                        for (int e = start[i]; e < start[i + 1]; e++) sum -= edge[e] * d[across[e]];
                        q[i] = sum;
                        dq += d[i] * sum;
                    }
                    // Exactly converged (no direction left), or lost to rounding.
                    if (dq <= 0) return rz <= 0 ? 1 : 0;
                    double alpha = rz / dq, next = 0;
                    residual = 0;
                    for (int i = 0; i < count; i++)
                    {
                        x[i] += alpha * d[i];
                        r[i] -= alpha * q[i];
                        residual += r[i] * r[i];
                        z[i] = r[i] / diagonal[i];
                        next += r[i] * z[i];
                    }
                    double beta = next / rz;
                    rz = next;
                    for (int i = 0; i < count; i++) d[i] = z[i] + beta * d[i];
                }
                return residual <= limit ? 1 : 0;
            }
        }
    }
}
