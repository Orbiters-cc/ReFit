using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using Orbiters.Toolkit.Meshes;

namespace Orbiters.ReFit
{
    // The drape: the clothing takes the motion of the skin under it as one elastic surface (ReFitElasticCloth), held out of the
    // skin it covers by contacts found where it lies and solved together with it, a few times over.
    internal sealed partial class ReFitClothFit
    {
        // Rounds of finding the contacts and solving with them; a contact met to this much is met.
        private const int Rounds = 14;
        private const float Met = .0002f, Release = .0003f;
        private const int FirstIterations = 600, RoundIterations = 160;
        // How far the skin's hold on the fabric's motion reaches, and how unlike (metres) the motions of the skin around a point
        // are when it follows them half as much.
        private const float HoldReach = .04f, Disagreement = .008f, LeastTrust = .02f;
        // Contacts: how far a point of the fabric may lie under its skin, how far out of the skin its fabric is looked for.
        private const float SunkReach = .08f;
        // A contact asks for no more than the skin moved otherwise than the fabric, and this much: more is other skin or other fabric.
        private const float Slack = .004f;
        // Coarse fabric sags into covered skin this far between its vertices.
        private const float Sag = .004f;
        // A contact's stiffness per area of fabric or skin, and the least of one.
        private const float ContactStrength = 3000f, LeastContact = .3f;
        // Clothing made for another body and resized onto this one keeps at least this over the skin.
        private const float ResizedClearance = .002f;
        // Fabric lying on other fabric of the clothing within this moves with it.
        private const float TieReach = .012f;
        // Resized clothing covers the skin that came through it farther than this along the fabric from its hems.
        private const float HemBand = .01f;

        /// <summary>The clothing was made for another body and resized onto the source: skin through it there is covered too.</summary>
        public bool resized;
        /// <summary>The target's triangle region masks: fabric of one limb is not held out by another.</summary>
        public int[] targetMasks;

        // A point of the fabric kept out of the skin: a group, or the middle of a triangle.
        private struct FabricPoint
        {
            public int a, b, c;
            public Vector3 bary;
            // Out of the skin it was made over, there and on the target; the regions of skin it may lie on (0: any).
            public Vector3 madeOut, outward;
            public int mask;
            public float area;
            // The least gap over the skin: its room, or less where it was made closer; what the clothing as made lacks of it.
            public float gap, lack;
            // The motion of the skin it was made over, and how far that skin lies from the target's.
            public Vector3 motion;
            public float apart;
        }

        private ReFitElasticCloth elastic;
        private FabricPoint[] points;
        private MeshBvh solidIndex;
        private float[] skinArea, skinGap, skinLack, shapeGaps, shapeLack;
        private int[] skinMask;
        private Vector3[] authored;

        // ------------------------------------------------------------------
        // Setting up
        // ------------------------------------------------------------------

        // The elastic clothing: how much each group's motion is trusted, what lies on what.
        private void BuildElastic(MeshSnapshot authoredSurface, MeshBvh authoredIndex, MeshBvh sourceIndex, int[][] samples, float[][] weights,
            Vector3[] skinMotion, float[] skinTrust, Vector3[] wish)
        {
            var trust = new float[groupCount];
            Parallel.For(0, groupCount, g =>
            {
                var nearest = sourceIndex.ClosestPoint(authored[g], MaxReach);
                float distance = (nearest.Found ? nearest.Distance : MaxReach) / HoldReach;
                float apart = 0f, reached = 0f;
                for (int k = 0; k < samples[g].Length; k++)
                {
                    apart += weights[g][k] * (skinMotion[samples[g][k]] - wish[g]).sqrMagnitude;
                    reached += weights[g][k] * skinTrust[samples[g][k]];
                }
                trust[g] = Mathf.Max(LeastTrust, reached / ((1f + distance * distance) * (1f + apart / (Disagreement * Disagreement))));
            });
            elastic = new ReFitElasticCloth(authored, groupTriangles, adjacency, trust, Ties(authoredSurface, authoredIndex));
        }

