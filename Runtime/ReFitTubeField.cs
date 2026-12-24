using System;
using System.Collections.Generic;
using UnityEngine;
using Orbiters.Toolkit.Meshes;

namespace Orbiters.ReFit
{
    /// <summary>
    /// Finds the clothing's closed, approximately planar tubes (a rope around the waist, a ring collar): their faces look every way,
    /// so they are matched to the skin nearest to them and carried whole. Captured math and topology only: any thread.
    /// </summary>
    public sealed class ReFitTubeField
    {
        private const int Harmonics = 4;
        private const int Terms = 1 + 2 * Harmonics;
        /// <summary>Per welded group, whether it is part of a tube.</summary>
        public readonly bool[] groups;
        public int Count { get; private set; }

        private ReFitTubeField(int count) { groups = new bool[count]; }

        public static ReFitTubeField Build(MeshSnapshot asset, bool enabled)
        {
            var result = new ReFitTubeField(asset.GroupCount);
            if (!enabled || asset.groupAdjacency == null) return result;
            var visited = new bool[asset.GroupCount];
            var edges = new Dictionary<long, int>();
            var faces = new int[asset.GroupCount];
            for (int t = 0; t < asset.triangles.Length; t += 3)
            {
                faces[asset.groupOfVertex[asset.triangles[t]]]++;
                for (int j = 0; j < 3; j++)
                {
                    int a = asset.groupOfVertex[asset.triangles[t + j]];
                    int b = asset.groupOfVertex[asset.triangles[t + (j + 1) % 3]];
                    long key = Edge(a, b);
                    edges.TryGetValue(key, out int count);
                    edges[key] = count + 1;
                }
            }
            for (int seed = 0; seed < visited.Length; seed++)
            {
                if (visited[seed]) continue;
                var component = new List<int>();
                var queue = new Queue<int>();
                queue.Enqueue(seed); visited[seed] = true;
                bool closed = true; int edgeCount = 0, faceCount = 0;
                while (queue.Count > 0)
                {
                    int g = queue.Dequeue(); component.Add(g); faceCount += faces[g];
                    foreach (int n in asset.groupAdjacency[g])
                    {
                        if (g < n) edgeCount++;
                        if (!edges.TryGetValue(Edge(g, n), out int count) || count != 2) closed = false;
                        if (!visited[n]) { visited[n] = true; queue.Enqueue(n); }
                    }
                }
                // Require a closed genus-one component, not a sleeve, cloth shell, or small lace island.
                if (!closed || component.Count < 32 || component.Count - edgeCount + faceCount != 0) continue;
                if (!IsRing(asset, component)) continue;
                result.Count++;
                foreach (int g in component) result.groups[g] = true;
            }
            return result;
        }

