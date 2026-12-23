using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using Orbiters.Toolkit.Meshes;

namespace Orbiters.ReFit
{
    /// <summary>Dense body support for cloth triangle interiors, with opt-in repair after fitting across bases.</summary>
    internal sealed class ReFitSurfaceCoverage
    {
        // A visible allowance for coarse triangles over a curved body, including in-between shape weights, for clothing the
        // different-base passes fitted (only near the body).
        private const float RepairSafety = .01f;
        // After the cloth fit the clothing lies as made over the target and clips only where the bodies differ: what clips is
        // pushed out to the clearance the settings ask for, spread over few rings. With RepairSafety and the wide spread every
        // tight part rose to a centimetre and took the fabric around it along (the FashionSuit's shirt on the Ultipaw: sleeves
        // 4 mm over the skin as fitted, 17 mm after; the jacket over it 18 mm looser on the arms, 20 on the torso).
        private const int FittedSpreadIterations = 2;
        private const float FittedSpreadStrength = .5f;
        // The legs keep more room, by how much of the skin's skinning is theirs: crouching and sitting bend them far more than
        // the torso and arms, and fitted to the settings' clearance alone, trousers and shorts came through them crouching (the
        // FashionSuit's trousers 3683 -> 4614 skin points through by more than 3 mm; 4098 with RepairSafety's centimetre).
        private float[] legs;
        // That room is the garment's own, up to RepairSafety: the gap it keeps over the loosest quarter of the leg skin under it,
        // as the cloth fit laid it. Trousers and shorts keep the centimetre (made 10-25 mm off the legs there: the FishingOutfit's
        // shorts, LunaVRC's dress pants and sweats); stockings, leggings and leg warmers made 3-4 mm off the skin keep that,
        // where the centimetre ballooned them. The feet are not the legs (ReFitEngine.LegShares): shoes and socks keep the
        // settings' clearance over them.
        private const float LegRoomQuantile = .75f;
        // The least clearance over the legs (LegLeast).
        private float legLeast;
        // The least clearance the repair keeps over the body.
        private float least;
        // The clothing comes from the cloth fit: the push spreads less.
        private bool fitted;
        // Clothing left short of its targeted clearance clips only inside the surface it covers or this close to it.
        // Farther out it only has less room than the correction aims for (RepairSafety): not worth a warning.
        internal const float ClipTolerance = .001f;
        // How far in from the skin the fabric it was paired with is looked for.
        private const float BehindReach = .2f;
        // A remaining shortfall below this is solver noise.
        private const float ShortTolerance = .0005f;
        private struct Support
        {
            public int vertex, a, b, c;
            public Vector3 bary;
            public float gap, signedGap;
        }
        private struct VertexSupport
        {
            public int group, triangle;
            public Vector3 bary, normal;
            public float gap, signedGap;
        }
        private readonly List<VertexSupport> vertexSupports = new List<VertexSupport>();
        private readonly List<Support> supports = new List<Support>();
        private Vector3[] basis;
        private List<int>[] adjacency;
        private bool repair;
        // A clothing layer kept in its authored order: supports keep the authored gap (up to LayerClearance), not RepairSafety.
        private bool layer;
        // Small separate pieces (a pocket square, pins, a belt and its loops) carried with the fabric around them, when the order
        // is kept or the clothing was made for another body.
        private List<List<int>> pieces;
        private bool[] protectedGroups;
        private int[] triangles;
        private Vector3[] outward;
        // The closed details carried with the fabric, and of them the closed rings (a belt, a drawstring).
        private bool[] tubes, rings;
        // What the supports keep the clothing outside of, for diagnostics: the body or an inner garment.
        private string surfaceName;
        // Where the time went (diagnostics): building the supports, the passes, and the regularization within them.
        private long buildMs;

        public static bool IsLowerBodyCloth(MeshSnapshot asset, BodyRegion[] regions, bool[] tubes)
        {
            if (asset == null || regions == null || regions.Length != asset.GroupCount) return false;
            int legs = 0, other = 0, count = 0;
            for (int g = 0; g < asset.GroupCount; g++)
            {
                if (tubes != null && tubes[g]) continue;
                count++;
                if (regions[g] == BodyRegion.LeftLeg || regions[g] == BodyRegion.RightLeg) legs++;
                if (regions[g] == BodyRegion.LeftArm || regions[g] == BodyRegion.RightArm || regions[g] == BodyRegion.Head) other++;
            }
            return count >= 32 && legs >= count / 4 && other == 0;
        }

