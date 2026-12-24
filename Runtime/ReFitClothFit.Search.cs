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
            }

            public readonly GapHit[] hits;
            public readonly Cover[] covers;
            public readonly bool[] clear;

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
                result.over = 0;
                ref var point = ref batch.points[i];
                var p = batch.position[point.a] * point.bary.x + batch.position[point.b] * point.bary.y + batch.position[point.c] * point.bary.z;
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
                BvhKernels.Raycast(batch.fabric, skin + n * (batch.skinGaps[i] + Nearby), direction, CoverReach, true, true, ref filter, out var hit);
                batch.clear[i] = Its(batch, i, hit, expected, slid);
                if (batch.clear[i]) return;
                BvhKernels.Raycast(batch.fabric, skin + n * (MaxClearance + Nearby), -direction, DeepReach, true, true, ref filter, out hit);
                if (!Its(batch, i, hit, expected, slid)) batch.found[i] = own;
            }

            private static bool Its(in Batch batch, int i, in BvhHit hit, Vector3 expected, Vector3 slid)
            {
                if (hit.Triangle < 0) return false;
                int* t = batch.groupTriangles + 3 * hit.Triangle;
                var cover = new Cover { a = t[0], b = t[1], c = t[2], bary = hit.Bary };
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
