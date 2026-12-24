using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using Orbiters.Toolkit.Meshes;

namespace Orbiters.ReFit
{
    /// <summary>
    /// Keeps the clothing over a garment worn under it: that garment's points and the clothing's own hold it out, at the gap it
    /// had, for the fit and for each shape frame (both garments take the shape).
    /// </summary>
    internal sealed class ReFitSurfaceCoverage
    {
        // The fit's push is spread over few rings, a shape frame's farther.
        private const int FittedSpreadIterations = 2, SpreadIterations = 5;
        private const float FittedSpreadStrength = .5f, SpreadStrength = .8f;
        // How far a point may be pushed.
        private const float MostPush = .08f;
        // Clothing left short of its targeted clearance clips only inside the surface it covers or this close to it.
        // Farther out it only has less room than the correction aims for: not worth a warning.
        internal const float ClipTolerance = .001f;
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
        // The garments' authored order is kept: supports keep the authored gap (up to LayerClearance), not at least that.
        private bool ordered;
        // Small separate pieces (a pocket square, pins, a belt and its loops) carried with the fabric around them, when the order
        // is kept or the clothing was made for another body.
        private List<List<int>> pieces;
        private bool[] protectedGroups;
        private int[] triangles;
        private Vector3[] outward;
        // The closed details carried with the fabric, and of them the closed rings (a belt, a drawstring).
        private bool[] tubes, rings;
        private string garmentName;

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