        /// <param name="authored">A clothing layer's vertices as authored: support only where the asset was outside it.</param>
        /// <param name="innerGarment">The garment's name when <paramref name="body"/> is an inner garment, not the body.</param>
        /// <param name="carryPieces">
        /// Clothing made for another body: the coverage moves it far (a waistband pushed out over larger hips), and its separate
        /// pieces come along (<see cref="ReFitSettings.coverageKeepsLayerOrder"/> carries them too).
        /// </param>
        public static ReFitSurfaceCoverage Build(MeshSnapshot asset, MeshSnapshot body, Vector3[] primary,
            BodyRegion[] regions, bool[] tubes, ReFitSettings settings, BodyRegion[] bodyRegions = null, Vector3[] authored = null,
            bool[] hidden = null, string innerGarment = null, bool carryPieces = false, bool fitted = false, float[] legs = null)
        {
            if (!settings.enableClearanceCorrection || (!settings.coverDifferentBaseBody &&
                (!settings.preserveLowerBodyCoverage || !IsLowerBodyCloth(asset, regions, tubes)))) return null;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var result = new ReFitSurfaceCoverage { basis = new Vector3[asset.GroupCount], adjacency = asset.groupAdjacency, repair = settings.coverDifferentBaseBody,
                layer = authored != null, surfaceName = innerGarment != null ? $"inner garment '{innerGarment}'" : "the body surface" };
            result.fitted = fitted;
            result.legs = fitted && legs != null && legs.Length == body.worldVertices.Length ? legs : null;
            result.least = fitted ? settings.clearanceMinimumSafetyDistance : Mathf.Max(RepairSafety, settings.clearanceMinimumSafetyDistance);
            result.tubes = result.repair ? DetailGroups(asset, tubes) : tubes;
            result.rings = tubes;
            if (result.repair && (settings.coverageKeepsLayerOrder || carryPieces)) result.pieces = Pieces(asset, result.tubes);
            result.protectedGroups = result.repair ? ProtectOpenings(asset, regions, result.tubes) : tubes;
            if (result.repair && hidden != null)
                for (int g = 0; g < hidden.Length; g++) result.protectedGroups[g] |= hidden[g];
            if (result.repair)
            {
                result.triangles = new int[asset.triangles.Length];
                for (int i = 0; i < result.triangles.Length; i++) result.triangles[i] = asset.groupOfVertex[asset.triangles[i]];
            }
            var vertices = new Vector3[asset.worldVertices.Length];
            for (int g = 0; g < result.basis.Length; g++)
                result.basis[g] = asset.worldVertices[asset.groupRep[g]] + (primary != null ? primary[g] : Vector3.zero);
            for (int i = 0; i < vertices.Length; i++) vertices[i] = result.basis[asset.groupOfVertex[i]];
            if (result.repair)
            {
                var bodyIndex = body.Index();
                result.outward = new Vector3[result.basis.Length];
                var contacts = new VertexSupport?[result.basis.Length];
                Parallel.For(0, result.basis.Length, g =>
                {
                    var nearest = bodyIndex.ClosestPoint(result.basis[g], .2f);
                    if (!nearest.Found) return;
                    result.outward[g] = body.BaryNormal(nearest.TriangleOrNone, nearest.Bary);
                    if (bodyRegions != null && bodyRegions[nearest.TriangleOrNone] == BodyRegion.Head) result.protectedGroups[g] = true;
                    var offset = result.basis[g] - nearest.Position;
                    var faceNormal = body.FaceNormal(nearest.TriangleOrNone);
                    var tangent = offset - faceNormal * Vector3.Dot(offset, faceNormal);
                    float authoredGap = authored != null ? AuthoredGap(asset.worldVertices[asset.groupRep[g]], authored, body.triangles, nearest.TriangleOrNone, nearest.Bary) : 0;
                    if (authored != null && authoredGap < -AuthoredTolerance) return;
                    if (!result.protectedGroups[g] && nearest.Distance <= .1f && tangent.sqrMagnitude <= .005f * .005f)
                        contacts[g] = new VertexSupport { group = g, triangle = nearest.TriangleOrNone, bary = nearest.Bary,
                            normal = result.outward[g], gap = authored != null ? Mathf.Clamp(authoredGap, 0, LayerClearance) : Mathf.Max(0, Vector3.Dot(result.basis[g] - nearest.Position, result.outward[g])),
                            signedGap = Vector3.Dot(result.basis[g] - nearest.Position, result.outward[g]) };
                });
                foreach (var contact in contacts) if (contact.HasValue) result.vertexSupports.Add(contact.Value);
            }
            var cloth = new MeshSnapshot { worldVertices = vertices, triangles = asset.triangles };
            var clothNormals = cloth.CacheFaceNormals();
            var index = MeshSnapshot.BuildIndex(cloth);
            // Different bases can begin several centimetres inside the body (notably at the crotch).
            // Keep the nearest face and opening tests: a larger search must not bridge an open hem.
            float range = result.repair ? .08f : Mathf.Min(settings.falloffStartDistance, .06f);
            var samples = new Support?[body.worldVertices.Length];
            var enclosed = body.HiddenVertices();
            Parallel.For(0, body.worldVertices.Length, i =>
            {
                // Skin enclosed in another part of the body: the clothing covers that part instead.
                if (enclosed != null && enclosed[i]) return;
                var bodyNormal = body.worldNormals[i];
                // Never search past a nearby opening/lining for a distant outward-facing triangle.
                var facing = SurfaceRules.Facing(clothNormals, bodyNormal, .35f);
                var hit = result.repair ? index.ClosestPoint(body.worldVertices[i], range) : index.ClosestPoint(body.worldVertices[i], range, facing);
                if (!hit.Found) return;
                if (result.repair && Vector3.Dot(cloth.FaceNormal(hit.TriangleOrNone), bodyNormal) < .35f)
                {
                    // Look past a thin inward lining only to its immediately adjacent outer fabric.
                    hit = index.ClosestPoint(body.worldVertices[i], Mathf.Min(range, hit.Distance + .005f), facing);
                    if (!hit.Found) return;
                }
                int t = hit.TriangleOrNone * 3;
                int a = asset.groupOfVertex[asset.triangles[t]], b = asset.groupOfVertex[asset.triangles[t + 1]], c = asset.groupOfVertex[asset.triangles[t + 2]];
                if (result.protectedGroups != null && (result.protectedGroups[a] || result.protectedGroups[b] || result.protectedGroups[c])) return;
                var normal = cloth.FaceNormal(hit.TriangleOrNone);
                float gap = Vector3.Dot(hit.Position - body.worldVertices[i], normal);
                // Reject skin beyond an opening instead of extending the hem to cover it.
                var tangent = hit.Position - body.worldVertices[i] - normal * gap;
                if (tangent.sqrMagnitude > .001f * .001f || (!result.repair && gap < -.001f) || gap > range) return;
                if (authored != null)
                {
                    var p0 = asset.worldVertices[asset.triangles[t]]; var p1 = asset.worldVertices[asset.triangles[t + 1]]; var p2 = asset.worldVertices[asset.triangles[t + 2]];
                    var clothAuthored = p0 * hit.Bary.x + p1 * hit.Bary.y + p2 * hit.Bary.z;
                    // The garment passed under this layer here as authored (a collar over a lapel): leave it there.
                    float authoredGap = Vector3.Dot(clothAuthored - authored[i], MeshSnapshot.Unit(Vector3.Cross(p1 - p0, p2 - p0)));
                    if (authoredGap < -AuthoredTolerance) return;
                    gap = Mathf.Min(gap, Mathf.Clamp(authoredGap, 0, LayerClearance));
                }
                samples[i] = new Support { vertex = i, a = a, b = b, c = c, bary = hit.Bary, gap = Mathf.Max(0, gap), signedGap = gap };
            });
            // The solver accumulates constraints in vertex order, regardless of query completion order.
            foreach (var sample in samples) if (sample.HasValue) result.supports.Add(sample.Value);
            if (result.legs != null) result.legLeast = result.LegLeast();
            result.buildMs = watch.ElapsedMilliseconds;
            return result.supports.Count == 0 && result.vertexSupports.Count == 0 ? null : result;
        }