        // Each group of a separate piece, and of a lining, tied to the fabric it lies on.
        private List<ReFitElasticCloth.Tie> Ties(MeshSnapshot surface, MeshBvh index)
        {
            var piece = new int[groupCount];
            for (int g = 0; g < groupCount; g++) piece[g] = -1;
            var stack = new Stack<int>();
            int pieces = 0;
            for (int g = 0; g < groupCount; g++)
            {
                if (piece[g] >= 0) continue;
                piece[g] = pieces;
                stack.Push(g);
                while (stack.Count > 0)
                    foreach (int other in adjacency[stack.Pop()])
                        if (piece[other] < 0) { piece[other] = pieces; stack.Push(other); }
                pieces++;
            }
            var pieceOfTriangle = new int[groupTriangles.Length / 3];
            for (int t = 0; t < pieceOfTriangle.Length; t++) pieceOfTriangle[t] = piece[groupTriangles[t * 3]];
            var found = new ReFitElasticCloth.Tie[groupCount];
            Parallel.For(0, groupCount, g =>
            {
                var other = index.ClosestPoint(authored[g], TieReach, TriangleRule.All.Labelled(pieceOfTriangle, null, piece[g]));
                var lining = index.ClosestPoint(authored[g], TieReach, SurfaceRules.Facing(surface.FaceNormals, -surface.worldNormals[g], .5f));
                var hit = other.Found && (!lining.Found || other.Distance <= lining.Distance) ? other : lining;
                if (!hit.Found) return;
                int t = hit.TriangleOrNone * 3;
                int a = groupTriangles[t], b = groupTriangles[t + 1], c = groupTriangles[t + 2];
                if (a == g || b == g || c == g) return;
                float near = 1f - hit.Distance / TieReach;
                found[g] = new ReFitElasticCloth.Tie { group = g, a = a, b = b, c = c, bary = hit.Bary, strength = near };
            });
            var ties = new List<ReFitElasticCloth.Tie>();
            foreach (var tie in found) if (tie.strength > 0f) ties.Add(tie);
            return ties;
        }

        // The points of the fabric over the skin they were made on, and the room each keeps.
        private void BuildPoints(SurfaceBinding[] bindings, MeshSnapshot source, MeshBvh sourceIndex, int[] sourceMasks, MeshSnapshot registered,
            MeshBvh targetIndex)
        {
            var made = new FabricPoint[groupCount + groupTriangles.Length / 3];
            var known = new bool[made.Length];
            float least = resized ? ResizedClearance : MinClearance;
            void Finish(int i, Vector3 at)
            {
                ref var p = ref made[i];
                float gap = Gap(at, p.madeOut, p.mask, source, sourceIndex, sourceMasks, out _, out _, out bool over);
                // Resized clothing deeper in its body than looked for comes out of it all the same.
                if (!over && !resized) return;
                if (!over) gap = -SunkReach;
                p.gap = resized ? Mathf.Clamp(gap, least, MaxClearance) : Mathf.Min(gap, MaxClearance);
                p.lack = Mathf.Max(0f, p.gap - gap);
                known[i] = true;
            }
            Parallel.For(0, groupCount, g =>
            {
                if (bindings == null || !bindings[g].valid || detailOf[g] >= 0 && details[detailOf[g]].Count < 3) return;
                int t = bindings[g].triangle;
                made[g] = new FabricPoint { a = g, b = g, c = g, bary = new Vector3(1f, 0f, 0f), madeOut = source.BaryNormal(t, bindings[g].bary),
                    outward = registered.BaryNormal(t, bindings[g].bary), mask = LimbMask(sourceMasks != null ? sourceMasks[t] : 0), area = (float)elastic.area[g] };
                var laid = registered.BaryPoint(t, bindings[g].bary);
                made[g].motion = laid - source.BaryPoint(t, bindings[g].bary);
                var on = targetIndex.ClosestPoint(laid, MaxReach);
                made[g].apart = on.Found ? on.Distance : MaxReach;
                Finish(g, authored[g]);
            });
            Parallel.For(0, groupTriangles.Length / 3, t =>
            {
                int a = groupTriangles[t * 3], b = groupTriangles[t * 3 + 1], c = groupTriangles[t * 3 + 2];
                if (!known[a] || !known[b] || !known[c]) return;
                Vector3 madeOut = made[a].madeOut + made[b].madeOut + made[c].madeOut, outward = made[a].outward + made[b].outward + made[c].outward;
                // Across a fold of the body, the middle lies on neither side.
                if (madeOut.magnitude < 2f || outward.magnitude < 2f) return;
                int i = groupCount + t;
                made[i] = new FabricPoint { a = a, b = b, c = c, bary = new Vector3(1f / 3f, 1f / 3f, 1f / 3f), madeOut = madeOut.normalized, outward = outward.normalized,
                    mask = made[a].mask & made[b].mask & made[c].mask, motion = (made[a].motion + made[b].motion + made[c].motion) / 3f,
                    apart = Mathf.Max(made[a].apart, Mathf.Max(made[b].apart, made[c].apart)), area = Vector3.Cross(authored[b] - authored[a], authored[c] - authored[a]).magnitude * .5f };
                Finish(i, (authored[a] + authored[b] + authored[c]) / 3f);
            });
            var list = new List<FabricPoint>();
            for (int i = 0; i < made.Length; i++) if (known[i]) list.Add(made[i]);
            points = list.ToArray();
        }

