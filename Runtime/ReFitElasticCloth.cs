using System;
using System.Collections.Generic;
using Unity.Burst;
using UnityEngine;

namespace Orbiters.ReFit
{
    /// <summary>
    /// The clothing as one elastic surface: its welded groups' displacement from the clothing as authored, bent and stretched
    /// as little as its wishes allow. Minimises, over the displacement u of the groups,
    /// <code>
    /// Bend^4 |M^-1/2 L u|² + Stretch² u.L u          (authored wrinkles kept: only the displacement is smoothed)
    /// + sum M a |u - wish|²                          (each group's own wish, the motion of the skin under it, by its trust a)
    /// + sum tie |u_g - u(host)|²                     (a button, a lining, a belt: moves as the fabric it lies on)
    /// + sum w (n.u(point) - amount)²                 (contacts: a point of the fabric to be held out along n)
    /// </code>
    /// with L the cotangent Laplacian of the authored clothing and M its area per group. A contact moves the fabric around it
    /// over a length of about Bend, with no crease at its edge, so a lone sunk vertex takes its neighbours along instead of
    /// standing out as a spike. All but the contacts is fixed: the shapes of a refit are solved with the same system.
    /// </summary>
    internal sealed class ReFitElasticCloth
    {
        // The reach of a push over the fabric (metres), and how far stretching counts beside bending.
        private const double Bend = .03, Stretch = .01;
        // Groups with less area than this (metres²: slivers of a bevelled seam) count as this much; cotangents within bounds.
        private const double LeastArea = 4e-6, LeastCotangent = .05, MostCotangent = 5;
        private const double TieStrength = 100;

        /// <summary>A group tied to a point of the fabric it lies on.</summary>
        public struct Tie
        {
            public int group, a, b, c;
            public Vector3 bary;
            public float strength;
        }

        /// <summary>A point of the fabric (a group, or inside a triangle of groups) to be displaced by <see cref="amount"/> along <see cref="normal"/>.</summary>
        public struct Contact
        {
            public int a, b, c;
            public Vector3 bary, normal;
            public float amount, weight;
        }

        public readonly int count;
        /// <summary>The area around each group (metres²).</summary>
        public readonly double[] area;
        private readonly int[] start, next;
        private readonly double[] edge, total, diagonal, trust, bending;
        private readonly Tie[] ties;

        /// <param name="trust">Per group, how much its wish counts (1: fully).</param>
        public ReFitElasticCloth(Vector3[] positions, int[] triangles, IReadOnlyList<int>[] adjacency, float[] trust, List<Tie> ties)
        {
            count = positions.Length;
            this.ties = ties.ToArray();
            area = new double[count];
            start = new int[count + 1];
            for (int g = 0; g < count; g++) start[g + 1] = start[g] + adjacency[g].Count;
            next = new int[start[count]];
            for (int g = 0; g < count; g++)
                for (int k = 0; k < adjacency[g].Count; k++) next[start[g] + k] = adjacency[g][k];
            edge = new double[next.Length];
            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                double twice = Vector3.Cross(positions[triangles[t + 1]] - positions[triangles[t]], positions[triangles[t + 2]] - positions[triangles[t]]).magnitude;
                for (int k = 0; k < 3; k++)
                {
                    int o = triangles[t + k], i = triangles[t + (k + 1) % 3], j = triangles[t + (k + 2) % 3];
                    area[o] += twice / 6;
                    double cotangent = twice > 1e-12 ? Vector3.Dot(positions[i] - positions[o], positions[j] - positions[o]) / twice : 0;
                    Add(i, j, cotangent * .5);
                    Add(j, i, cotangent * .5);
                }
            }
            for (int g = 0; g < count; g++) area[g] = Math.Max(area[g], LeastArea);
            total = new double[count];
            for (int g = 0; g < count; g++)
                for (int e = start[g]; e < start[g + 1]; e++)
                {
                    edge[e] = Math.Min(MostCotangent, Math.Max(LeastCotangent, edge[e]));
                    total[g] += edge[e];
                }
            double bend = Bend * Bend * Bend * Bend, stretch = Stretch * Stretch;
            this.trust = new double[count];
            diagonal = new double[count];
            bending = new double[count];
            for (int g = 0; g < count; g++)
            {
                bending[g] = bend / area[g];
                this.trust[g] = trust[g] * area[g];
                double d = this.trust[g] + stretch * total[g] + bend * total[g] * total[g] / area[g];
                for (int e = start[g]; e < start[g + 1]; e++) d += bend * edge[e] * edge[e] / area[next[e]];
                diagonal[g] = d;
            }
            for (int i = 0; i < this.ties.Length; i++)
            {
                ref var tie = ref this.ties[i];
                tie.strength *= (float)(TieStrength * area[tie.group]);
                diagonal[tie.group] += tie.strength;
                diagonal[tie.a] += tie.strength * tie.bary.x * tie.bary.x;
                diagonal[tie.b] += tie.strength * tie.bary.y * tie.bary.y;
                diagonal[tie.c] += tie.strength * tie.bary.z * tie.bary.z;
            }
        }