        // Hidden: a surface lies over the group as authored, between these heights above it and within this reach of the line
        // out of the body. Its own fabric counts once it is this many rings away (a fold, a lining, a vest over the shirt).
        private static readonly float[] CoverHeights = { .002f, .005f, .009f, .014f, .02f };
        private const float CoverReach = .003f, CoverFacing = .5f, CoverTilt = 30 * Mathf.Deg2Rad;
        private const int CoverRings = 4;

        /// <summary>
        /// Clipped groups another surface covers: the garment's own outer fabric (a collar
        /// fold, a vest over its shirt) or another part of the outfit (a bowtie band under the collar, a jacket collar under the
        /// shirt's). Their clipping was never visible; pushing them out of the body would bring them through what covers them.
        /// </summary>
        /// <param name="others">The outfit's other parts: refitted ones cover only from outside the body.</param>
        public static bool[] HiddenGroups(MeshSnapshot asset, MeshSnapshot body, MeshBvh bodyIndex, IList<(MeshSnapshot surface, bool refitted)> others) =>
            HiddenGroups(asset, body, bodyIndex, others, null, null);

        /// <summary>What lies over a group straight out of the body: a layer's triangle, or the asset's own (layer -1).</summary>
        public struct Cover
        {
            public int layer, triangle;
            public Vector3 bary, normal;
        }

        /// <param name="by">Diagnostics: -1 hidden by the asset's own fabric, otherwise the index of the covering garment.</param>
        internal static bool[] HiddenGroups(MeshSnapshot asset, MeshSnapshot body, MeshBvh bodyIndex, IList<(MeshSnapshot surface, bool refitted)> others, int[] byGroup,
            Cover?[] covers)
        {
            var hidden = new bool[asset.GroupCount];
            var self = MeshSnapshot.BuildIndex(asset);
            // A button or a pocket square does not hide the fabric it sits on.
            var details = DetailGroups(asset, null);
            var indices = others.Where(o => o.surface != null)
                .Select(o => (index: MeshSnapshot.BuildIndex(o.surface), normals: o.surface.FaceNormals ?? o.surface.CacheFaceNormals(), o.refitted)).ToList();
            var assetNormals = asset.FaceNormals ?? asset.CacheFaceNormals();
            Parallel.For(0, asset.GroupCount, g =>
            {
                var point = asset.worldVertices[asset.groupRep[g]];
                var nearest = bodyIndex.ClosestPoint(point, .1f);
                if (!nearest.Found) return;
                var up = body.BaryNormal(nearest.TriangleOrNone, nearest.Bary);
                HashSet<int> near = null;
                // Whatever lies over it, clipped or not: in shapes it must not pass through that.
                if (covers != null) covers[g] = CoverOf(point, up);
                // Only clipping is left in place: a hidden group outside the body still moves with the fabric around it.
                if (Vector3.Dot(point - nearest.Position, up) >= -AuthoredTolerance) return;
                // Covered from every side, not only straight out: a hem's edge near the line does not hide what is below it.
                var side = Vector3.Cross(up, Mathf.Abs(up.y) < .9f ? Vector3.up : Vector3.right).normalized;
                var other = Vector3.Cross(up, side);
                int cover = int.MinValue;
                foreach (var ray in new[] { up, Tilt(up, side), Tilt(up, -side), Tilt(up, other), Tilt(up, -other) })
                {
                    int by = Covered(point, ray, up);
                    if (by == int.MinValue) return;
                    cover = cover == int.MinValue || by >= 0 ? by : cover;
                }
                hidden[g] = true;
                if (byGroup != null) byGroup[g] = cover;

                Cover? CoverOf(Vector3 from, Vector3 outward)
                {
                    foreach (float height in CoverHeights)
                    {
                        var probe = from + outward * height;
                        for (int o = 0; o < indices.Count; o++)
                        {
                            if (!indices[o].refitted) continue;
                            var hit = indices[o].index.ClosestPoint(probe, CoverReach, SurfaceRules.Facing(indices[o].normals, outward, CoverFacing));
                            // A part not refitted yet does not move with the shapes: it will be refitted over this one later.
                            if (indices[o].refitted && hit.Found && Outside(hit.Position)) return new Cover { layer = o, triangle = hit.TriangleOrNone, bary = hit.Bary, normal = outward };
                        }
                        var own = self.ClosestPoint(probe, CoverReach, SurfaceRules.Facing(assetNormals, outward, CoverFacing));
                        if (own.Found && Far(own.TriangleOrNone)) return new Cover { layer = -1, triangle = own.TriangleOrNone, bary = own.Bary, normal = outward };
                    }
                    return null;
                }

                bool Far(int triangle)
                {
                    near ??= Rings(asset, g, CoverRings);
                    int a = asset.groupOfVertex[asset.triangles[triangle * 3]], b = asset.groupOfVertex[asset.triangles[triangle * 3 + 1]],
                        c = asset.groupOfVertex[asset.triangles[triangle * 3 + 2]];
                    return !near.Contains(a) && !near.Contains(b) && !near.Contains(c) && !details[a] && !details[b] && !details[c];
                }

                // The covering garment's index, -1 for the asset's own outer fabric, int.MinValue when nothing covers.
                int Covered(Vector3 from, Vector3 ray, Vector3 outward)
                {
                    foreach (float height in CoverHeights)
                    {
                        var probe = from + ray * height;
                        for (int o = 0; o < indices.Count; o++)
                        {
                            // Past a lining or the inner side of a collar to the outer fabric facing out.
                            var hit = indices[o].index.ClosestPoint(probe, CoverReach, SurfaceRules.Facing(indices[o].normals, outward, CoverFacing));
                            if (hit.Found && (!indices[o].refitted || Outside(hit.Position))) return o;
                        }
                        var own = self.ClosestPoint(probe, CoverReach, SurfaceRules.Facing(assetNormals, outward, CoverFacing));
                        if (own.Found && Far(own.TriangleOrNone)) return -1;
                    }
                    return int.MinValue;
                }

                // A refitted part still clipping into the body hides nothing (trousers left in the hips under the jacket's hem).
                bool Outside(Vector3 position)
                {
                    var skin = bodyIndex.ClosestPoint(position, .1f);
                    return !skin.Found || Vector3.Dot(position - skin.Position, body.BaryNormal(skin.TriangleOrNone, skin.Bary)) >= 0;
                }
            });
            return hidden;
        }