        // Around an open middle, near one plane, and evenly thick about its centreline (a few harmonics around it).
        private static bool IsRing(MeshSnapshot asset, List<int> component)
        {
            int count = component.Count;
            var points = new Vector3[count]; Vector3 center = Vector3.zero;
            for (int i = 0; i < count; i++) { points[i] = asset.worldVertices[asset.groupRep[component[i]]]; center += points[i]; }
            center /= count;
            var covariance = new double[3, 3];
            foreach (var point in points)
            {
                var d = point - center;
                for (int r = 0; r < 3; r++) for (int c = 0; c < 3; c++) covariance[r, c] += (double)d[r] * d[c];
            }
            var axes = Matrix4x4.identity;
            // Symmetric Jacobi eigensolve; only three dimensions, independent of vertex count.
            for (int it = 0; it < 24; it++)
            {
                int p = 0, q = 1;
                for (int r = 0; r < 3; r++) for (int c = r + 1; c < 3; c++)
                    if (Math.Abs(covariance[r, c]) > Math.Abs(covariance[p, q])) { p = r; q = c; }
                if (Math.Abs(covariance[p, q]) < 1e-14) break;
                double angle = 0.5 * Math.Atan2(2 * covariance[p, q], covariance[q, q] - covariance[p, p]);
                double cs = Math.Cos(angle), sn = Math.Sin(angle);
                var old = (double[,])covariance.Clone();
                for (int r = 0; r < 3; r++)
                {
                    covariance[r, p] = cs * old[r, p] - sn * old[r, q];
                    covariance[r, q] = sn * old[r, p] + cs * old[r, q];
                }
                old = (double[,])covariance.Clone();
                for (int c = 0; c < 3; c++)
                {
                    covariance[p, c] = cs * old[p, c] - sn * old[q, c];
                    covariance[q, c] = sn * old[p, c] + cs * old[q, c];
                }
                var ap = axes.GetColumn(p); var aq = axes.GetColumn(q);
                axes.SetColumn(p, (float)cs * ap - (float)sn * aq);
                axes.SetColumn(q, (float)sn * ap + (float)cs * aq);
            }
            int small = 0;
            for (int i = 1; i < 3; i++) if (covariance[i, i] < covariance[small, small]) small = i;
            int x = (small + 1) % 3, y = (small + 2) % 3;
            double planar = Math.Min(covariance[x, x], covariance[y, y]);
            if (planar <= 1e-12 || covariance[small, small] > planar * 0.08) return false;
            Vector3 ax = axes.GetColumn(x), ay = axes.GetColumn(y);
            var basis = new double[count][];
            float minRadius = float.MaxValue, maxRadius = 0;
            var occupied = new bool[16];
            for (int i = 0; i < count; i++)
            {
                var d = points[i] - center;
                double angle = Math.Atan2(Vector3.Dot(d, ay), Vector3.Dot(d, ax));
                float radius = new Vector2(Vector3.Dot(d, ax), Vector3.Dot(d, ay)).magnitude;
                minRadius = Mathf.Min(minRadius, radius); maxRadius = Mathf.Max(maxRadius, radius);
                occupied[Math.Min(15, (int)((angle + Math.PI) / (2 * Math.PI) * 16))] = true;
                basis[i] = Basis(angle);
            }
            if (minRadius < maxRadius * 0.3f) return false;
            foreach (bool sector in occupied) if (!sector) return false;
            var gram = new double[Terms, Terms];
            for (int i = 0; i < count; i++) for (int r = 0; r < Terms; r++) for (int c = 0; c < Terms; c++)
                gram[r, c] += basis[i][r] * basis[i][c];
            var inverse = Invert(gram);
            if (inverse == null) return false;
            var coefficients = Fit(basis, inverse, points);
            float maxOffset = 0;
            for (int i = 0; i < count; i++) maxOffset = Mathf.Max(maxOffset, (points[i] - Evaluate(coefficients, basis[i])).magnitude);
            return maxOffset <= minRadius * 0.25f;
        }

        private static double[] Basis(double angle)
        {
            var result = new double[Terms]; result[0] = 1;
            for (int k = 1; k <= Harmonics; k++)
            {
                result[2 * k - 1] = Math.Cos(k * angle);
                result[2 * k] = Math.Sin(k * angle);
            }
            return result;
        }

        private static Vector3 Evaluate(Vector3[] coefficients, double[] basis)
        {
            Vector3 result = Vector3.zero;
            for (int k = 0; k < Terms; k++) result += coefficients[k] * (float)basis[k];
            return result;
        }

        private static Vector3[] Fit(double[][] basis, double[,] inverse, Vector3[] samples)
        {
            var rhs = new Vector3[Terms]; var result = new Vector3[Terms];
            for (int i = 0; i < samples.Length; i++) for (int k = 0; k < Terms; k++) rhs[k] += samples[i] * (float)basis[i][k];
            for (int r = 0; r < Terms; r++) for (int c = 0; c < Terms; c++) result[r] += rhs[c] * (float)inverse[r, c];
            return result;
        }

        private static double[,] Invert(double[,] input)
        {
            var a = (double[,])input.Clone(); var inverse = new double[Terms, Terms];
            for (int i = 0; i < Terms; i++) inverse[i, i] = 1;
            for (int p = 0; p < Terms; p++)
            {
                int pivot = p;
                for (int r = p + 1; r < Terms; r++) if (Math.Abs(a[r, p]) > Math.Abs(a[pivot, p])) pivot = r;
                if (Math.Abs(a[pivot, p]) < 1e-10) return null;
                for (int c = 0; c < Terms; c++)
                {
                    double v = a[p, c]; a[p, c] = a[pivot, c]; a[pivot, c] = v;
                    v = inverse[p, c]; inverse[p, c] = inverse[pivot, c]; inverse[pivot, c] = v;
                }
                double scale = a[p, p];
                for (int c = 0; c < Terms; c++) { a[p, c] /= scale; inverse[p, c] /= scale; }
                for (int r = 0; r < Terms; r++) if (r != p)
                {
                    double f = a[r, p];
                    for (int c = 0; c < Terms; c++) { a[r, c] -= f * a[p, c]; inverse[r, c] -= f * inverse[p, c]; }
                }
            }
            return inverse;
        }

        private static long Edge(int a, int b) => ((long)Math.Min(a, b) << 32) | (uint)Math.Max(a, b);
    }
}