        /// <param name="body">The garment worn under the clothing.</param>
        /// <param name="authored">Its vertices as authored, or null: support only where the clothing was outside it.</param>
        /// <param name="carryPieces">The clothing's separate pieces come along where the coverage moves the fabric around them.</param>
        public static ReFitSurfaceCoverage Build(MeshSnapshot asset, MeshSnapshot body, Vector3[] primary,
            BodyRegion[] regions, bool[] tubes, Vector3[] authored, string garmentName, bool carryPieces)
        {
            var result = new ReFitSurfaceCoverage { basis = new Vector3[asset.GroupCount], adjacency = asset.groupAdjacency, ordered = authored != null,
                garmentName = $"inner garment '{garmentName}'", tubes = DetailGroups(asset, tubes), rings = tubes };
            if (carryPieces) result.pieces = Pieces(asset, result.tubes);
            result.protectedGroups = ProtectOpenings(asset, regions, result.tubes);
            result.triangles = new int[asset.triangles.Length];
            for (int i = 0; i < result.triangles.Length; i++) result.triangles[i] = asset.groupOfVertex[asset.triangles[i]];
            var vertices = new Vector3[asset.worldVertices.Length];
            for (int g = 0; g < result.basis.Length; g++)
                result.basis[g] = asset.worldVertices[asset.groupRep[g]] + (primary != null ? primary[g] : Vector3.zero);
            for (int i = 0; i < vertices.Length; i++) vertices[i] = result.basis[asset.groupOfVertex[i]];
            var bodyIndex = body.Index();
            result.outward = new Vector3[result.basis.Length];
            var contacts = new VertexSupport?[result.basis.Length];
            Parallel.For(0, result.basis.Length, g =>
            {
                var nearest = bodyIndex.ClosestPoint(result.basis[g], .2f);
                if (!nearest.Found) return;
                result.outward[g] = body.BaryNormal(nearest.TriangleOrNone, nearest.Bary);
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
            var cloth = new MeshSnapshot { worldVertices = vertices, triangles = asset.triangles };
            var clothNormals = cloth.CacheFaceNormals();
            var index = MeshSnapshot.BuildIndex(cloth);
            // The clothing can begin several centimetres inside it. The nearest face and the opening tests keep: a larger search
            // must not bridge an open hem.
            const float range = .08f;
            var samples = new Support?[body.worldVertices.Length];
            var enclosed = body.HiddenVertices();
            Parallel.For(0, body.worldVertices.Length, i =>
            {
                // Skin enclosed in another part of the body: the clothing covers that part instead.
                if (enclosed != null && enclosed[i]) return;
                var bodyNormal = body.worldNormals[i];
                // Never search past a nearby opening/lining for a distant outward-facing triangle.
                var facing = SurfaceRules.Facing(clothNormals, bodyNormal, .35f);
                var hit = index.ClosestPoint(body.worldVertices[i], range);
                if (!hit.Found) return;
                if (Vector3.Dot(cloth.FaceNormal(hit.TriangleOrNone), bodyNormal) < .35f)
                {
                    // Look past a thin inward lining only to its immediately adjacent outer fabric.
                    hit = index.ClosestPoint(body.worldVertices[i], Mathf.Min(range, hit.Distance + .005f), facing);
                    if (!hit.Found) return;
                }
                int t = hit.TriangleOrNone * 3;
                int a = asset.groupOfVertex[asset.triangles[t]], b = asset.groupOfVertex[asset.triangles[t + 1]], c = asset.groupOfVertex[asset.triangles[t + 2]];
                if (result.protectedGroups[a] || result.protectedGroups[b] || result.protectedGroups[c]) return;
                var normal = cloth.FaceNormal(hit.TriangleOrNone);
                float gap = Vector3.Dot(hit.Position - body.worldVertices[i], normal);
                // Reject skin beyond an opening instead of extending the hem to cover it.
                var tangent = hit.Position - body.worldVertices[i] - normal * gap;
                if (tangent.sqrMagnitude > .001f * .001f || gap > range) return;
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
            return result.supports.Count == 0 && result.vertexSupports.Count == 0 ? null : result;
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

        /// <summary>Moves the fit (<paramref name="primary"/>) over the garment.</summary>
        public static void RepairPrimary(MeshSnapshot asset, MeshSnapshot garment, Vector3[] primary,
            BodyRegion[] regions, bool[] tubes, ReFitReport report, Vector3[] authored, string garmentName, bool carryPieces)
        {
            var coverage = Build(asset, garment, primary, regions, tubes, authored, garmentName, carryPieces);
            if (coverage == null) return;
            var correction = new Vector3[primary.Length];
            coverage.Apply(garment, null, correction, new Vector3[primary.Length], report, "garment worn under");
            for (int g = 0; g < primary.Length; g++) primary[g] += correction[g];
        }

        /// <summary>
        /// Moves <paramref name="deltas"/> over the garment, moved by <paramref name="bodyDelta"/> (a shape frame) or as it lies
        /// (null), at most <see cref="MostPush"/> from <paramref name="rawDeltas"/>.
        /// </summary>
        public void Apply(MeshSnapshot body, Vector3[] bodyDelta, Vector3[] deltas, Vector3[] rawDeltas, ReFitReport report, string label)
        {
            var original = (Vector3[])deltas.Clone();
            int corrected = 0;
            var corrections = new Vector3[deltas.Length];
            var weights = new float[deltas.Length];
            float residual = 0;
            // Clearance of the support most at risk of clipping (RisksClipping); infinite when none is.
            float clipping = float.PositiveInfinity;
            var limits = BuildLimits(original, bodyDelta != null);
            var positions = new Vector3[deltas.Length];
            for (int iteration = 0; iteration < 48; iteration++)
            {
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
                    float safety = bodyDelta != null ? s.signedGap : Room(s.gap);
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
                    float safety = bodyDelta != null ? s.signedGap : Room(s.gap);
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
                    if (weights[g] > 0) deltas[g] = Within(deltas[g] + corrections[g] / weights[g], rawDeltas[g]);
                // Spread support over the local fabric rather than stretching a short seam edge.
                // Leave the final passes unsmoothed so diffusion cannot be the last collision operation.
                if (iteration < 40 && iteration % 4 == 3)
                {
                    var field = new Vector3[deltas.Length];
                    for (int g = 0; g < field.Length; g++) field[g] = deltas[g] - original[g];
                    DeltaField.Smooth(field, adjacency, bodyDelta == null ? FittedSpreadIterations : SpreadIterations, bodyDelta == null ? FittedSpreadStrength : SpreadStrength);
                    for (int g = 0; g < field.Length; g++)
                        deltas[g] = protectedGroups[g] ? original[g] : Within(original[g] + field[g], rawDeltas[g]);
                }
                residual = worst;
                clipping = closest;
                Regularize(deltas, original, bodyDelta != null, limits);
                if (worst <= .0001f && iteration >= 40) break;
            }
            float max = 0;
            FollowDetails(deltas, original);
            FollowPieces(deltas, original);
            residual = 0;
            clipping = float.PositiveInfinity;
            foreach (var s in supports)
            {
                if (bodyDelta != null && bodyDelta[s.vertex].sqrMagnitude < 1e-10f) continue;
                var a = basis[s.a] + deltas[s.a]; var b = basis[s.b] + deltas[s.b]; var c = basis[s.c] + deltas[s.c];
                var n = MeshSnapshot.Unit(Vector3.Cross(b - a, c - a));
                if (Vector3.Dot(n, body.worldNormals[s.vertex]) < .35f) continue;
                var skin = body.worldVertices[s.vertex] + (bodyDelta != null ? bodyDelta[s.vertex] : Vector3.zero);
                float safety = bodyDelta != null ? s.signedGap : Room(s.gap);
                float shortfall = safety - Vector3.Dot(a*s.bary.x + b*s.bary.y + c*s.bary.z - skin, n);
                residual = Mathf.Max(residual, shortfall);
                if (RisksClipping(shortfall, safety - shortfall)) clipping = Mathf.Min(clipping, safety - shortfall);
            }
            for (int g = 0; g < deltas.Length; g++) max = Mathf.Max(max, (deltas[g] - original[g]).magnitude);
            report?.Info("surface-coverage", $"{label}: {supports.Count} supports on {garmentName}, {corrected} constraint corrections, maximum coverage " +
                $"correction {max * 1000:F3}mm, last support residual {residual * 1000:F3}mm short of the targeted clearance. Support residual is not a full mesh-intersection test.");
            if (clipping < ClipTolerance)
                report?.Warn("surface-coverage-limited", LimitedWarning(label, garmentName, clipping));
        }

        // The room kept over the garment at a support: its gap as authored, or its gap but at least the clearance.
        private float Room(float gap) => ordered ? gap : Mathf.Max(LayerClearance, gap);

        private static Vector3 Within(Vector3 value, Vector3 raw) => raw + Vector3.ClampMagnitude(value - raw, MostPush);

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
            CarryDetails(triangles, adjacency, basis, carried, inPiece, inPiece,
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
            CarryDetails(triangles, adjacency, basis, moved, tubes, rings,
                t => !protectedGroups[triangles[t * 3]] && !protectedGroups[triangles[t * 3 + 1]] && !protectedGroups[triangles[t * 3 + 2]]);
            for (int g = 0; g < deltas.Length; g++) if (tubes[g]) deltas[g] = original[g] + moved[g];
        }

        // A closed detail (a zipper pull, a button) rides with the moved fabric nearest to it as one rigid piece. A closed
        // ring (a belt, a collar, a bracelet) goes around the body: each part of it follows the fabric under that part,
        // smoothed along the ring so it stays whole. Carried whole by the largest push, a belt slid forward over a grown belly
        // and its back half sank into the body.
        private const int RingPasses = 4;

        /// <summary>
        /// Moves the details (<paramref name="details"/>) with the fabric nearest to them: by <paramref name="push"/>, the
        /// fabric's displacement per group, set in place for the details' groups.
        /// </summary>
        /// <param name="triangles">The fabric's triangles by group, over <paramref name="basis"/> (positions by group).</param>
        /// <param name="rings">Groups of closed rings (<see cref="ReFitTubeField"/>): a detail with one follows along itself.</param>
        /// <param name="fabric">The triangles a detail may follow.</param>
        private static void CarryDetails(int[] triangles, List<int>[] adjacency, Vector3[] basis, Vector3[] push, bool[] details, bool[] rings,
            Func<int, bool> fabric)
        {
            var visited = new bool[details.Length];
            MeshBvh index = null;
            for (int start = 0; start < details.Length; start++)
            {
                if (!details[start] || visited[start]) continue;
                if (index == null)
                {
                    // A tree of the triangles the details may follow only: what filtering every query by them would find.
                    var include = new bool[triangles.Length / 3];
                    for (int t = 0; t < include.Length; t++) include[t] = fabric(t);
                    index = MeshBvh.Build(basis, triangles, include);
                }
                var members = new List<int>();
                var queue = new Queue<int>(); queue.Enqueue(start); visited[start] = true;
                while (queue.Count > 0)
                {
                    int g = queue.Dequeue(); members.Add(g);
                    foreach (int n in adjacency[g]) if (details[n] && !visited[n]) { visited[n] = true; queue.Enqueue(n); }
                }
                var carried = new Vector3[members.Count];
                var found = new bool[members.Count];
                var carry = Vector3.zero;
                bool ring = false;
                for (int m = 0; m < members.Count; m++)
                {
                    int g = members[m];
                    ring |= rings != null && rings[g];
                    var hit = index.ClosestPoint(basis[g], .04f);
                    if (!hit.Found) continue;
                    int t3 = hit.TriangleOrNone * 3;
                    var d = push[triangles[t3]] * hit.Bary.x + push[triangles[t3 + 1]] * hit.Bary.y + push[triangles[t3 + 2]] * hit.Bary.z;
                    carried[m] = d;
                    found[m] = true;
                    if (d.sqrMagnitude > carry.sqrMagnitude) carry = d;
                }
                if (!ring)
                {
                    foreach (int g in members) push[g] = carry;
                    continue;
                }
                FollowAlong(adjacency, members, carried, found);
                for (int m = 0; m < members.Count; m++) push[members[m]] = carried[m];
            }
        }

        // A ring's carry: parts away from the fabric take it from their neighbours along the ring, then the whole is smoothed
        // over the ring (its cross-sections stay round, its path unkinked).
        private static void FollowAlong(List<int>[] adjacency, List<int> members, Vector3[] carried, bool[] found)
        {
            var member = new Dictionary<int, int>(members.Count);
            for (int m = 0; m < members.Count; m++) member[members[m]] = m;
            var queue = new Queue<int>();
            for (int m = 0; m < members.Count; m++) if (found[m]) queue.Enqueue(m);
            while (queue.Count > 0)
            {
                int m = queue.Dequeue();
                foreach (int n in adjacency[members[m]])
                {
                    if (!member.TryGetValue(n, out int other) || found[other]) continue;
                    found[other] = true;
                    carried[other] = carried[m];
                    queue.Enqueue(other);
                }
            }
            var next = new Vector3[carried.Length];
            for (int pass = 0; pass < RingPasses; pass++)
            {
                for (int m = 0; m < members.Count; m++)
                {
                    var sum = Vector3.zero;
                    int count = 0;
                    foreach (int n in adjacency[members[m]])
                        if (member.TryGetValue(n, out int other)) { sum += carried[other]; count++; }
                    next[m] = count > 0 ? Vector3.Lerp(carried[m], sum / count, .5f) : carried[m];
                }
                Array.Copy(next, carried, carried.Length);
            }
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