        /// <summary>
        /// In a shape, fabric stays beneath what lies over it (its own outer fabric or another part of the outfit): each surface
        /// follows the body on its own, and the one closer to the skin, which follows it more, would pass through the other
        /// (a jacket collar through the shirt's, a band through its fold). Only crossings are corrected.
        /// </summary>
        public static void KeepUnderCovers(MeshSnapshot asset, Vector3[] primary, Vector3[] deltas, Cover?[] covers,
            IList<MeshSnapshot> layers, IList<Vector3[]> layerDeltas)
        {
            if (covers == null) return;
            Vector3 Base(int vertex) => asset.worldVertices[vertex] + (primary != null ? primary[asset.groupOfVertex[vertex]] : Vector3.zero);
            // Covers can be covered too (a band under a fold under a lapel): settle chains over a few passes.
            for (int pass = 0; pass < 3; pass++)
                for (int g = 0; g < covers.Length; g++)
                {
                    if (!covers[g].HasValue) continue;
                    var c = covers[g].Value;
                    Vector3 coverBase, coverMotion;
                    if (c.layer >= 0)
                    {
                        var surface = layers[c.layer].worldVertices; var moved = layerDeltas[c.layer]; var t = layers[c.layer].triangles;
                        int a = t[c.triangle * 3], b = t[c.triangle * 3 + 1], d = t[c.triangle * 3 + 2];
                        coverBase = surface[a] * c.bary.x + surface[b] * c.bary.y + surface[d] * c.bary.z;
                        coverMotion = moved[a] * c.bary.x + moved[b] * c.bary.y + moved[d] * c.bary.z;
                    }
                    else
                    {
                        int a = asset.triangles[c.triangle * 3], b = asset.triangles[c.triangle * 3 + 1], d = asset.triangles[c.triangle * 3 + 2];
                        coverBase = Base(a) * c.bary.x + Base(b) * c.bary.y + Base(d) * c.bary.z;
                        coverMotion = deltas[asset.groupOfVertex[a]] * c.bary.x + deltas[asset.groupOfVertex[b]] * c.bary.y + deltas[asset.groupOfVertex[d]] * c.bary.z;
                    }
                    var groupBase = Base(asset.groupRep[g]);
                    float baseGap = Vector3.Dot(coverBase - groupBase, c.normal);
                    // Already through it at rest: nothing to keep.
                    if (baseGap < 0) continue;
                    float keep = Mathf.Min(baseGap, LayerClearance);
                    float gap = Vector3.Dot(coverBase + coverMotion - groupBase - deltas[g], c.normal);
                    if (gap < keep) deltas[g] -= c.normal * (keep - gap);
                }
        }

        private static Vector3 Tilt(Vector3 up, Vector3 toward) => (up * Mathf.Cos(CoverTilt) + toward * Mathf.Sin(CoverTilt)).normalized;

        private static HashSet<int> Rings(MeshSnapshot asset, int start, int rings)
        {
            var seen = new HashSet<int> { start };
            var frontier = new List<int> { start };
            for (int ring = 0; ring < rings; ring++)
            {
                var next = new List<int>();
                foreach (int g in frontier)
                    foreach (int n in asset.groupAdjacency[g])
                        if (seen.Add(n)) next.Add(n);
                frontier = next;
            }
            return seen;
        }

        // Authored interpenetration finer than this is noise, not a part made to pass under another.
        private const float AuthoredTolerance = .0005f;

        // A garment's height over a layer as authored: within LayerClearance, the gap it keeps when the layer moves.
        private const float LayerClearance = .002f;

        private static float AuthoredGap(Vector3 cloth, Vector3[] layer, int[] triangles, int triangle, Vector3 bary)
        {
            var a = layer[triangles[triangle * 3]]; var b = layer[triangles[triangle * 3 + 1]]; var c = layer[triangles[triangle * 3 + 2]];
            return Vector3.Dot(cloth - (a * bary.x + b * bary.y + c * bary.z), MeshSnapshot.Unit(Vector3.Cross(b - a, c - a)));
        }

        internal static bool[] ProtectOpenings(MeshSnapshot asset, BodyRegion[] regions, bool[] tubes)
        {
            var result = new bool[asset.GroupCount];
            for (int g = 0; g < result.Length; g++)
            {
                // Cuffs and waistbands must expand with their neighbouring fabric. Pinning all
                // boundary vertices leaves a tight ring inside the body and stretches the next row.
                // Support's tangent rejection prevents extending openings over uncovered skin.
                // A hoodie opening is not an invitation to cover the face or ears.
                if ((regions != null && regions[g] == BodyRegion.Head) || (tubes != null && tubes[g])) result[g] = true;
            }
            return result;
        }

