using System;
using System.Threading.Tasks;
using Orbiters.Toolkit.Meshes;
using Unity.Burst;
using UnityEngine;

namespace Orbiters.ReFit
{
    internal sealed partial class ReFitClothFit
    {
        // Per drape, hence also per shape. Each block writes only its own sample range.
        [BurstCompile]
        private sealed unsafe class ContactSearch
        {
            private const int Block = 128;
            public struct GapHit
            {
                public Vector3 skin, normal;
                public float gap;
                public int seed;
                public byte over;
                // Where the point was when its skin was last looked for.
                public Vector3 at;
            }

            public readonly GapHit[] hits;
            public readonly Cover[] covers;
            public readonly bool[] clear;

            /// <summary>The compiled entry once, over no point, on this thread (see <see cref="ReFitRegistrationLoops.WarmUp"/>).</summary>
            public static void WarmUp() => QueryCompiled(default, 0, 0, 0);

            public ContactSearch(int count, int candidates)
            {
                hits = new GapHit[count];
                covers = new Cover[candidates];
                clear = new bool[candidates];
            }

            private struct Batch
            {
                public BvhView body, fabric;
                public Vector3* vertices, normals, faces, position, fabricFaces, basis, wish, motion;
                public int* triangles, masks, groupTriangles, candidates;
                public float* gaps, skinGaps, off;
                public FabricPoint* points;
                public Cover* own, found;
                public GapHit* hits;
                public bool* clear;
            }

            public void Run(ReFitClothFit fit, MeshSnapshot body, MeshBvh bodyIndex, MeshBvh index, Vector3[] fabricFaces,
                Vector3[] position, Vector3[] basis, Vector3[] wish, int[] candidates, float[] gaps, float[] skinGaps, Vector3[] skinMotion)
            {
                var bodyFaces = body.KnownFaceNormals();
                if (fit.bodyMasks != null && fit.bodyMasks.Length < bodyFaces.Length)
                    throw new ArgumentException("Expected a mask for every body triangle.");
                bool compiled = MeshBvh.QueriesCompiled;
                using var skin = bodyIndex.PinScope();
                using var cloth = index.PinScope();
                fixed (Vector3* v = body.worldVertices, n = body.worldNormals, f = bodyFaces, p = position, ff = fabricFaces,
                    b = basis, w = wish, m = skinMotion)
                fixed (int* t = body.triangles, masks = fit.bodyMasks, gt = fit.groupTriangles, c = candidates)
                fixed (float* g = gaps, sg = skinGaps, o = fit.skinOff)
                fixed (FabricPoint* pts = fit.points)
                fixed (Cover* own = fit.skinCover, found = covers)
                fixed (GapHit* h = hits)
                fixed (bool* flags = clear)
                {
                    var batch = new Batch
                    {
                        body = skin.View, fabric = cloth.View, vertices = v, normals = n, faces = f,
                        position = p, fabricFaces = ff, basis = b, wish = w, motion = m,
                        triangles = t, masks = masks, groupTriangles = gt, candidates = c,
                        gaps = g, skinGaps = sg, off = o, points = pts, own = own, found = found, hits = h, clear = flags
                    };
                    // Compile on this thread first. Concurrent calls during compilation fall back to Mono.
                    if (compiled) QueryCompiled(batch, 0, 0, 0);
                    int blocks = (hits.Length + Block - 1) / Block;
                    Parallel.For(0, blocks + (covers.Length + Block - 1) / Block, j =>
                    {
                        bool forward = j < blocks;
                        int start = (forward ? j : j - blocks) * Block;
                        int end = Math.Min(start + Block, forward ? hits.Length : covers.Length);
                        if (compiled) QueryCompiled(batch, start, end, forward ? 1 : 0);
                        else Query(batch, start, end, forward ? 1 : 0);
                    });
                }
            }

            public struct Filter : ITriangleFilter
            {
                public Vector3* faces;
                public Vector3 direction;
                public float minimum;
                public int* masks;
                public int mask;
                // The Toolkit filter itself uses float arithmetic.
                public bool Accept(int triangle) => Vector3.Dot(faces[triangle], direction) >= minimum &&
                    (masks == null || mask == 0 || masks[triangle] == 0 || (mask & masks[triangle]) != 0);
            }

            [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.Standard, CompileSynchronously = true)]
            private static void QueryCompiled(in Batch batch, int start, int end, int forward) => Query(batch, start, end, forward);

            private static void Query(in Batch batch, int start, int end, int forward)
            {
                if (forward != 0)
                    for (int i = start; i < end; i++) FindSkin(batch, i);
                else
                    for (int i = start; i < end; i++) FindFabric(batch, i);
            }