        private void Add(int from, int to, double weight)
        {
            for (int e = start[from]; e < start[from + 1]; e++)
                if (next[e] == to) { edge[e] += weight; return; }
        }

        // One per drape, never shared between concurrently solved shape frames.
        public sealed class Workspace
        {
            internal readonly double[] work, wishes;
            internal Contact[] held = Array.Empty<Contact>();

            public Workspace(Vector3[] wish)
            {
                work = new double[wish.Length * 24];
                wishes = new double[wish.Length * 3];
                for (int g = 0; g < wish.Length; g++)
                {
                    wishes[3 * g] = wish[g].x;
                    wishes[3 * g + 1] = wish[g].y;
                    wishes[3 * g + 2] = wish[g].z;
                }
            }
        }

        public int Solve(double[] move, Vector3[] wish, List<Contact> contacts, int most, double tolerance = 1e-5) =>
            Solve(move, new Workspace(wish), contacts, most, tolerance);

        /// <summary>Warm-start from move, solving in a fixed order on the calling thread.</summary>
        public unsafe int Solve(double[] move, Workspace scratch, List<Contact> contacts, int most, double tolerance = 1e-5)
        {
            if (move.Length != count * 3 || scratch.wishes.Length != move.Length) throw new ArgumentException("Expected one motion per group.");
            if (scratch.held.Length < contacts.Count) scratch.held = new Contact[contacts.Capacity];
            contacts.CopyTo(scratch.held);
            fixed (double* u = move, m = scratch.wishes, pwork = scratch.work, pedge = edge, ptotal = total, pbend = bending, pdiagonal = diagonal, ptrust = trust)
            fixed (int* pstart = start, pnext = next)
            fixed (Tie* pties = ties)
            fixed (Contact* pheld = scratch.held)
            {
                var system = new ReFitElasticKernels.Terms
                {
                    count = count, start = pstart, next = pnext, edge = pedge, total = ptotal, bending = pbend, diagonal = pdiagonal, trust = ptrust,
                    ties = pties, tieCount = ties.Length, contacts = pheld, contactCount = contacts.Count,
                    stretch = Stretch * Stretch,
                };
                return ReFitElasticKernels.Solve(&system, u, m, pwork, most, tolerance);
            }
        }
    }

    /// <summary>The elastic solve's loops (<see cref="ReFitElasticCloth"/>), in double precision and a fixed order.</summary>
    [BurstCompile]
    internal static unsafe class ReFitElasticKernels
    {
        public struct Terms
        {
            public int count, tieCount, contactCount;
            public int* start, next;
            public double* edge, total, bending, diagonal, trust;
            public ReFitElasticCloth.Tie* ties;
            public ReFitElasticCloth.Contact* contacts;
            public double stretch;
        }

        public delegate int SolveFn(Terms* s, double* u, double* wish, double* work, int most, double tolerance);

        /// <summary>
        /// Conjugate gradients preconditioned by each group's own 3x3 block (its contacts tie its axes), from u.
        /// <paramref name="work"/>: six vectors of 3 per group, then six values per group.
        /// </summary>
        [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.Standard, CompileSynchronously = true)]
        public static int Solve(Terms* s, double* u, double* wish, double* work, int most, double tolerance)
        {
            int n = s->count, size = 3 * n;
            double* r = work, z = work + size, p = work + 2 * size, q = work + 3 * size, b = work + 4 * size, l = work + 5 * size, inverse = work + 6 * size;
            for (int g = 0; g < n; g++)
                for (int k = 0; k < 3; k++) b[3 * g + k] = s->trust[g] * wish[3 * g + k];
            for (int g = 0; g < n; g++)
            {
                double* block = inverse + 6 * g;
                block[0] = block[3] = block[5] = s->diagonal[g];
                block[1] = block[2] = block[4] = 0;
            }
            for (int i = 0; i < s->contactCount; i++)
            {
                var c = s->contacts[i];
                double push = (double)c.weight * c.amount;
                for (int k = 0; k < 3; k++)
                {
                    int g = k == 0 ? c.a : k == 1 ? c.b : c.c;
                    double w = k == 0 ? c.bary.x : k == 1 ? c.bary.y : c.bary.z;
                    if (w == 0) continue;
                    double x = c.normal.x, y = c.normal.y, zz = c.normal.z;
                    b[3 * g] += push * w * x; b[3 * g + 1] += push * w * y; b[3 * g + 2] += push * w * zz;
                    double d = c.weight * w * w;
                    double* block = inverse + 6 * g;
                    block[0] += d * x * x; block[1] += d * x * y; block[2] += d * x * zz;
                    block[3] += d * y * y; block[4] += d * y * zz; block[5] += d * zz * zz;
                }
            }
            for (int g = 0; g < n; g++) Invert(inverse + 6 * g);

            Multiply(s, u, q, l);
            double scale = 0, rz = 0;
            for (int g = 0; g < n; g++)
            {
                int k = 3 * g;
                r[k] = b[k] - q[k]; r[k + 1] = b[k + 1] - q[k + 1]; r[k + 2] = b[k + 2] - q[k + 2];
                Apply(inverse + 6 * g, b + k, z + k);
                scale += b[k] * z[k] + b[k + 1] * z[k + 1] + b[k + 2] * z[k + 2];
                Apply(inverse + 6 * g, r + k, z + k);
                rz += r[k] * z[k] + r[k + 1] * z[k + 1] + r[k + 2] * z[k + 2];
                p[k] = z[k]; p[k + 1] = z[k + 1]; p[k + 2] = z[k + 2];
            }
            double enough = tolerance * tolerance * scale;
            int iteration = 0;
            for (; iteration < most && rz > enough; iteration++)
            {
                Multiply(s, p, q, l);
                double pq = 0;
                for (int i = 0; i < size; i++) pq += p[i] * q[i];
                if (!(pq > 0)) break;
                double alpha = rz / pq, after = 0;
                for (int g = 0; g < n; g++)
                {
                    int k = 3 * g;
                    u[k] += alpha * p[k]; u[k + 1] += alpha * p[k + 1]; u[k + 2] += alpha * p[k + 2];
                    r[k] -= alpha * q[k]; r[k + 1] -= alpha * q[k + 1]; r[k + 2] -= alpha * q[k + 2];
                    Apply(inverse + 6 * g, r + k, z + k);
                    after += r[k] * z[k] + r[k + 1] * z[k + 1] + r[k + 2] * z[k + 2];
                }
                double beta = after / rz;
                rz = after;
                for (int i = 0; i < size; i++) p[i] = z[i] + beta * p[i];
            }
            return iteration;
        }

        // output = A input; l: room for a vector.
        private static void Multiply(Terms* s, double* input, double* output, double* l)
        {
            int n = s->count;
            Laplacian(s, input, l);
            // output = L (bend M^-1 l + stretch input) + trust input
            for (int g = 0; g < n; g++)
            {
                double w = s->bending[g];
                int k = 3 * g;
                l[k] = w * l[k] + s->stretch * input[k];
                l[k + 1] = w * l[k + 1] + s->stretch * input[k + 1];
                l[k + 2] = w * l[k + 2] + s->stretch * input[k + 2];
            }
            Laplacian(s, l, output);
            for (int g = 0; g < n; g++)
            {
                int k = 3 * g;
                double a = s->trust[g];
                output[k] += a * input[k]; output[k + 1] += a * input[k + 1]; output[k + 2] += a * input[k + 2];
            }
            for (int i = 0; i < s->tieCount; i++)
            {
                var t = s->ties[i];
                double x = t.bary.x, y = t.bary.y, z = t.bary.z, w = t.strength;
                for (int k = 0; k < 3; k++)
                {
                    double apart = w * (input[3 * t.group + k] - x * input[3 * t.a + k] - y * input[3 * t.b + k] - z * input[3 * t.c + k]);
                    output[3 * t.group + k] += apart;
                    output[3 * t.a + k] -= apart * x; output[3 * t.b + k] -= apart * y; output[3 * t.c + k] -= apart * z;
                }
            }
            for (int i = 0; i < s->contactCount; i++)
            {
                var c = s->contacts[i];
                double* a = input + 3 * c.a, b = input + 3 * c.b, d = input + 3 * c.c;
                double x = c.bary.x, y = c.bary.y, z = c.bary.z;
                double along = c.weight * (c.normal.x * (x * a[0] + y * b[0] + z * d[0]) + c.normal.y * (x * a[1] + y * b[1] + z * d[1]) +
                                           c.normal.z * (x * a[2] + y * b[2] + z * d[2]));
                double nx = along * c.normal.x, ny = along * c.normal.y, nz = along * c.normal.z;
                double* oa = output + 3 * c.a, ob = output + 3 * c.b, od = output + 3 * c.c;
                oa[0] += x * nx; oa[1] += x * ny; oa[2] += x * nz;
                ob[0] += y * nx; ob[1] += y * ny; ob[2] += y * nz;
                od[0] += z * nx; od[1] += z * ny; od[2] += z * nz;
            }
        }

        private static void Laplacian(Terms* s, double* input, double* output)
        {
            for (int g = 0; g < s->count; g++)
            {
                double x = 0, y = 0, z = 0;
                for (int e = s->start[g]; e < s->start[g + 1]; e++)
                {
                    double w = s->edge[e];
                    double* o = input + 3 * s->next[e];
                    x += w * o[0]; y += w * o[1]; z += w * o[2];
                }
                double t = s->total[g];
                int k = 3 * g;
                output[k] = t * input[k] - x; output[k + 1] = t * input[k + 1] - y; output[k + 2] = t * input[k + 2] - z;
            }
        }

        // A symmetric positive 3x3 block (xx, xy, xz, yy, yz, zz) by its inverse.
        private static void Invert(double* m)
        {
            double a = m[0], b = m[1], c = m[2], d = m[3], e = m[4], f = m[5];
            double x = d * f - e * e, y = c * e - b * f, z = b * e - c * d;
            double scale = 1 / (a * x + b * y + c * z);
            m[0] = x * scale; m[1] = y * scale; m[2] = z * scale;
            m[3] = (a * f - c * c) * scale; m[4] = (b * c - a * e) * scale; m[5] = (a * d - b * b) * scale;
        }

        private static void Apply(double* m, double* v, double* into)
        {
            double x = v[0], y = v[1], z = v[2];
            into[0] = m[0] * x + m[1] * y + m[2] * z;
            into[1] = m[1] * x + m[3] * y + m[4] * z;
            into[2] = m[2] * x + m[4] * y + m[5] * z;
        }
    }
}