        internal static bool[] DetailGroups(MeshSnapshot asset, bool[] tubes)
        {
            var result = tubes != null ? (bool[])tubes.Clone() : new bool[asset.GroupCount];
            var edgeCounts = new Dictionary<ulong, int>();
            for (int t = 0; t < asset.triangles.Length; t += 3)
                for (int e = 0; e < 3; e++)
                {
                    int a = asset.groupOfVertex[asset.triangles[t + e]], b = asset.groupOfVertex[asset.triangles[t + (e + 1) % 3]];
                    if (a == b) continue;
                    ulong key = ((ulong)(uint)Math.Min(a, b) << 32) | (uint)Math.Max(a, b);
                    edgeCounts.TryGetValue(key, out var count); edgeCounts[key] = count + 1;
                }
            var open = new bool[asset.GroupCount];
            foreach (var edge in edgeCounts)
                if (edge.Value != 2) { open[(int)(edge.Key >> 32)] = true; open[(int)(edge.Key & uint.MaxValue)] = true; }
            var visited = new bool[asset.GroupCount]; var components = new List<List<int>>(); int largest = 0;
            for (int start = 0; start < visited.Length; start++)
            {
                if (visited[start]) continue;
                var component = new List<int>(); var queue = new Queue<int>(); queue.Enqueue(start); visited[start] = true;
                while (queue.Count > 0)
                {
                    int g = queue.Dequeue(); component.Add(g);
                    foreach (int n in asset.groupAdjacency[g]) if (!visited[n]) { visited[n] = true; queue.Enqueue(n); }
                }
                components.Add(component); largest = Math.Max(largest, component.Count);
            }
            foreach (var component in components)
                // An open pocket flap or gusset is fabric, even if it is a small disconnected island.
                // Only closed detail shells receive rigid carry instead of collision deformation.
                if (component.Count <= 64 && component.Count < largest / 8 && !component.Exists(g => open[g]))
                    foreach (int g in component) result[g] = true;
            return result;
        }

        public static void RepairPrimary(MeshSnapshot asset, MeshSnapshot body, Vector3[] primary,
            BodyRegion[] regions, bool[] tubes, ReFitSettings settings, ReFitReport report, BodyRegion[] bodyRegions, Vector3[] authored = null,
            bool[] hidden = null, string innerGarment = null, bool carryPieces = false, bool fitted = false, float[] legs = null, bool draped = false)
        {
            if (!settings.coverDifferentBaseBody) return;
            var coverage = Build(asset, body, primary, regions, tubes, settings, bodyRegions, authored, hidden, innerGarment, carryPieces, fitted, legs);
            if (coverage == null) return;
            var correction = new Vector3[primary.Length];
            coverage.Apply(body, null, correction, new Vector3[primary.Length], settings, report, "different-base coverage", draped);
            for (int g = 0; g < primary.Length; g++) primary[g] += correction[g];
        }