        // The regions fabric over skin of these may lie on: of a limb, that limb and the torso, never another limb.
        private static int LimbMask(int mask)
        {
            int torso = SurfaceBindingSolver.RegionMask(BodyRegion.Torso);
            return mask == 0 || (mask & torso) != 0 ? 0 : mask | torso;
        }

        // How far a point lies over the skin turned as outward (negative: under it), and the way out; over: it is over that skin or
        // straight under it, not past its edge.
        private static float Gap(Vector3 point, Vector3 outward, int mask, MeshSnapshot body, MeshBvh index, int[] masks, out Vector3 normal, out Vector3 skin,
            out bool over, int seed = -1)
        {
            var hit = index.ClosestPoint(point, SunkReach, SurfaceRules.Facing(body.FaceNormals, outward, .2f, mask, masks), seed);
            normal = outward;
            skin = point;
            over = hit.Found;
            if (!hit.Found) return 0f;
            skin = hit.Position;
            normal = body.BaryNormal(hit.TriangleOrNone, hit.Bary);
            var offset = point - skin;
            float height = Vector3.Dot(offset, normal), distance = hit.Distance;
            if (height >= 0f) return distance;
            // Under the skin the nearest point is straight out; elsewhere it is the edge of the skin looked at.
            if (-height < distance * .8f && distance > .001f) { over = false; return 0f; }
            if (distance > .001f) normal = -offset / distance;
            return -distance;
        }

        // The skin of a body fabric is held out of: the covered skin, or for resized clothing all but the parts of their own the
        // source lacks (fluff, horns).
        private void BuildSolid(MeshSnapshot target, bool[] main, bool[] unmatched, bool[] covered)
        {
            var solidTriangles = new bool[target.triangles.Length / 3];
            skinArea = new float[target.worldVertices.Length];
            skinMask = new int[skinArea.Length];
            for (int t = 0; t < solidTriangles.Length; t++)
            {
                int a = target.triangles[t * 3], b = target.triangles[t * 3 + 1], c = target.triangles[t * 3 + 2];
                solidTriangles[t] = Solid(a) && Solid(b) && Solid(c);
                float third = Vector3.Cross(target.worldVertices[b] - target.worldVertices[a], target.worldVertices[c] - target.worldVertices[a]).magnitude / 6f;
                skinArea[a] += third; skinArea[b] += third; skinArea[c] += third;
                if (targetMasks == null) continue;
                skinMask[a] |= targetMasks[t]; skinMask[b] |= targetMasks[t]; skinMask[c] |= targetMasks[t];
            }
            solidIndex = MeshSnapshot.BuildIndex(target, solidTriangles);
            bool Solid(int v) => resized ? main[v] || !unmatched[v] : covered[v];
        }

