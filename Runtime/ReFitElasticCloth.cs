using System;
using System.Collections.Generic;
using Unity.Burst;
using Orbiters.Toolkit.Meshes;
using UnityEngine;
using Unity.Mathematics;

namespace Orbiters.ReFit
{
    /// <summary>
    /// The clothing as one elastic surface: its welded groups' displacement from the clothing as authored, bent and stretched
    /// as little as its wishes allow. Minimises, over the displacement u of the groups,
    /// <code>
    /// reach^4 |M^-1/2 L u|² + (tension reach)² u.L u          (authored wrinkles kept: only the displacement is smoothed)
    /// + sum M a |u - wish|²                          (each group's own wish, the motion of the skin under it, by its trust a)
    /// + sum tie |u_g - u(host)|²                     (a button, a lining, a belt: moves as the fabric it lies on)
    /// + sum w (n.u(point) - amount)²                 (contacts: a point of the fabric to be held out along n)
    /// </code>
    /// with L the cotangent Laplacian of the authored clothing and M its area per group. A contact moves the fabric around it
    /// over a length of about reach, with no crease at its edge, so a lone sunk vertex takes its neighbours along instead of
    /// standing out as a spike. All but the contacts is fixed: the shapes of a refit are solved with the same system.
    /// </summary>
    internal sealed class ReFitElasticCloth
    {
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
        private readonly double stretch;

        /// <param name="trust">Per group, how much its wish counts (1: fully).</param>
        /// <param name="reach">The reach of a push over the fabric (metres).</param>
        /// <param name="tension">How far stretching counts beside bending, as a share of the reach: a tilt is not carried on past a few reaches.</param>
        public ReFitElasticCloth(Vector3[] positions, int[] triangles, IReadOnlyList<int>[] adjacency, float[] trust, List<Tie> ties, double reach, double tension = 1)
        {
            stretch = tension * reach * (tension * reach);
            double bend = reach * reach * reach * reach;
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
                work = new double[wish.Length * ReFitElasticKernels.WorkPerGroup];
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
                    stretch = stretch,
                };
                return MeshBvh.QueriesCompiled && ReFitElasticKernels.WarmUp()
                    ? ReFitElasticKernels.SolveCompiled(&system, u, m, pwork, most, tolerance)
                    : ReFitElasticKernels.Solve(&system, u, m, pwork, most, tolerance);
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

        /// <summary>The compiled entry once, over no group, on this thread (see <see cref="ReFitRegistrationLoops.WarmUp"/>).</summary>
        public static bool WarmUp() => ReFitBurst.Entries.Ready(Compile);

        private static void Compile()
        {
            var none = new Terms();
            SolveCompiled(&none, null, null, null, 0, 0);
        }

        [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.Standard, CompileSynchronously = true)]
        public static int SolveCompiled(Terms* s, double* u, double* wish, double* work, int most, double tolerance) =>
            Solve(s, u, wish, work, most, tolerance);

        /// <summary>Doubles of room <see cref="Solve"/> needs per group: seven vectors, and the three columns of its block.</summary>
        public const int WorkPerGroup = 4 * (7 + 3);