        /// <param name="draped">
        /// <see cref="ReFitDrape"/> comes after it, lifts what is still inside this surface and says what it left: what is inside
        /// before that is no outcome of the fit, and no warning.
        /// </param>
        public void Apply(MeshSnapshot body, Vector3[] bodyDelta, Vector3[] deltas, Vector3[] rawDeltas, ReFitSettings settings, ReFitReport report, string label,
            bool draped = false)
        {
            // Cross-base body and shape repairs need the same travel budget. The tighter ordinary
            // shape-transfer cap can otherwise reintroduce the clipping just removed from the base fit.
            float limit = repair ? .08f : settings.clearanceMaxTransferredTotalCorrection;
            var original = (Vector3[])deltas.Clone();
            int corrected = 0;
            var corrections = new Vector3[deltas.Length];
            var weights = new float[deltas.Length];
            float residual = 0;
            // Clearance of the support most at risk of clipping (RisksClipping); infinite when none is.
            float clipping = float.PositiveInfinity;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var regularizeWatch = new System.Diagnostics.Stopwatch();
            int passes = 0;
            var limits = repair ? BuildLimits(original, bodyDelta != null) : null;
            var positions = new Vector3[deltas.Length];
            for (int iteration = 0; iteration < 48; iteration++)
            {
                passes++;
                Array.Clear(corrections, 0, corrections.Length);
                Array.Clear(weights, 0, weights.Length);
                for (int g = 0; g < positions.Length; g++) positions[g] = basis[g] + deltas[g];
                float worst = 0, closest = float.PositiveInfinity;
                // Dense skin samples constrain face interiors; cloth samples additionally catch deep
                // penetrations and folded cuffs whose face normals no longer point toward the skin.
                foreach (var s in vertexSupports)
                {
                    int a = body.triangles[s.triangle * 3], b = body.triangles[s.triangle * 3 + 1], c = body.triangles[s.triangle * 3 + 2];
                    var motion = bodyDelta == null ? Vector3.zero : bodyDelta[a] * s.bary.x + bodyDelta[b] * s.bary.y + bodyDelta[c] * s.bary.z;
                    if (bodyDelta != null && motion.sqrMagnitude < 1e-10f) continue;
                    var skin = body.worldVertices[a] * s.bary.x + body.worldVertices[b] * s.bary.y + body.worldVertices[c] * s.bary.z + motion;
                    // Shapes are additive. Each one preserves the achieved base clearance rather
                    // than applying the same unresolved base repair again (even for tiny skin motion).
                    float safety = bodyDelta != null ? s.signedGap : layer ? s.gap : Mathf.Max(LeastAt(a, b, c, s.bary), s.gap);
                    float missing = safety - Vector3.Dot(positions[s.group] - skin, s.normal);
                    if (missing <= .00005f) continue;
                    corrections[s.group] += s.normal * missing; weights[s.group]++;
                    worst = Mathf.Max(worst, missing); corrected++;
                }
                foreach (var s in supports)
                {
                    if (bodyDelta != null && bodyDelta[s.vertex].sqrMagnitude < 1e-10f) continue;
                    var skin = body.worldVertices[s.vertex] + (bodyDelta != null ? bodyDelta[s.vertex] : Vector3.zero);
                    var reference = body.worldNormals[s.vertex];
                    // Retain the original material correspondence. Rebinding to the nearest moving
                    // face can jump to the opposite leg or lining and progressively fold the seam.
                    int ga = s.a, gb = s.b, gc = s.c;
                    var n = MeshSnapshot.Unit(Vector3.Cross(positions[gb] - positions[ga], positions[gc] - positions[ga]));
                    if (Vector3.Dot(n, reference) < .35f) continue;
                    var p = positions[ga] * s.bary.x + positions[gb] * s.bary.y + positions[gc] * s.bary.z;
                    // Do not spend the original gap independently in every additive shape.
                    float safety = repair && bodyDelta != null ? s.signedGap : repair && layer ? s.gap :
                        Mathf.Max(repair ? LeastAt(s.vertex) : settings.clearanceMinimumSafetyDistance, s.gap);
                    float missing = safety - Vector3.Dot(p - skin, n);
                    if (missing <= .00005f) continue;
                    worst = Mathf.Max(worst, missing); corrected++;
                    if (RisksClipping(missing, safety - missing)) closest = Mathf.Min(closest, safety - missing);
                    // Follow the body's outward direction. Pushing along a newly tilted fabric face
                    // introduces tangential drift that can reopen intersections at intermediate weights.
                    var push = reference * (missing / (Mathf.Max(.35f, Vector3.Dot(n, reference)) * s.bary.sqrMagnitude));
                    corrections[ga] += push * s.bary.x; weights[ga]++;
                    corrections[gb] += push * s.bary.y; weights[gb]++;
                    corrections[gc] += push * s.bary.z; weights[gc]++;
                }
                for (int g = 0; g < deltas.Length; g++)
                    if (weights[g] > 0)
                    {
                        var value = deltas[g] + corrections[g] / weights[g];
                        deltas[g] = limit > 0
                            ? rawDeltas[g] + Vector3.ClampMagnitude(value - rawDeltas[g], limit)
                            : value;
                    }
                // Spread support over the local fabric rather than stretching a short seam edge.
                // Leave the final passes unsmoothed so diffusion cannot be the last collision operation.
                if (iteration < 40 && iteration % 4 == 3)
                {
                    var field = new Vector3[deltas.Length];
                    for (int g = 0; g < field.Length; g++) field[g] = deltas[g] - original[g];
                    DeltaField.Smooth(field, adjacency, repair ? fitted ? FittedSpreadIterations : 5 : 1, repair ? fitted ? FittedSpreadStrength : .8f : .5f);
                    for (int g = 0; g < field.Length; g++)
                    {
                        if (repair && protectedGroups != null && protectedGroups[g]) { deltas[g] = original[g]; continue; }
                        var value = original[g] + field[g];
                        deltas[g] = limit > 0
                            ? rawDeltas[g] + Vector3.ClampMagnitude(value - rawDeltas[g], limit)
                            : value;
                    }
                }
                residual = worst;
                clipping = closest;
                regularizeWatch.Start();
                if (repair) Regularize(deltas, original, bodyDelta != null, limits);
                regularizeWatch.Stop();
                if (worst <= .0001f && iteration >= 40) break;
            }
            float max = 0;
            if (repair)
            {
                FollowDetails(deltas, original);
                FollowPieces(deltas, original);
                residual = 0;
                clipping = float.PositiveInfinity;
                MeshSnapshot fabric = null; MeshBvh fabricIndex = null;
                // How deep the fabric lies in from the skin; null where there is none.
                float? Behind(Vector3 skin, Vector3 normal)
                {
                    if (fabric == null)
                    {
                        for (int g = 0; g < positions.Length; g++) positions[g] = basis[g] + deltas[g];
                        fabric = new MeshSnapshot { worldVertices = positions, triangles = triangles };
                        fabric.CacheFaceNormals();
                        fabricIndex = MeshSnapshot.BuildIndex(fabric);
                    }
                    var hit = fabricIndex.Ray(skin - normal * .0005f, -normal, BehindReach, true, SurfaceRules.Facing(fabric.FaceNormals, normal, -.35f, strict: true));
                    return hit.Found ? hit.Distance + .0005f : (float?)null;
                }
                foreach (var s in supports)
                {
                    if (bodyDelta != null && bodyDelta[s.vertex].sqrMagnitude < 1e-10f) continue;
                    var a = basis[s.a] + deltas[s.a]; var b = basis[s.b] + deltas[s.b]; var c = basis[s.c] + deltas[s.c];
                    var n = MeshSnapshot.Unit(Vector3.Cross(b - a, c - a));
                    if (Vector3.Dot(n, body.worldNormals[s.vertex]) < .35f) continue;
                    var skin = body.worldVertices[s.vertex] + (bodyDelta != null ? bodyDelta[s.vertex] : Vector3.zero);
                    float safety = bodyDelta != null ? s.signedGap : layer ? s.gap : Mathf.Max(LeastAt(s.vertex), s.gap);
                    float shortfall = safety - Vector3.Dot(a*s.bary.x + b*s.bary.y + c*s.bary.z - skin, n);
                    residual = Mathf.Max(residual, shortfall);
                    if (draped || !RisksClipping(shortfall, safety - shortfall)) continue;
                    float clearance = safety - shortfall;
                    if (clearance < -ClipTolerance)
                    {
                        // Inside the plane of the fabric it was paired with is not under the fabric: the two slid apart (skin below
                        // a hem, a shape moving the skin along itself), and the plane goes on beyond the fabric.
                        if (Behind(skin, body.worldNormals[s.vertex]) is float depth) clearance = Mathf.Max(clearance, -depth);
                        else continue;
                    }
                    clipping = Mathf.Min(clipping, clearance);
                }
            }
            for (int g = 0; g < deltas.Length; g++) max = Mathf.Max(max, (deltas[g] - original[g]).magnitude);
            report?.Info("surface-coverage", $"{label}: {supports.Count} supports on {surfaceName}" +
                                             (legs != null ? $" ({least * 1000:F1}mm least, {legLeast * 1000:F1}mm over the legs)" : "") + $", {corrected} constraint corrections, maximum coverage correction {max * 1000:F3}mm, last support residual {residual * 1000:F3}mm short of the targeted clearance. Support residual is not a full mesh-intersection test. " +
                                             $"(build {buildMs} ms, {passes} passes {watch.ElapsedMilliseconds} ms, of which regularizing {regularizeWatch.ElapsedMilliseconds} ms)");
            if (clipping < ClipTolerance)
                report?.Limited("surface-coverage-limited", LimitedWarning(label, surfaceName, clipping), -clipping);
        }