        // Skin through the clothing as made, meant to be under it: fabric turned its way lies straight beneath it, away from a hem.
        private bool Sunk(Vector3 point, Vector3 up, MeshSnapshot fabric, MeshBvh index, float[] hem)
        {
            var hit = index.Ray(point - up * .0005f, -up, NearReach, true, SurfaceRules.Facing(fabric.FaceNormals, up, Facing));
            if (!hit.Found) return false;
            int t = hit.TriangleOrNone * 3;
            return hem[groupTriangles[t]] * hit.Bary.x + hem[groupTriangles[t + 1]] * hit.Bary.y + hem[groupTriangles[t + 2]] * hit.Bary.z > HemBand;
        }

        // How far along the fabric each group is from an open edge, up to twice HemBand.
        private float[] HemDistance()
        {
            var uses = new Dictionary<(int, int), int>();
            for (int t = 0; t + 2 < groupTriangles.Length; t += 3)
                for (int k = 0; k < 3; k++)
                {
                    int a = groupTriangles[t + k], b = groupTriangles[t + (k + 1) % 3];
                    var key = (Math.Min(a, b), Math.Max(a, b));
                    uses[key] = uses.TryGetValue(key, out int n) ? n + 1 : 1;
                }
            var distance = new float[groupCount];
            for (int g = 0; g < groupCount; g++) distance[g] = 2f * HemBand;
            var queue = new Queue<int>();
            foreach (var pair in uses)
            {
                if (pair.Value != 1) continue;
                if (distance[pair.Key.Item1] > 0f) { distance[pair.Key.Item1] = 0f; queue.Enqueue(pair.Key.Item1); }
                if (distance[pair.Key.Item2] > 0f) { distance[pair.Key.Item2] = 0f; queue.Enqueue(pair.Key.Item2); }
            }
            while (queue.Count > 0)
            {
                int g = queue.Dequeue();
                foreach (int n in adjacency[g])
                {
                    float d = distance[g] + (authored[g] - authored[n]).magnitude;
                    if (d < distance[n]) { distance[n] = d; queue.Enqueue(n); }
                }
            }
            return distance;
        }

        // ------------------------------------------------------------------
        // The solve
        // ------------------------------------------------------------------

        /// <summary>
        /// The displacement from <paramref name="basis"/> closest to <paramref name="wish"/> that keeps the fabric's points at their
        /// gaps over <paramref name="body"/> and the covered skin under the fabric.
        /// </summary>
        /// <param name="gaps">Per point of the fabric, the least gap; <paramref name="skinGaps"/>: per skin candidate.</param>
        /// <param name="lacks">Per point, how much of its gap <paramref name="basis"/> lacks over the body as it was, <paramref name="skinLacks"/>
        /// per candidate; the motions: of the skin under each point and of each candidate. A contact asking for more is not one.</param>
        private Vector3[] Drape(Vector3[] basis, Vector3[] wish, MeshSnapshot body, MeshBvh bodyIndex, int[] candidates, float[] gaps, float[] skinGaps,
            float[] lacks, float[] skinLacks, Vector3[] pointMotion, Vector3[] skinMotion, ReFitReport report, string label, Action<float> progress)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var move = new double[groupCount * 3];
            for (int g = 0; g < groupCount; g++) { move[3 * g] = wish[g].x; move[3 * g + 1] = wish[g].y; move[3 * g + 2] = wish[g].z; }
            var contacts = new List<ReFitElasticCloth.Contact>();
            int iterations = elastic.Solve(move, wish, contacts, FirstIterations);
            var position = new Vector3[groupCount];
            var surface = MeshSnapshot.FromWorld(basis, groupTriangles, false);
            MeshBvh index = null;
            var fabricContacts = new ReFitElasticCloth.Contact[points.Length];
            var skinContacts = new ReFitElasticCloth.Contact[candidates.Length];
            var fabricHeld = new bool[points.Length];
            var skinHeld = new bool[candidates.Length];
            long queryMs = 0, solveMs = watch.ElapsedMilliseconds;
            float deepest = 0f, worst = 0f;
            int round = 0;
            for (; round < Rounds; round++)
            {
                cancellation.ThrowIfCancellationRequested();
                watch.Restart();
                Place();
                if (index == null) index = MeshSnapshot.BuildIndex(surface); else index.Refit(surface.worldVertices);
                worst = FindContacts();
                if (round == 0) deepest = worst;
                queryMs += watch.ElapsedMilliseconds;
                if (worst <= Met) break;
                watch.Restart();
                iterations += elastic.Solve(move, wish, contacts, RoundIterations);
                solveMs += watch.ElapsedMilliseconds;
                progress?.Invoke((round + 1f) / Rounds);
            }
            var result = new Vector3[groupCount];
            for (int g = 0; g < groupCount; g++) result[g] = new Vector3((float)move[3 * g], (float)move[3 * g + 1], (float)move[3 * g + 2]);
            MoveAsOne(basis, result);
            report?.Info("cloth-fit-drape", $"Draped {label}: the skin came {deepest * 1000f:0.0} mm through at most, {worst * 1000f:0.0} mm after {round} rounds with " +
                                            $"{contacts.Count} contacts ({iterations} iterations: solving {solveMs} ms, contacts {queryMs} ms; {groupCount} fabric points, {candidates.Length} skin points).");
            return result;