        /// <summary>
        /// Conjugate gradients preconditioned by each group's own 3x3 block (its contacts tie its axes), from u.
        /// </summary>
        public static int Solve(Terms* s, double* u, double* wish, double* work, int most, double tolerance)
        {
            // Four doubles per group, the last always 0: a whole register at a time.
            int n = s->count;
            double4* r = (double4*)work, z = r + n, p = z + n, q = p + n, b = q + n, l = b + n, x = l + n, inverse = x + n;
            for (int g = 0; g < n; g++)
            {
                b[g] = s->trust[g] * new double4(wish[3 * g], wish[3 * g + 1], wish[3 * g + 2], 0);
                x[g] = new double4(u[3 * g], u[3 * g + 1], u[3 * g + 2], 0);
                double d = s->diagonal[g];
                inverse[3 * g] = new double4(d, 0, 0, 0);
                inverse[3 * g + 1] = new double4(0, d, 0, 0);
                inverse[3 * g + 2] = new double4(0, 0, d, 0);
            }
            for (int i = 0; i < s->contactCount; i++)
            {
                var c = s->contacts[i];
                double push = (double)c.weight * c.amount;
                var normal = new double4(c.normal.x, c.normal.y, c.normal.z, 0);
                for (int k = 0; k < 3; k++)
                {
                    int g = k == 0 ? c.a : k == 1 ? c.b : c.c;
                    double w = k == 0 ? c.bary.x : k == 1 ? c.bary.y : c.bary.z;
                    if (w == 0) continue;
                    b[g] += push * w * normal;
                    var across = c.weight * w * w * normal;
                    inverse[3 * g] += across * normal.x;
                    inverse[3 * g + 1] += across * normal.y;
                    inverse[3 * g + 2] += across * normal.z;
                }
            }
            for (int g = 0; g < n; g++) Invert(inverse + 3 * g);

            Multiply(s, x, q, l);
            double4 scales = default, products = default;
            for (int g = 0; g < n; g++)
            {
                r[g] = b[g] - q[g];
                scales += b[g] * Apply(inverse + 3 * g, b[g]);
                p[g] = z[g] = Apply(inverse + 3 * g, r[g]);
                products += r[g] * z[g];
            }
            double enough = tolerance * tolerance * math.csum(scales), rz = math.csum(products);
            int iteration = 0;
            for (; iteration < most && rz > enough; iteration++)
            {
                double pq = Multiply(s, p, q, l);
                if (!(pq > 0)) break;
                double alpha = rz / pq;
                products = default;
                for (int g = 0; g < n; g++)
                {
                    x[g] += alpha * p[g];
                    r[g] -= alpha * q[g];
                    z[g] = Apply(inverse + 3 * g, r[g]);
                    products += r[g] * z[g];
                }
                double after = math.csum(products), beta = after / rz;
                rz = after;
                for (int g = 0; g < n; g++) p[g] = z[g] + beta * p[g];
            }
            for (int g = 0; g < n; g++) { u[3 * g] = x[g].x; u[3 * g + 1] = x[g].y; u[3 * g + 2] = x[g].z; }
            return iteration;
        }

        // output = A input; l: room for a vector. Returns input . output.
        private static double Multiply(Terms* s, double4* input, double4* output, double4* l)
        {
            // The diagonal terms are folded into the two passes over the neighbours.
            for (int g = 0; g < s->count; g++)
                l[g] = s->bending[g] * Laplacian(s, input, g) + s->stretch * input[g];
            for (int g = 0; g < s->count; g++)
                output[g] = Laplacian(s, l, g) + s->trust[g] * input[g];
            for (int i = 0; i < s->tieCount; i++)
            {
                var t = s->ties[i];
                double x = t.bary.x, y = t.bary.y, z = t.bary.z, w = t.strength;
                var apart = w * (input[t.group] - x * input[t.a] - y * input[t.b] - z * input[t.c]);
                output[t.group] += apart;
                output[t.a] -= apart * x; output[t.b] -= apart * y; output[t.c] -= apart * z;
            }
            for (int i = 0; i < s->contactCount; i++)
            {
                var c = s->contacts[i];
                double x = c.bary.x, y = c.bary.y, z = c.bary.z;
                var normal = new double4(c.normal.x, c.normal.y, c.normal.z, 0);
                var along = c.weight * math.csum(normal * (x * input[c.a] + y * input[c.b] + z * input[c.c])) * normal;
                output[c.a] += x * along; output[c.b] += y * along; output[c.c] += z * along;
            }
            double4 products = default;
            for (int g = 0; g < s->count; g++) products += input[g] * output[g];
            return math.csum(products);
        }

        private static double4 Laplacian(Terms* s, double4* input, int g)
        {
            double4 sum = default;
            int first = s->start[g], end = s->start[g + 1];
            for (int e = first; e < end; e++) sum += s->edge[e] * input[s->next[e]];
            return s->total[g] * input[g] - sum;
        }

        // The columns of a symmetric positive 3x3 block by those of its inverse.
        private static void Invert(double4* m)
        {
            double a = m[0].x, b = m[0].y, c = m[0].z, d = m[1].y, e = m[1].z, f = m[2].z;
            double x = d * f - e * e, y = c * e - b * f, z = b * e - c * d;
            double scale = 1 / (a * x + b * y + c * z);
            double yy = a * f - c * c, yz = b * c - a * e, zz = a * d - b * b;
            m[0] = scale * new double4(x, y, z, 0);
            m[1] = scale * new double4(y, yy, yz, 0);
            m[2] = scale * new double4(z, yz, zz, 0);
        }

        private static double4 Apply(double4* m, double4 v) => m[0] * v.x + m[1] * v.y + m[2] * v.z;
    }
}