        // The room the garment keeps over the legs: LegRoomQuantile of its supports' gaps over skin mostly the legs', between the
        // settings' clearance and RepairSafety.
        private float LegLeast()
        {
            var gaps = new List<float>();
            foreach (var s in supports) if (legs[s.vertex] >= .5f) gaps.Add(s.gap);
            if (gaps.Count == 0) return least;
            gaps.Sort();
            return Mathf.Max(least, Mathf.Min(RepairSafety, gaps[Mathf.Min(gaps.Count - 1, (int)(gaps.Count * LegRoomQuantile))]));
        }

        // The least clearance over a body vertex, and over a point of a body triangle: the legs keep more.
        private float LegRoom => Mathf.Max(0f, legLeast - least);
        private float LeastAt(int vertex) => legs == null ? least : least + LegRoom * legs[vertex];
        private float LeastAt(int a, int b, int c, Vector3 bary) =>
            legs == null ? least : least + LegRoom * (legs[a] * bary.x + legs[b] * bary.y + legs[c] * bary.z);

        /// <summary>
        /// A support the bounded correction left at risk of clipping: still short of its targeted clearance, and inside the
        /// surface it covers or within <see cref="ClipTolerance"/> of it. Short of the targeted room alone, cloth farther out
        /// only fits closer than intended.
        /// </summary>
        internal static bool RisksClipping(float shortfall, float clearance) => shortfall > ShortTolerance && clearance < ClipTolerance;

        /// <param name="clearance">The support most at risk: its signed distance out of <paramref name="surface"/>.</param>
        internal static string LimitedWarning(string label, string surface, float clearance) => clearance < 0
            ? $"{label}: clothing remains {-clearance * 1000:F2}mm under {surface} after the bounded correction. Inspect the garment at individual and combined shape weights."
            : $"{label}: clothing remains only {clearance * 1000:F2}mm from {surface} after the bounded correction and may clip. Inspect the garment at individual and combined shape weights.";

        // Separate pieces up to an eighth of the garment, other than the closed details already carried.
        internal static List<List<int>> Pieces(MeshSnapshot asset, bool[] details)
        {
            var visited = new bool[asset.GroupCount]; var components = new List<List<int>>(); int largest = 0;
            for (int start = 0; start < visited.Length; start++)
            {
                if (visited[start]) continue;
                var component = new List<int>(); var queue = new Queue<int>(); queue.Enqueue(start); visited[start] = true;
                while (queue.Count > 0)
                {
                    int g = queue.Dequeue(); component.Add(g);
                    foreach (int n in asset.groupAdjacency[g]) if (!visited[n]) { visited[n] = true; queue.Enqueue(n); }
                }
                components.Add(component); largest = Math.Max(largest, component.Count);
            }
            return components.Where(c => c.Count < largest / 8 && !c.Exists(g => details != null && details[g])).ToList();
        }

        // A piece not connected to the fabric it sits on follows the fabric under each part of it, unless its own correction is
        // larger: a pocket square, a pin or a belt must not sink into fabric pushed out of the body. A belt goes around the
        // waist: carried whole by the largest correction, its loops and buckle sank under the waistband pushed out at the front.
        private void FollowPieces(Vector3[] deltas, Vector3[] original)
        {
            if (pieces == null || pieces.Count == 0) return;
            var inPiece = new bool[deltas.Length];
            foreach (var piece in pieces) foreach (int g in piece) inPiece[g] = true;
            var moved = new Vector3[deltas.Length];
            for (int g = 0; g < moved.Length; g++) moved[g] = deltas[g] - original[g];
            var carried = (Vector3[])moved.Clone();
            ReFitDrape.CarryDetails(triangles, adjacency, basis, carried, inPiece, inPiece,
                t => !inPiece[triangles[t * 3]] && !inPiece[triangles[t * 3 + 1]] && !inPiece[triangles[t * 3 + 2]]);
            foreach (var piece in pieces)
            {
                float own = 0, carry = 0;
                foreach (int g in piece) { own += moved[g].magnitude; carry += carried[g].magnitude; }
                if (carry <= own) continue;
                foreach (int g in piece) deltas[g] = original[g] + carried[g];
            }
        }

        private void FollowDetails(Vector3[] deltas, Vector3[] original)
        {
            if (tubes == null || Array.IndexOf(tubes, true) < 0) return;
            // A closed detail (a button) rides with the expanded fabric near it as one rigid piece, its cross-section and
            // folds never inflated vertex by vertex; a closed ring (a belt) follows the fabric under each part of it: carried
            // whole by the largest correction, a belt slid forward and its back half sank under the waistband pushed out.
            var moved = new Vector3[deltas.Length];
            for (int g = 0; g < moved.Length; g++) moved[g] = deltas[g] - original[g];
            ReFitDrape.CarryDetails(triangles, adjacency, basis, moved, tubes, rings,
                t => !protectedGroups[triangles[t * 3]] && !protectedGroups[triangles[t * 3 + 1]] && !protectedGroups[triangles[t * 3 + 2]]);
            for (int g = 0; g < deltas.Length; g++) if (tubes[g]) deltas[g] = original[g] + moved[g];
        }