            void Place()
            {
                for (int g = 0; g < groupCount; g++)
                    position[g] = basis[g] + new Vector3((float)move[3 * g], (float)move[3 * g + 1], (float)move[3 * g + 2]);
                surface.worldVertices = position;
                surface.CacheFaceNormals();
            }

            // The contacts wanting: the deepest shortfall.
            float FindContacts()
            {
                var bodyNormals = body.KnownFaceNormals();
                Parallel.For(0, points.Length, i =>
                {
                    ref var p = ref points[i];
                    fabricContacts[i].weight = 0f;
                    var at = position[p.a] * p.bary.x + position[p.b] * p.bary.y + position[p.c] * p.bary.z;
                    float gap = Gap(at, p.outward, p.mask, body, bodyIndex, targetMasks, out var normal, out var skin, out bool over);
                    float missing = gaps[i] - gap;
                    var moved = Displaced(p.a) * p.bary.x + Displaced(p.b) * p.bary.y + Displaced(p.c) * p.bary.z;
                    if (missing > lacks[i] + Slack + (pointMotion[i] - moved).magnitude) { fabricHeld[i] = false; return; }
                    fabricHeld[i] = over && missing > (fabricHeld[i] ? -Release : 0f);
                    if (!fabricHeld[i]) return;
                    fabricContacts[i] = Hold(p.a, p.b, p.c, p.bary, normal, Vector3.Dot(skin, normal) + gaps[i], p.area);
                });
                Parallel.For(0, candidates.Length, c =>
                {
                    int t = candidates[c];
                    skinContacts[c].weight = 0f;
                    var skin = body.worldVertices[t];
                    var normal = body.worldNormals[t];
                    bool held = skinHeld[c];
                    skinHeld[c] = false;
                    var facing = SurfaceRules.Facing(surface.FaceNormals, normal, Facing);
                    if (index.Ray(skin + normal * (skinGaps[c] + (held ? Release : 0f)), normal, CoverReach, true, facing).Found) return;
                    var hit = index.Ray(skin + normal * (MaxClearance + Release), -normal, NearReach, true, facing);
                    if (!hit.Found) return;
                    // Past the other side of a limb is not under this skin.
                    if (hit.Distance > .01f && bodyIndex.Ray(skin - normal * .001f, -normal, hit.Distance, true, SurfaceRules.Against(bodyNormals, normal)).Found) return;
                    int k = hit.TriangleOrNone * 3;
                    int a = groupTriangles[k], b = groupTriangles[k + 1], d = groupTriangles[k + 2];
                    if (regions != null && skinMask[t] != 0)
                    {
                        int over = SurfaceBindingSolver.RegionMask(regions[a]) | SurfaceBindingSolver.RegionMask(regions[b]) | SurfaceBindingSolver.RegionMask(regions[d]);
                        if (over != 0 && LimbMask(over) != 0 && (LimbMask(over) & skinMask[t]) == 0) return;
                    }
                    var moved = Displaced(a) * hit.Bary.x + Displaced(b) * hit.Bary.y + Displaced(d) * hit.Bary.z;
                    if (skinGaps[c] + hit.Distance - MaxClearance - Release > skinLacks[c] + Slack + (skinMotion[c] - moved).magnitude) return;
                    skinHeld[c] = true;
                    skinContacts[c] = Hold(a, b, d, hit.Bary, normal, Vector3.Dot(skin, normal) + skinGaps[c], skinArea[t]);
                });
                contacts.Clear();
                float most = 0f;
                Collect(fabricContacts);
                Collect(skinContacts);
                return most;

                void Collect(ReFitElasticCloth.Contact[] from)
                {
                    foreach (var contact in from)
                    {
                        if (contact.weight <= 0f) continue;
                        contacts.Add(contact);
                        var at = Displaced(contact.a) * contact.bary.x + Displaced(contact.b) * contact.bary.y + Displaced(contact.c) * contact.bary.z;
                        most = Mathf.Max(most, contact.amount - Vector3.Dot(at, contact.normal));
                    }
                }
            }

