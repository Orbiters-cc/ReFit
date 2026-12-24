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
        // Rounds of finding what the clothing lacks and solving for it, at most: the supports stiffen over the first ones.
        private const int Rounds = 14, RampRounds = 8, RoundSolves = 3, RoundIterations = 25;
        private const float FirstStrength = 30f, SupportStrength = 400f, LeastArea = 2e-5f;
        // How far a push reaches over the fabric, and how taut that is: loose, the edges past a push stand out from it.
        private const double Reach = .03, Tension = 3;
        // Supports this near their room are watched: they hold in a solve that would take the clothing past it.
        private const float Nearby = .004f;
        // A support asks for no more than what the clothing lacked at first and this: more is the fabric turning over it.
        private const float Slack = .004f;
        // A shortfall under this is met; a fabric face turned farther than this from the garment under it is not over it.
        private const float Met = .0001f, Facing = .35f;
        // How far a point may be pushed.
        private const float MostPush = .08f;
        // Clothing deeper than this in the garment under it stands in an opening of it (a collar in a neck), not under its fabric.
        private const float Deepest = .06f;
        // Clothing left short of its targeted clearance clips only inside the surface it covers or this close to it.
        // Farther out it only has less room than the correction aims for: not worth a warning.
        internal const float ClipTolerance = .001f;
        // How far in from the skin the fabric it was paired with is looked for.
        private const float BehindReach = .1f;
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
        private ReFitElasticCloth elastic;
        private float[] area;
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
            var contacts = new VertexSupport?[result.basis.Length];
            Parallel.For(0, result.basis.Length, g =>
            {
                var nearest = bodyIndex.ClosestPoint(result.basis[g], .2f);
                if (!nearest.Found) return;
                var outward = body.BaryNormal(nearest.TriangleOrNone, nearest.Bary);
                var offset = result.basis[g] - nearest.Position;
                var faceNormal = body.FaceNormal(nearest.TriangleOrNone);
                var tangent = offset - faceNormal * Vector3.Dot(offset, faceNormal);
                float authoredGap = authored != null ? AuthoredGap(asset.worldVertices[asset.groupRep[g]], authored, body.triangles, nearest.TriangleOrNone, nearest.Bary) : 0;
                if (authored != null && authoredGap < -AuthoredTolerance) return;
                if (!result.protectedGroups[g] && nearest.Distance <= Deepest && tangent.sqrMagnitude <= .005f * .005f)
                    contacts[g] = new VertexSupport { group = g, triangle = nearest.TriangleOrNone, bary = nearest.Bary,
                        normal = outward, gap = authored != null ? Mathf.Clamp(authoredGap, 0, LayerClearance) : Mathf.Max(0, Vector3.Dot(result.basis[g] - nearest.Position, outward)),
                        signedGap = Vector3.Dot(result.basis[g] - nearest.Position, outward) };
            });
            foreach (var contact in contacts) if (contact.HasValue) result.vertexSupports.Add(contact.Value);
            var cloth = new MeshSnapshot { worldVertices = vertices, triangles = asset.triangles };
            var clothNormals = cloth.CacheFaceNormals();
            var index = MeshSnapshot.BuildIndex(cloth);
            var samples = new Support?[body.worldVertices.Length];
            var enclosed = body.HiddenVertices();
            Parallel.For(0, body.worldVertices.Length, i =>
            {
                // Skin enclosed in another part of the body: the clothing covers that part instead.
                if (enclosed != null && enclosed[i]) return;
                var bodyNormal = body.worldNormals[i];
                // Never search past a nearby opening/lining for a distant outward-facing triangle.
                var facing = SurfaceRules.Facing(clothNormals, bodyNormal, .35f);
                var hit = index.ClosestPoint(body.worldVertices[i], MostPush);
                if (!hit.Found) return;
                if (Vector3.Dot(cloth.FaceNormal(hit.TriangleOrNone), bodyNormal) < .35f)
                {
                    // Look past a thin inward lining only to its immediately adjacent outer fabric.
                    hit = index.ClosestPoint(body.worldVertices[i], Mathf.Min(MostPush, hit.Distance + .005f), facing);
                    if (!hit.Found) return;
                }
                int t = hit.TriangleOrNone * 3;
                int a = asset.groupOfVertex[asset.triangles[t]], b = asset.groupOfVertex[asset.triangles[t + 1]], c = asset.groupOfVertex[asset.triangles[t + 2]];
                if (result.protectedGroups[a] || result.protectedGroups[b] || result.protectedGroups[c]) return;
                var normal = cloth.FaceNormal(hit.TriangleOrNone);
                float gap = Vector3.Dot(hit.Position - body.worldVertices[i], normal);
                // Reject skin beyond an opening instead of extending the hem to cover it.
                var tangent = hit.Position - body.worldVertices[i] - normal * gap;
                if (tangent.sqrMagnitude > .001f * .001f || gap > MostPush || gap < -Deepest) return;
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
            if (result.supports.Count == 0 && result.vertexSupports.Count == 0) return null;
            result.area = ReFitClothFit.SkinArea(body);
            var held = new float[result.basis.Length];
            for (int g = 0; g < held.Length; g++) held[g] = 1f;
            result.elastic = new ReFitElasticCloth(result.basis, result.triangles, result.adjacency, held, new List<ReFitElasticCloth.Tie>(), Reach, Tension);
            return result;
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
            var open = asset.EdgeGroups().uneven;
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
        /// (null), at most <see cref="MostPush"/> from <paramref name="rawDeltas"/>: as one elastic surface (<see cref="ReFitElasticCloth"/>).
        /// </summary>
        public void Apply(MeshSnapshot body, Vector3[] bodyDelta, Vector3[] deltas, Vector3[] rawDeltas, ReFitReport report, string label)
        {
            var original = (Vector3[])deltas.Clone();
            var push = new double[deltas.Length * 3];
            var workspace = new ReFitElasticCloth.Workspace(new Vector3[deltas.Length]);
            var near = new List<ReFitElasticCloth.Contact>();
            var wanting = new List<ReFitElasticCloth.Contact>();
            int corrected = 0;
            var asked = new float?[vertexSupports.Count + supports.Count];
            for (int round = 0; round < Rounds; round++)
            {
                float strength = FirstStrength * Mathf.Pow(SupportStrength / FirstStrength, Mathf.Min(1f, (float)round / RampRounds));
                near.Clear();
                Shortfalls(body, bodyDelta, deltas, (i, a, b, c, bary, normal, missing, over, _) =>
                {
                    var pushed = Pushed(a) * bary.x + Pushed(b) * bary.y + Pushed(c) * bary.z;
                    float amount = Vector3.Dot(pushed, normal) + missing;
                    asked[i] ??= Mathf.Max(0f, amount) + Slack;
                    if (missing <= -Nearby) return;
                    near.Add(new ReFitElasticCloth.Contact { a = a, b = b, c = c, bary = bary, normal = normal, amount = Mathf.Min(amount, asked[i].Value),
                        weight = strength * Mathf.Max(LeastArea, (float)over) });
                });
                if (!near.Exists(s => Wanting(s) > Met)) break;
                for (int k = 0; k < RoundSolves; k++)
                {
                    wanting.Clear();
                    foreach (var s in near) if (Wanting(s) > 0f) wanting.Add(s);
                    corrected = Math.Max(corrected, wanting.Count);
                    elastic.Solve(push, workspace, wanting, RoundIterations);
                }
                for (int g = 0; g < deltas.Length; g++) deltas[g] = rawDeltas[g] + Vector3.ClampMagnitude(original[g] + Pushed(g) - rawDeltas[g], MostPush);
            }
            FollowDetails(deltas, original);
            FollowPieces(deltas, original);
            float max = 0, residual = 0;
            // Clearance of the support most at risk of clipping (RisksClipping); infinite when none is.
            float clipping = float.PositiveInfinity;
            MeshSnapshot fabric = null; MeshBvh fabricIndex = null;
            Shortfalls(body, bodyDelta, deltas, (i, a, b, c, bary, normal, missing, _, room) =>
            {
                if (a == b) return;
                residual = Mathf.Max(residual, missing);
                // Inside the garment before (as made, or as the fit left it for a shape) is not what this left there.
                float clearance = Mathf.Max(room, 0f) - missing;
                if (!RisksClipping(missing, clearance)) return;
                if (clearance < -ClipTolerance)
                {
                    // Inside the plane of the fabric it was paired with is not under the fabric: the two slid apart (a point below
                    // a hem, a shape moving it along the garment), and the plane goes on beyond the fabric.
                    if (!(Behind(supports[i - vertexSupports.Count].vertex) is float depth)) return;
                    clearance = Mathf.Max(clearance, -depth);
                }
                clipping = Mathf.Min(clipping, clearance);
            });
            for (int g = 0; g < deltas.Length; g++) max = Mathf.Max(max, (deltas[g] - original[g]).magnitude);
            report?.Info("surface-coverage", $"{label}: {supports.Count + vertexSupports.Count} supports on {garmentName}, {corrected} of them pushing, maximum coverage " +
                $"correction {report.Metres(max) * 1000:F3}mm, last support residual {report.Metres(residual) * 1000:F3}mm short of the targeted clearance. Support residual is not a full mesh-intersection test.");
            if (clipping < ClipTolerance)
                report?.Limited("surface-coverage-limited", LimitedWarning(label, garmentName, report.Metres(clipping)), -clipping);

            // How deep the clothing lies in from a point of the garment; null where there is none.
            float? Behind(int vertex)
            {
                if (fabric == null)
                {
                    fabric = new MeshSnapshot { worldVertices = basis.Select((p, g) => p + deltas[g]).ToArray(), triangles = triangles };
                    fabric.CacheFaceNormals();
                    fabricIndex = MeshSnapshot.BuildIndex(fabric);
                }
                var normal = body.worldNormals[vertex];
                var hit = fabricIndex.Ray(body.worldVertices[vertex] + (bodyDelta != null ? bodyDelta[vertex] : Vector3.zero), -normal, BehindReach, true,
                    SurfaceRules.Facing(fabric.FaceNormals, normal, Facing));
                return hit.Found ? hit.Distance : (float?)null;
            }

            Vector3 Pushed(int g) => new Vector3((float)push[3 * g], (float)push[3 * g + 1], (float)push[3 * g + 2]);

            float Wanting(in ReFitElasticCloth.Contact s) => s.amount - Vector3.Dot(Pushed(s.a) * s.bary.x + Pushed(s.b) * s.bary.y + Pushed(s.c) * s.bary.z, s.normal);
        }

        private delegate void Shortfall(int support, int a, int b, int c, Vector3 bary, Vector3 normal, float missing, double area, float room);

        // What the clothing lacks of its room at each support: along the garment's own way out at the clothing's points, along the
        // clothing's at the garment's.
        // Dense samples of the garment constrain the inside of the clothing's faces; the clothing's points additionally catch
        // deep penetrations and folded cuffs whose faces no longer turn from the garment.
        private void Shortfalls(MeshSnapshot body, Vector3[] bodyDelta, Vector3[] deltas, Shortfall found)
        {
            for (int i = 0; i < vertexSupports.Count; i++)
            {
                var s = vertexSupports[i];
                int a = body.triangles[s.triangle * 3], b = body.triangles[s.triangle * 3 + 1], c = body.triangles[s.triangle * 3 + 2];
                var motion = bodyDelta == null ? Vector3.zero : bodyDelta[a] * s.bary.x + bodyDelta[b] * s.bary.y + bodyDelta[c] * s.bary.z;
                if (bodyDelta != null && motion.sqrMagnitude < 1e-10f) continue;
                var skin = body.worldVertices[a] * s.bary.x + body.worldVertices[b] * s.bary.y + body.worldVertices[c] * s.bary.z + motion;
                // Shapes are additive: each keeps the clearance the fit has, and does not repair it again.
                float room = bodyDelta != null ? s.signedGap : Room(s.gap);
                found(i, s.group, s.group, s.group, new Vector3(1f, 0f, 0f), s.normal, room - Vector3.Dot(basis[s.group] + deltas[s.group] - skin, s.normal), elastic.area[s.group], room);
            }
            for (int i = 0; i < supports.Count; i++)
            {
                var s = supports[i];
                if (bodyDelta != null && bodyDelta[s.vertex].sqrMagnitude < 1e-10f) continue;
                // The fabric found over it at first stays its own: the nearest face as it moves can be the other leg's or a lining's.
                var a = basis[s.a] + deltas[s.a]; var b = basis[s.b] + deltas[s.b]; var c = basis[s.c] + deltas[s.c];
                var over = MeshSnapshot.Unit(Vector3.Cross(b - a, c - a));
                if (Vector3.Dot(over, body.worldNormals[s.vertex]) < Facing) continue;
                var skin = body.worldVertices[s.vertex] + (bodyDelta != null ? bodyDelta[s.vertex] : Vector3.zero);
                float room = bodyDelta != null ? s.signedGap : Room(s.gap);
                float clearance = Vector3.Dot(a * s.bary.x + b * s.bary.y + c * s.bary.z - skin, over);
                found(vertexSupports.Count + i, s.a, s.b, s.c, s.bary, over, room - clearance, area[s.vertex], room);
            }
        }

        // The room kept over the garment at a support: its gap as authored, or its gap but at least the clearance.
        private float Room(float gap) => ordered ? gap : Mathf.Max(LayerClearance, gap);

        /// <summary>
        /// A support the bounded correction left at risk of clipping: still short of its targeted clearance, and inside the
        /// surface it covers or within <see cref="ClipTolerance"/> of it. Short of the targeted room alone, cloth farther out
        /// only fits closer than intended.
        /// </summary>
        internal static bool RisksClipping(float shortfall, float clearance) => shortfall > ShortTolerance && clearance < ClipTolerance;

        /// <param name="clearance">The support most at risk: its signed distance out of <paramref name="surface"/>, on the avatar.</param>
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
    }
}