            private static void FindSkin(in Batch batch, int i)
            {
                if (batch.gaps[i] == float.NegativeInfinity) return;
                ref var result = ref batch.hits[i];
                ref var point = ref batch.points[i];
                var p = batch.position[point.a] * point.bary.x + batch.position[point.b] * point.bary.y + batch.position[point.c] * point.bary.z;
                // Far from its skin when last looked at, and not moved enough since to be near it.
                if (result.over != 0 && result.gap - batch.gaps[i] - Nearby > 2.0 * ReFitSolverMath.Length(p - result.at)) return;
                result.over = 0;
                result.at = p;
                var filter = new Filter { faces = batch.faces, direction = point.outward, minimum = .2f, masks = batch.masks, mask = point.mask };
                // A seed only tightens the search radius. The full walk still resolves ties by triangle index.
                BvhKernels.ClosestPoint(batch.body, p, SunkReach, ref filter, result.seed - 1, out var hit);
                result.seed = hit.Triangle + 1;
                if (hit.Triangle < 0) return;
                int t = hit.Triangle * 3;
                var n = ReFitSolverMath.Unit(batch.normals[batch.triangles[t]] * hit.Bary.x +
                    batch.normals[batch.triangles[t + 1]] * hit.Bary.y + batch.normals[batch.triangles[t + 2]] * hit.Bary.z);
                result.skin = hit.Position;
                result.normal = n != Vector3.zero ? n : batch.faces[hit.Triangle];
                result.gap = SignedGap(p - result.skin, hit.Distance, ref result.normal, out bool over);
                if (over) result.over = 1;
            }

            private static void FindFabric(in Batch batch, int i)
            {
                int t = batch.candidates[i];
                var skin = batch.vertices[t];
                var n = batch.normals[t];
                var filter = new Filter { faces = batch.fabricFaces, direction = n, minimum = Facing };
                var own = batch.own[i];
                var expected = At(batch.basis, own);
                var slid = batch.motion[i] - At(batch.wish, own);
                var direction = ReFitSolverMath.Normalized(n);
                // The fabric over it in the round before mostly still is.
                if (batch.clear[i] && StillOver(batch, i, skin, n, direction) && Its(batch, i, batch.found[i], expected, slid)) return;
                BvhKernels.Raycast(batch.fabric, skin + n * (batch.skinGaps[i] + Nearby), direction, CoverReach, true, true, ref filter, out var hit);
                batch.clear[i] = Its(batch, i, hit, expected, slid);
                if (batch.clear[i]) return;
                BvhKernels.Raycast(batch.fabric, skin + n * (MaxClearance + Nearby), -direction, DeepReach, true, true, ref filter, out hit);
                if (!Its(batch, i, hit, expected, slid)) batch.found[i] = own;
            }

            // Whether the way out of the skin still goes through the triangle found over it, by more than its gap.
            private static bool StillOver(in Batch batch, int i, Vector3 skin, Vector3 n, Vector3 direction)
            {
                ref var over = ref batch.found[i];
                Vector3 a = batch.position[over.a] - skin, b = batch.position[over.b] - skin, c = batch.position[over.c] - skin;
                float u = ReFitSolverMath.Dot(direction, Vector3.Cross(b, c)), v = ReFitSolverMath.Dot(direction, Vector3.Cross(c, a)),
                    w = ReFitSolverMath.Dot(direction, Vector3.Cross(a, b)), sum = u + v + w;
                // Facing out, and well inside its edges.
                if (!(sum > 1e-12f) || u < sum * .001f || v < sum * .001f || w < sum * .001f) return false;
                var bary = new Vector3(u / sum, v / sum, w / sum);
                float ahead = ReFitSolverMath.Dot(a, direction) * bary.x + ReFitSolverMath.Dot(b, direction) * bary.y + ReFitSolverMath.Dot(c, direction) * bary.z;
                if (ahead < batch.skinGaps[i] + Nearby || ahead > CoverReach) return false;
                if (ReFitSolverMath.Dot(ReFitSolverMath.Unit(Vector3.Cross(b - a, c - a)), n) < Facing) return false;
                over.bary = bary;
                return true;
            }

            private static bool Its(in Batch batch, int i, in BvhHit hit, Vector3 expected, Vector3 slid)
            {
                if (hit.Triangle < 0) return false;
                int* t = batch.groupTriangles + 3 * hit.Triangle;
                return Its(batch, i, new Cover { a = t[0], b = t[1], c = t[2], bary = hit.Bary }, expected, slid);
            }

            private static bool Its(in Batch batch, int i, Cover cover, Vector3 expected, Vector3 slid)
            {
                var made = At(batch.basis, cover);
                float off = batch.off[i];
                // Fabric raised out of skin the source lacks lies off by more the farther it gave way.
                if (off > 0f) off = (float)(off + (double)OffShare * ReFitSolverMath.Length(At(batch.position, cover) - made - At(batch.wish, cover)));
                if (Away(made, expected, slid, Mathf.Max(0f, off))) return false;
                batch.found[i] = cover;
                return true;
            }

            private static Vector3 At(Vector3* vertices, Cover cover) =>
                vertices[cover.a] * cover.bary.x + vertices[cover.b] * cover.bary.y + vertices[cover.c] * cover.bary.z;
        }
    }
}