            Vector3 Displaced(int g) => position[g] - basis[g];

            // The contact keeping a point of the fabric at least this far along normal.
            ReFitElasticCloth.Contact Hold(int a, int b, int c, Vector3 bary, Vector3 normal, float along, float over) => new ReFitElasticCloth.Contact
            {
                a = a, b = b, c = c, bary = bary, normal = normal, weight = Mathf.Max(LeastContact, ContactStrength * over),
                amount = along - Vector3.Dot(basis[a] * bary.x + basis[b] * bary.y + basis[c] * bary.z, normal),
            };
        }

        // The gap each point of the fabric has at positions (its own least gap at most): what a shape keeps.
        private float[] Gaps(Vector3[] position, MeshSnapshot body, MeshBvh index)
        {
            var gaps = new float[points.Length];
            shapeLack = new float[points.Length];
            Parallel.For(0, gaps.Length, i =>
            {
                ref var p = ref points[i];
                float gap = Gap(position[p.a] * p.bary.x + position[p.b] * p.bary.y + position[p.c] * p.bary.z, p.outward, p.mask, body, index, targetMasks,
                    out _, out _, out bool over);
                // Over no skin on the target: its gap is not known, no shape holds it.
                gaps[i] = over ? Mathf.Min(gap, p.gap) : float.NegativeInfinity;
            });
            return gaps;
        }

        // How far the fabric straight out of skin is to lie over it (less than its room, down to negative, where the skin comes
        // through coarse fabric); lack: what it has less than that. False: no fabric lies over it there.
        private bool SkinGap(Vector3 point, Vector3 up, MeshSnapshot fabric, MeshBvh index, bool sunk, out float gap, out float lack)
        {
            gap = resized ? ResizedClearance : MinClearance;
            lack = 0f;
            var facing = SurfaceRules.Facing(fabric.FaceNormals, up, Facing);
            if (index.Ray(point + up * gap, up, CoverReach, true, facing).Found) return true;
            var hit = index.Ray(point + up * gap, -up, NearReach, true, facing);
            if (!hit.Found) return false;
            if (sunk || resized && hit.Distance < gap + Sag) { lack = hit.Distance; return true; }
            gap -= hit.Distance;
            return gap > -Sag;
        }

        // The skin whose fabric straight out of it is known, of these, with its gap and lack.
        private int[] SkinGaps(int[] candidates, Vector3[] at, Vector3[] up, bool[] sunk, MeshSnapshot fabric, MeshBvh index)
        {
            var known = new bool[candidates.Length];
            float[] gaps = new float[known.Length], lacks = new float[known.Length];
            Parallel.For(0, known.Length, c =>
            {
                int t = candidates[c];
                known[c] = SkinGap(at[t], up[t], fabric, index, sunk != null && sunk[t], out gaps[c], out lacks[c]);
            });
            int[] Kept() { var kept = new List<int>(); for (int c = 0; c < known.Length; c++) if (known[c]) kept.Add(c); return kept.ToArray(); }
            var keep = Kept();
            skinGap = Array.ConvertAll(keep, c => gaps[c]);
            skinLack = Array.ConvertAll(keep, c => lacks[c]);
            return Array.ConvertAll(keep, c => candidates[c]);
        }
    }
}