        private sealed class RegularizationLimits
        {
            public readonly List<(int a, int b, float maximum)> edges = new List<(int, int, float)>();
            public readonly List<(int a, int b, int c, Vector3 da, Vector3 db, Vector3 dc, Vector3 normal, float minimum)> faces
                = new List<(int, int, int, Vector3, Vector3, Vector3, Vector3, float)>();
            // A limit depends only on its groups' displacements: one met when last tested, whose groups have not moved since,
            // is met still and is skipped (the order and the arithmetic of the others are unchanged). Times on one clock: when
            // each group last moved, when each limit was last tested; the displacements as the last regularization left them.
            public long clock;
            public long[] moved, edgeTested, faceTested;
            public Vector3[] left;
        }

        // Capture invariant rest geometry once per frame, preserving constraint order and arithmetic.
        private RegularizationLimits BuildLimits(Vector3[] original, bool transferred)
        {
            var limits = new RegularizationLimits();
            for (int a = 0; a < adjacency.Length; a++)
                foreach (int b in adjacency[a])
                    if (b > a && !(protectedGroups[a] && protectedGroups[b]))
                        limits.edges.Add((a, b, (basis[a] + original[a] - basis[b] - original[b]).magnitude * .35f));
            for (int t = 0; t < triangles.Length; t += 3)
            {
                int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
                if (protectedGroups[a] || protectedGroups[b] || protectedGroups[c]) continue;
                var da = transferred ? Vector3.zero : original[a];
                var db = transferred ? Vector3.zero : original[b];
                var dc = transferred ? Vector3.zero : original[c];
                var pa = basis[a] + da; var pb = basis[b] + db; var pc = basis[c] + dc;
                var normal = Vector3.Cross(pb - pa, pc - pa);
                if (normal.sqrMagnitude < 1e-16f) continue;
                limits.faces.Add((a, b, c, da, db, dc, normal, normal.sqrMagnitude * .1f));
            }
            limits.moved = new long[original.Length];
            limits.edgeTested = new long[limits.edges.Count];
            limits.faceTested = new long[limits.faces.Count];
            for (int g = 0; g < original.Length; g++) limits.moved[g] = ++limits.clock;
            return limits;
        }

        private void Regularize(Vector3[] deltas, Vector3[] original, bool transferred, RegularizationLimits limits)
        {
            // What moved since the last regularization (the passes between them).
            var moved = limits.moved;
            if (limits.left == null) limits.left = new Vector3[deltas.Length];
            else
                for (int g = 0; g < deltas.Length; g++)
                {
                    // Exactly (Vector3's own != lets moves under 0.01 mm through).
                    Vector3 d = deltas[g], l = limits.left[g];
                    if (d.x != l.x || d.y != l.y || d.z != l.z) moved[g] = ++limits.clock;
                }
            // Bound the spatial gradient of the extra displacement. Short cuff/lining edges must
            // share the motion of their neighbours instead of being stretched into sharp spikes.
            for (int pass = 0; pass < 12; pass++)
            {
                bool adjusted = false;
                for (int e = 0; e < limits.edges.Count; e++)
                    {
                        var edge = limits.edges[e];
                        int a = edge.a, b = edge.b;
                        long tested = limits.edgeTested[e];
                        if (moved[a] < tested && moved[b] < tested) continue;
                        limits.edgeTested[e] = ++limits.clock;
                        var da = deltas[a] - original[a]; var db = deltas[b] - original[b];
                        var difference = da - db;
                        float max = edge.maximum;
                        if (difference.magnitude <= max) continue;
                        var excess = difference - Vector3.ClampMagnitude(difference, max);
                        bool fixedA = protectedGroups[a], fixedB = protectedGroups[b];
                        if (fixedA && fixedB) continue;
                        if (excess.sqrMagnitude > 0) adjusted = true;
                        if (!fixedA) { deltas[a] -= excess * (fixedB ? 1 : .5f); moved[a] = ++limits.clock; }
                        if (!fixedB) { deltas[b] += excess * (fixedA ? 1 : .5f); moved[b] = ++limits.clock; }
                    }
                if (!transferred)
                    for (int g = 0; g < deltas.Length; g++)
                    {
                        var d = deltas[g] - original[g];
                        float inward = Vector3.Dot(d, outward[g]);
                        if (inward < 0) { deltas[g] -= outward[g] * inward; adjusted = true; moved[g] = ++limits.clock; }
                    }
                // Once a complete pass changes nothing, the remaining identical passes cannot help.
                if (!adjusted) break;
            }
            // Keep the orientation of even very narrow folded hems. A bounded edge gradient alone
            // is insufficient for a nearly collinear triangle.
            for (int pass = 0; pass < 24; pass++)
            {
                bool changed = false;
                for (int f = 0; f < limits.faces.Count; f++)
                {
                    var face = limits.faces[f];
                    int a = face.a, b = face.b, c = face.c;
                    long tested = limits.faceTested[f];
                    if (moved[a] < tested && moved[b] < tested && moved[c] < tested) continue;
                    limits.faceTested[f] = ++limits.clock;
                    var da = face.da; var db = face.db; var dc = face.dc;
                    var candidate = Vector3.Cross(basis[b] + deltas[b] - basis[a] - deltas[a], basis[c] + deltas[c] - basis[a] - deltas[a]);
                    if (Vector3.Dot(face.normal, candidate) >= face.minimum) continue;
                    // Relax differential motion around the triangle's translated centre. Resetting
                    // towards the old position undoes its escape from the body on every iteration.
                    var carry = (deltas[a] - da + deltas[b] - db + deltas[c] - dc) / 3f;
                    deltas[a] = Vector3.Lerp(da + carry, deltas[a], .5f);
                    deltas[b] = Vector3.Lerp(db + carry, deltas[b], .5f);
                    deltas[c] = Vector3.Lerp(dc + carry, deltas[c], .5f);
                    moved[a] = ++limits.clock;
                    moved[b] = ++limits.clock;
                    moved[c] = ++limits.clock;
                    changed = true;
                }
                if (!changed) break;
            }
            Array.Copy(deltas, limits.left, deltas.Length);
        }
    }
}
