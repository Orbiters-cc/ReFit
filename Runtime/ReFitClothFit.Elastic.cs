using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using Orbiters.Toolkit.Meshes;

namespace Orbiters.ReFit
{
    // The drape: the clothing takes the motion of the skin under it as one elastic surface (ReFitElasticCloth), held out of the
    // skin it covers by contacts found where it lies and solved together with it, a few times over.
    internal sealed partial class ReFitClothFit
    {
        // Rounds of finding the contacts and solving with them, at most; the contacts stiffen over the first ones. Done once only
        // this share of the points lacks more than Met of its room.
        private const int Rounds = 14, RampRounds = 8;
        // How closely the fabric follows the motion asked of it; the reach of a push over it in the first rounds, and in those after,
        // which take it back by Settled of what the first pushed it off that motion, as far as the contacts let it.
        // (Nearer than FollowTolerance of it the solve moves nothing that can be seen.)
        private const double FollowTolerance = 1e-3;
        private const double FollowReach = .03, WideReach = .08, FineReach = .03;
        private const int WideRounds = 8, FollowPasses = 3, AgainRounds = 2;
        private const float Settled = .5f;
        // What the first rounds leave a contact lacking beyond this is no bump under the fabric but skin at odds with other skin.
        private const float FineMost = .014f;
        // The room a body shape leaves over its skin, of what it had: more by this share of how far the skin moves past the
        // fabric's own motion, up to a most.
        private const float MostShapeRoom = .008f, ShapeRoom = .0015f, ShapeShare = .2f;
        private const float Met = .001f, MetShare = .0005f;
        private const int FollowIterations = 300, RoundIterations = 25, RoundSolves = 3;
        // Points this near their contact are watched: they hold in a solve that would take them past it.
        private const float Nearby = .004f;
        // How far the skin's hold on the fabric's motion reaches, and how unlike (metres) the motions of the skin around a point
        // are when it follows them half as much. UnknownTrust: of resized fabric over no skin of its own.
        private const float HoldReach = .04f, Disagreement = .008f, LeastTrust = .02f, UnknownTrust = .001f;
        // A motion is trusted less the more it differs from the motions around it, averaged this many times over the neighbours.
        private const int AroundPasses = 4;
        private const int LiftPasses = 4, UpPasses = 2;
        // Skin is inside the body where the first surface out of it within this, straight and tilted, is met from behind.
        private const float EnclosedReach = .4f;
        // A triangle (its doubled area, squared) this small is shrunk away.
        private const float Shrunk = 1e-14f;
        // Resized clothing lies at most this deep in the body it was resized onto: deeper is another limb's fabric. Skin through
        // it is its own when the skin the fabric belongs over lies within SamePlace and this share of the depth.
        private const float MostSunk = .065f, OwnShare = .3f;
        // A part of the body the source lacks is this thick at least (thinner: fluff). Fabric turned as its skin (dot) comes out
        // of it, and covers its skin where it came out this far.
        private const float FluffThickness = .05f, BulgeFacing = .5f, RaisedLeast = .01f;
        // Contacts: how far a point of the fabric may lie under its skin, how far out of the skin its fabric is looked for.
        private const float SunkReach = .08f;
        // A contact asks the fabric for no more than the motion of its skin, what the fabric lacked of its room as made, and this
        // much: more is other skin or other fabric. Fabric sliding along the skin adds this part of the slide, up to a limit.
        private const float Slack = .004f, SlideShare = .25f, MostSlide = .01f;
        // How far under covered skin its fabric is looked for.
        private const float DeepReach = .15f;
        // Skin is held under the fabric that covered it, and fabric over the skin it lay on, not farther than this from there (more as
        // the fabric slides, and by this share of how far it was raised).
        private const float SamePlace = .03f, OffShare = .7f;
        // Skin the target has more of counts as covered with its fabric up to this far beneath it (deeper, where the fabric is raised).
        private const float GrownSunk = .06f;
        // Coarse fabric sags into covered skin this far between its vertices.
        private const float Sag = .004f;
        // A contact's stiffness per area of fabric or skin, and the least of one; of a small piece, which moves as one.
        private const float FirstStrength = 30f, ContactStrength = 400f, LeastArea = 2e-5f;
        // Clothing made for another body and resized onto this one keeps at least this over the skin.
        private const float ResizedClearance = .002f;
        // Over the legs it keeps more: crouching and sitting bend them far more than the torso and arms. As much as the garment has
        // over the loosest quarter of the leg skin under it, up to this: stockings keep to the skin, trousers do not come through it.
        // Between two thighs, no more than this share of the way to the other's skin.
        private const float MostLegRoom = .01f, LegRoomQuantile = .75f, BetweenShare = .3f;
        // A part of the body is new where the source has less than this share of it; a thin new one standing out of the fabric less
        // than LowPart is covered. How far off its side of a part lying over it the fabric is looked for.
        // One the skin of the source's own trunk lies on over more than PlateArea (a chest plate with feathers at its rim) is body.
        private const float KnownShare = .5f, LowPart = .015f, LowIsland = .03f, LowRidge = .002f, LowCovered = .016f, LowWide = .005f, TipArea = 2e-4f, PlateArea = .01f, OverReach = .05f;
        // At tightness 1 the fabric gives up this share of the room it has over its least, TightMost of it at most; at 0 it takes
        // LooseMore. The change of room is evened out over this many neighbours, so hems and folds keep their shape.
        private const float TightShare = .85f, TightMost = .02f, LooseMore = .008f;
        private const int RoomPasses = 12;
        // Fabric lying on other fabric of the clothing within this moves with it.
        private const float TieReach = .012f;
        // Lined fabric keeps up to this much between its sides. Which one is outer: by the skin's ways out, evened out over this many
        // neighbours.
        private const float LinedMost = .002f;
        private const int LinedPasses = 12;
        // Resized clothing covers the skin that came through it farther than this along the fabric from its hems.
        private const float HemBand = .01f;

        /// <summary>The clothing was made for another body and resized onto the source: skin through it there is covered too.</summary>
        public bool resized;
        /// <summary>How close the clothing sits: <see cref="ReFitSettings.tightness"/>.</summary>
        public float tightness = ReFitSettings.AsMade;
        /// <summary>The target's triangle region masks: fabric of one limb is not held out by another.</summary>
        public int[] targetMasks;
        /// <summary>Per target vertex, how much of its skinning is the legs', or null: resized clothing keeps more room there.</summary>
        public float[] legs;
        // The room resized clothing keeps over the legs, and the most over each target vertex, by its skinning and the skin across from it.
        private float legRoom;
        private float[] roomOver;
        // While the clothing goes around the body it was resized onto; the region masks of the body it goes onto.
        private bool wrapping;
        // The clothing stays as it lies on the target: only its shapes are draped.
        private bool resting;
        private int[] bodyMasks;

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
            // The room it was made with (as resized onto the source).
            public float made;
            // How much of that skin's skinning on the target is the legs', and the most room it may ask for.
            public float leg, room;
            // The motion of the skin it was made over, and how far that skin lies from the target's.
            public Vector3 motion;
            public float apart;
            // Where that skin lies on the target.
            public Vector3 at;
        }

        private struct Cover { public int a, b, c; public Vector3 bary; }

        // Two sides of lined fabric: the outer one stays this far over the inner one, out of the skin beneath them.
        private struct Lined { public Cover over, under; public Vector3 outward; public float room, area; }

        private ReFitElasticCloth follow, elastic, fine;
        private List<ReFitElasticCloth.Tie> ties;
        /// <summary>The clothing as an elastic surface that gives way over about 3 cm.</summary>
        internal ReFitElasticCloth Fabric(Predicate<ReFitElasticCloth.Tie> tied)
        {
            var held = new float[groupCount];
            for (int g = 0; g < groupCount; g++) held[g] = 1f;
            return new ReFitElasticCloth(authored, groupTriangles, adjacency, held, ties.FindAll(tied), FineReach);
        }
        private Lined[] lined;
        private FabricPoint[] points;
        private MeshBvh solidIndex;
        private float[] skinArea, skinGap, skinLack, skinOff, shapeGaps, shapeLack;
        // The point of the fabric over each skin candidate.
        private Cover[] skinCover;
        private int[] skinMask;
        // The skin of the parts that lie over the fabric, the way from it to the fabric, and the least room between them.
        private int[] overSkin = Array.Empty<int>();
        private Vector3[] overWay;
        private float[] overRoom;
        private Vector3[] authored, raised;
        // While wrapping: the skin each group belongs over, where it is known.
        private Vector3[] ownSkin;
        private bool[] ownKnown;
        private MeshBvh.Hit[] pieceSkin;

        // ------------------------------------------------------------------
        // Setting up
        // ------------------------------------------------------------------

        // The elastic clothing: how much each group's motion is trusted, what lies on what.
        private void BuildElastic(MeshSnapshot authoredSurface, MeshBvh authoredIndex, MeshBvh sourceIndex, int[][] samples, float[][] weights,
            Vector3[] skinMotion, float[] skinTrust, Vector3[] wish)
        {
            var trust = new float[groupCount];
            var around = (Vector3[])wish.Clone();
            DeltaField.Smooth(around, graph, AroundPasses, 1f);
            Parallel.For(0, groupCount, g =>
            {
                if (wrapping) { trust[g] = ownKnown[g] ? 1f / (1f + (wish[g] - around[g]).sqrMagnitude / (Disagreement * Disagreement)) : UnknownTrust; return; }
                var nearest = sourceIndex.ClosestPoint(authored[g], MaxReach);
                float distance = (nearest.Found ? nearest.Distance : MaxReach) / HoldReach;
                float apart = 0f, reached = 0f;
                for (int k = 0; k < samples[g].Length; k++)
                {
                    apart += weights[g][k] * (skinMotion[samples[g][k]] - wish[g]).sqrMagnitude;
                    reached += weights[g][k] * skinTrust[samples[g][k]];
                }
                float alone = (wish[g] - around[g]).sqrMagnitude / (Disagreement * Disagreement);
                trust[g] = Mathf.Max(LeastTrust, reached / (1f + alone) / ((1f + distance * distance) * (1f + apart / (Disagreement * Disagreement))));
            });
            var ties = Ties(authoredSurface, authoredIndex, sourceIndex);
            follow = new ReFitElasticCloth(authored, groupTriangles, adjacency, trust, ties, FollowReach);
            elastic = new ReFitElasticCloth(authored, groupTriangles, adjacency, trust, ties, WideReach);
            this.ties = ties;
            fine = Fabric(_ => true);
            lined = LinedFabric(authoredSurface, authoredIndex);
            for (int i = 0; i < points.Length; i++)
            {
                if (points[i].a == points[i].b) points[i].area = (float)elastic.area[points[i].a];
                if (detailOf[points[i].a] >= 0) points[i].area = Mathf.Max(points[i].area, LeastArea);
            }
        }

        // Each group of a separate piece, and of a lining, tied to the fabric it lies on; a piece hanging off other fabric (a lace), to
        // the fabric between it and the skin.
        private List<ReFitElasticCloth.Tie> Ties(MeshSnapshot surface, MeshBvh index, MeshBvh skin)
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
                float reach = TieReach;
                if (!hit.Found)
                {
                    var under = skin.ClosestPoint(authored[g], MaxReach);
                    if (!under.Found) return;
                    reach = under.Distance;
                    hit = index.Ray(authored[g], (under.Position - authored[g]) / reach, reach, true, TriangleRule.All.Labelled(pieceOfTriangle, null, piece[g]));
                    if (!hit.Found) return;
                }
                int t = hit.TriangleOrNone * 3;
                int a = groupTriangles[t], b = groupTriangles[t + 1], c = groupTriangles[t + 2];
                if (a == g || b == g || c == g) return;
                float near = 1f - hit.Distance / reach;
                found[g] = new ReFitElasticCloth.Tie { group = g, a = a, b = b, c = c, bary = hit.Bary, strength = near };
            });
            var ties = new List<ReFitElasticCloth.Tie>();
            foreach (var tie in found) if (tie.strength > 0f) ties.Add(tie);
            return ties;
        }

        // The points of fabric lying back to back with other fabric of the clothing (a lining, a turned-over edge), as made. The outer
        // side is the one that faces out of the skin around, not just of the nearest: that may be fluff the fabric is sunk in.
        private Lined[] LinedFabric(MeshSnapshot surface, MeshBvh index)
        {
            var around = new Vector3[groupCount];
            foreach (var p in points) if (p.a == p.b) around[p.a] = p.madeOut;
            DeltaField.Smooth(around, graph, LinedPasses, 1f);
            var pairs = new Lined[groupCount];
            Parallel.For(0, groupCount, g =>
            {
                var facing = surface.worldNormals[g];
                float outer = Vector3.Dot(facing, around[g].normalized);
                if (Mathf.Abs(outer) < Facing) return;
                var back = index.ClosestPoint(authored[g], TieReach, SurfaceRules.Facing(surface.FaceNormals, -facing, .5f));
                if (!back.Found) return;
                Cover self = new Cover { a = g, b = g, c = g, bary = new Vector3(1f, 0f, 0f) }, other = Covering(back);
                float thick = Vector3.Dot(authored[g] - back.Position, facing);
                if (thick <= 0f || other.a == g || other.b == g || other.c == g) return;
                pairs[g] = new Lined { over = outer > 0f ? self : other, under = outer > 0f ? other : self, outward = outer > 0f ? facing : -facing,
                    room = Mathf.Min(thick, LinedMost), area = (float)elastic.area[g] };
            });
            return Array.FindAll(pairs, pair => pair.room > 0f);
        }

        // The patch of the body's own skin each small piece lies on by itself (the link of a chain), whichever way its points face;
        // none for a piece on other fabric (a button).
        private MeshBvh.Hit[] PieceSkin(MeshSnapshot source, MeshSnapshot surface)
        {
            var on = new MeshBvh.Hit[details.Length];
            if (on.Length == 0) return on;
            var trunk = MeshSnapshot.BuildIndex(source, TrianglesOf(source, source.MainSurface()));
            var cloth = new bool[groupTriangles.Length / 3];
            for (int t = 0; t < cloth.Length; t++) cloth[t] = detailOf[groupTriangles[t * 3]] < 0;
            var host = Array.IndexOf(cloth, true) >= 0 ? MeshSnapshot.BuildIndex(surface, cloth) : null;
            Parallel.For(0, on.Length, d =>
            {
                var middle = Middle(details[d]);
                if (host == null || !host.ClosestPoint(middle, SunkReach).Found) on[d] = trunk.ClosestPoint(middle, SunkReach);
            });
            return on;
        }

        private Vector3 Middle(List<int> piece)
        {
            var middle = Vector3.zero;
            foreach (int g in piece) middle += authored[g];
            return middle / piece.Count;
        }

        // Small pieces lying on the skin by themselves move and turn with their patch of it.
        private void FollowSkin(MeshSnapshot source, Vector3[] laid, float[] falloff, Vector3[] motions)
        {
            for (int d = 0; d < pieceSkin.Length; d++)
            {
                if (!pieceSkin[d].Found) continue;
                int t = pieceSkin[d].TriangleOrNone * 3;
                int a = source.triangles[t], b = source.triangles[t + 1], c = source.triangles[t + 2];
                var bary = pieceSkin[d].Bary;
                var from = pieceSkin[d].Position;
                var to = laid[a] * bary.x + laid[b] * bary.y + laid[c] * bary.z;
                foreach (int g in details[d]) motions[g] = (to - from) * (falloff != null ? falloff[g] : 1f);
            }
        }

        // The points of the fabric over the skin they were made on, and the room each keeps.
        private void BuildPoints(SurfaceBinding[] bindings, MeshSnapshot source, MeshBvh sourceIndex, int[] sourceMasks, MeshSnapshot registered,
            MeshSnapshot target, MeshBvh targetIndex, Vector3[] up)
        {
            var made = new FabricPoint[groupCount + groupTriangles.Length / 3];
            var known = new bool[made.Length];
            bool legged = resized && !wrapping && legs != null;
            if (legged) roomOver = RoomOver(target, targetIndex);
            void Finish(int i, Vector3 at)
            {
                ref var p = ref made[i];
                float gap = Gap(at, p.madeOut, p.mask, source, sourceIndex, sourceMasks, out _, out _, out bool over);
                if (!over || wrapping && gap < -MostSunk) return;
                p.gap = gap;
                known[i] = true;
            }
            Parallel.For(0, groupCount, g =>
            {
                if (bindings == null || !bindings[g].valid || detailOf[g] >= 0 && details[detailOf[g]].Count < 3) return;
                bool piece = detailOf[g] >= 0 && pieceSkin[detailOf[g]].Found;
                int t = piece ? pieceSkin[detailOf[g]].TriangleOrNone : bindings[g].triangle;
                var bary = piece ? pieceSkin[detailOf[g]].Bary : bindings[g].bary;
                int mask = LimbMask(sourceMasks != null ? sourceMasks[t] : 0);
                if (resized && !piece)
                {
                    // Sunk past the middle of a limb, the nearest skin is the far side's: the skin turned as the fabric is its own.
                    var rule = SurfaceRules.Facing(source.FaceNormals, up[g], .2f, mask, sourceMasks);
                    var own = sourceIndex.Ray(authored[g], up[g], wrapping ? MostSunk : SunkReach, true, rule);
                    if (!own.Found) own = sourceIndex.ClosestPoint(authored[g], wrapping ? MostSunk : SunkReach, rule);
                    if (own.Found) { t = own.TriangleOrNone; bary = own.Bary; }
                }
                made[g] = new FabricPoint { a = g, b = g, c = g, bary = new Vector3(1f, 0f, 0f), madeOut = source.BaryNormal(t, bary),
                    outward = registered.BaryNormal(t, bary), mask = mask };
                var laid = registered.BaryPoint(t, bary);
                made[g].motion = laid - source.BaryPoint(t, bary);
                var on = targetIndex.ClosestPoint(laid, MaxReach);
                made[g].apart = on.Found ? on.Distance : MaxReach;
                if (legged && on.Found)
                {
                    int o = on.TriangleOrNone * 3;
                    made[g].leg = legs[target.triangles[o]] * on.Bary.x + legs[target.triangles[o + 1]] * on.Bary.y + legs[target.triangles[o + 2]] * on.Bary.z;
                    made[g].room = roomOver[target.triangles[o]] * on.Bary.x + roomOver[target.triangles[o + 1]] * on.Bary.y + roomOver[target.triangles[o + 2]] * on.Bary.z;
                }
                if (raised != null) { made[g].motion += raised[g]; laid += raised[g]; }
                made[g].at = laid;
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
                    at = (made[a].at + made[b].at + made[c].at) / 3f, leg = (made[a].leg + made[b].leg + made[c].leg) / 3f, room = (made[a].room + made[b].room + made[c].room) / 3f,
                    apart = Mathf.Max(made[a].apart, Mathf.Max(made[b].apart, made[c].apart)), area = Vector3.Cross(authored[b] - authored[a], authored[c] - authored[a]).magnitude * .5f };
                Finish(i, (authored[a] + authored[b] + authored[c]) / 3f);
            });
            ownSkin = new Vector3[groupCount];
            ownKnown = new bool[groupCount];
            for (int g = 0; g < groupCount; g++) { ownSkin[g] = made[g].at; ownKnown[g] = known[g]; }
            var list = new List<FabricPoint>();
            for (int i = 0; i < made.Length; i++) if (known[i]) list.Add(made[i]);
            points = list.ToArray();
            legRoom = ResizedClearance;
            var gaps = new List<float>();
            foreach (var p in points) if (p.leg >= .5f) gaps.Add(p.gap);
            gaps.Sort();
            if (gaps.Count > 0) legRoom = Mathf.Clamp(gaps[Mathf.Min(gaps.Count - 1, (int)(gaps.Count * LegRoomQuantile))], ResizedClearance, MostLegRoom);
            for (int i = 0; i < points.Length; i++)
            {
                ref var p = ref points[i];
                float gap = p.gap, least = LeastRoom(p.leg, p.room);
                p.gap = resized ? Mathf.Clamp(gap, least, Mathf.Max(least, MaxClearance)) : Mathf.Min(gap, MaxClearance);
                p.lack = Mathf.Max(0f, p.gap - gap);
                p.made = gap;
            }
        }

        // The clothing sits closer or looser than it was made: the motion asked of it takes it in or out along the way out of its skin,
        // the more the more room it has to give, so what lay over other fabric still does; what is over no skin goes with the
        // fabric around it. Made closer, it may also come nearer the skin than it was.
        private void Tighten(MeshSnapshot target, MeshBvh targetIndex, float[] falloff, Vector3[] wish)
        {
            float closer = Mathf.Max(0f, (tightness - ReFitSettings.AsMade) / (1f - ReFitSettings.AsMade));
            float looser = Mathf.Max(0f, (ReFitSettings.AsMade - tightness) / ReFitSettings.AsMade);
            var change = new Vector3[groupCount];
            var known = new bool[groupCount];
            Parallel.For(0, points.Length, i =>
            {
                ref var p = ref points[i];
                float least = Mathf.Min(p.gap, resized ? LeastRoom(p.leg, p.room) : MinClearance);
                if (p.a == p.b)
                {
                    float room = Mathf.Max(0f, p.made - p.gap);
                    float more = looser * LooseMore - closer * TightMost * (1f - Mathf.Exp(-TightShare * room / TightMost));
                    if (more > 0f)
                    {
                        // Between two limbs, or in a fold, no farther than its share of the way across.
                        var across = targetIndex.Ray(p.at + p.outward * .0005f, p.outward, CoverReach, true, SurfaceRules.Facing(target.FaceNormals, -p.outward, .1f));
                        if (across.Found) more = Mathf.Min(more, Mathf.Max(0f, across.Distance * BetweenShare - p.made));
                    }
                    change[p.a] = p.outward * (more * (falloff != null ? falloff[p.a] : 1f));
                    known[p.a] = true;
                }
                p.gap = Mathf.Lerp(p.gap, least, closer);
                p.lack = Mathf.Max(0f, p.gap - p.made);
            });
            DeltaField.FillInvalid(change, known, adjacency, groupCount);
            DeltaField.Smooth(change, graph, RoomPasses, 1f);
            for (int g = 0; g < groupCount; g++) wish[g] += change[g];
            MoveAsOne(authored, wish);
        }

        // The least room resized clothing keeps over skin this much the legs'.
        private float LeastRoom(float leg, float most) => Mathf.Lerp(ResizedClearance, Mathf.Max(ResizedClearance, Mathf.Min(legRoom, most)), leg);

        // The most room over each vertex of the legs: a share of the way to the skin across from it (the other thigh).
        private float[] RoomOver(MeshSnapshot target, MeshBvh index)
        {
            var room = new float[target.worldVertices.Length];
            Parallel.For(0, room.Length, v =>
            {
                room[v] = MostLegRoom;
                if (legs[v] <= 0f) return;
                var n = target.worldNormals[v];
                var across = index.Ray(target.worldVertices[v] + n * .0005f, n, MostLegRoom / BetweenShare, true, SurfaceRules.Facing(target.FaceNormals, -n, .1f));
                if (across.Found) room[v] = across.Distance * BetweenShare;
            });
            return room;
        }

        // The way out of each group's fabric: its normal, or against it on a lining (the fabric it lies on is on that side).
        private Vector3[] FabricUp(MeshSnapshot surface, MeshBvh index)
        {
            var up = Normals(surface.worldVertices, groupTriangles, groupCount, new Vector3[groupCount]);
            var result = new Vector3[groupCount];
            Parallel.For(0, groupCount, g =>
            {
                var other = index.ClosestPoint(surface.worldVertices[g], TieReach, SurfaceRules.Facing(surface.FaceNormals, -up[g], .5f));
                result[g] = other.Found && Vector3.Dot(other.Position - surface.worldVertices[g], up[g]) > 0f ? -up[g] : up[g];
            });
            for (int k = 0; k < UpPasses; k++)
            {
                var from = (Vector3[])result.Clone();
                Parallel.For(0, groupCount, g =>
                {
                    var sum = from[g];
                    foreach (int n in adjacency[g]) sum += from[n];
                    if (sum.sqrMagnitude > .01f) result[g] = sum.normalized;
                });
            }
            return result;
        }

        // Resized clothing comes out of the skin it lies under as made with the motion of that skin, before any contact.
        private void Lift(Vector3[] wish)
        {
            var lift = new Vector3[groupCount];
            foreach (var p in points)
                if (p.a == p.b && p.lack > 0f) lift[p.a] = p.outward * p.lack;
            DeltaField.Smooth(lift, graph, LiftPasses, .5f);
            for (int g = 0; g < groupCount; g++) wish[g] += lift[g];
        }

        // Over a part of the target's body the source has nothing of (a larger chest) or lies far beneath (larger hips), the fabric comes
        // out of it before any contact:
        // how far per group, or null where none lies under one. The way out meets that skin first: past other skin it is on its way
        // through another limb.
        private Vector3[] Raise(Vector3[] start, MeshSnapshot target, bool[] grown, bool[] main)
        {
            var triangles = new bool[target.triangles.Length / 3];
            var solid = new bool[triangles.Length];
            bool any = false;
            for (int t = 0; t < triangles.Length; t++)
            {
                any |= triangles[t] = grown[target.triangles[t * 3]] || grown[target.triangles[t * 3 + 1]] || grown[target.triangles[t * 3 + 2]];
                solid[t] = triangles[t] || main[target.triangles[t * 3]];
            }
            if (!any) return null;
            var index = MeshSnapshot.BuildIndex(target, solid);
            var surface = MeshSnapshot.FromWorld(start, groupTriangles, false);
            var up = FabricUp(surface, MeshSnapshot.BuildIndex(surface));
            var raise = new Vector3[groupCount];
            Parallel.For(0, groupCount, g =>
            {
                var hit = index.Ray(start[g], up[g], GrownReach);
                if (hit.Found && triangles[hit.TriangleOrNone] && SurfaceRules.Faces(target.FaceNormals, hit.TriangleOrNone, up[g], BulgeFacing)) raise[g] = up[g] * hit.Distance;
            });
            DeltaField.Smooth(raise, graph, LiftPasses, .5f);
            return raise;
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
            return SignedGap(point - skin, hit.Distance, ref normal, out over);
        }

        private static float SignedGap(Vector3 offset, float distance, ref Vector3 normal, out bool over)
        {
            over = true;
            float height = ReFitSolverMath.Dot(offset, normal);
            if (height >= 0f) return distance;
            // Under the skin the nearest point is straight out; elsewhere it is the edge of the skin looked at.
            if (-height < (double)distance * .8f && distance > .001f) { over = false; return 0f; }
            if (distance > .001f) normal = -offset / distance;
            return -distance;
        }

        // The skin of a body fabric is held out of: the skin it rests on, or around the body it was resized onto all but the parts of
        // their own (fluff, horns).
        private void BuildSolid(MeshSnapshot target, bool[] main, bool[] rests, bool[] enclosed)
        {
            var solidTriangles = new bool[target.triangles.Length / 3];
            skinMask = new int[skinArea.Length];
            for (int t = 0; t < solidTriangles.Length; t++)
            {
                int a = target.triangles[t * 3], b = target.triangles[t * 3 + 1], c = target.triangles[t * 3 + 2];
                solidTriangles[t] = Solid(a) && Solid(b) && Solid(c) && !(enclosed[a] && enclosed[b] && enclosed[c]);
                if (bodyMasks == null) continue;
                skinMask[a] |= bodyMasks[t]; skinMask[b] |= bodyMasks[t]; skinMask[c] |= bodyMasks[t];
            }
            solidIndex = MeshSnapshot.BuildIndex(target, solidTriangles);
            bool Solid(int v) => wrapping ? main[v] : rests[v];
        }

        // Skin inside the body (the closed end of a neck, the underside of a mane): straight out of it the body ends.
        private static bool[] Enclosed(MeshSnapshot body, MeshBvh index)
        {
            var enclosed = new bool[body.worldVertices.Length];
            // Parts shrunk away to a point (what a toggle hides) are no skin.
            var there = new bool[enclosed.Length];
            for (int t = 0; t + 2 < body.triangles.Length; t += 3)
            {
                int a = body.triangles[t], b = body.triangles[t + 1], c = body.triangles[t + 2];
                if (Vector3.Cross(body.worldVertices[b] - body.worldVertices[a], body.worldVertices[c] - body.worldVertices[a]).sqrMagnitude < Shrunk) continue;
                there[a] = there[b] = there[c] = true;
            }
            Parallel.For(0, enclosed.Length, v =>
            {
                if (!there[v]) { enclosed[v] = true; return; }
                var n = body.worldNormals[v];
                var from = body.worldVertices[v] + n * .001f;
                bool Leaves(Vector3 along)
                {
                    var hit = index.Ray(from, along, EnclosedReach, true, TriangleRule.All);
                    return hit.Found && Vector3.Dot(body.FaceNormal(hit.TriangleOrNone), along) > 0f;
                }
                if (!Leaves(n)) return;
                var side = MeshSnapshot.Unit(Vector3.Cross(n, Mathf.Abs(n.y) < .9f ? Vector3.up : Vector3.right));
                var other = Vector3.Cross(n, side);
                enclosed[v] = Leaves(n + side) && Leaves(n - side) && Leaves(n + other) && Leaves(n - other);
            });
            return enclosed;
        }

        // Skin of a body part this thick is a part of the body (a chest, a belly); thinner is fluff on it, which the clothing never covers.
        private static bool Thick(Vector3 point, Vector3 up, MeshSnapshot body, MeshBvh index) =>
            !index.Ray(point - up * .001f, -up, FluffThickness, true, SurfaceRules.Facing(body.FaceNormals, -up, .1f)).Found;

        // The triangles with all their corners among these vertices.
        private static bool[] TrianglesOf(MeshSnapshot body, bool[] vertices)
        {
            var of = new bool[body.triangles.Length / 3];
            for (int t = 0; t < of.Length; t++)
                of[t] = vertices[body.triangles[t * 3]] && vertices[body.triangles[t * 3 + 1]] && vertices[body.triangles[t * 3 + 2]];
            return of;
        }

        private static bool[] Outer(MeshSnapshot body, bool[] enclosed)
        {
            var outer = new bool[body.triangles.Length / 3];
            for (int t = 0; t < outer.Length; t++)
                outer[t] = !(enclosed[body.triangles[t * 3]] && enclosed[body.triangles[t * 3 + 1]] && enclosed[body.triangles[t * 3 + 2]]);
            return outer;
        }

        // Skin through the clothing as made, meant to be under it: fabric turned its way lies straight beneath it, away from a hem.
        private bool Sunk(Vector3 point, Vector3 up, MeshSnapshot fabric, MeshBvh index, float[] hem)
        {
            var hit = index.Ray(point - up * .0005f, -up, wrapping ? MostSunk : DeepReach, true, SurfaceRules.Facing(fabric.FaceNormals, up, Facing));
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

        // The motion asked of the fabric, smoothed: what a pass leaves out is asked of it again, so only noise stays out.
        private Vector3[] Followed(Vector3[] wish)
        {
            var followed = new Vector3[groupCount];
            var left = (Vector3[])wish.Clone();
            var none = new List<ReFitElasticCloth.Contact>();
            for (int pass = 0; pass < FollowPasses; pass++)
            {
                var part = new double[groupCount * 3];
                for (int g = 0; g < groupCount; g++) for (int k = 0; k < 3; k++) part[3 * g + k] = left[g][k];
                follow.Solve(part, left, none, FollowIterations, FollowTolerance);
                for (int g = 0; g < groupCount; g++)
                {
                    followed[g] += new Vector3((float)part[3 * g], (float)part[3 * g + 1], (float)part[3 * g + 2]);
                    left[g] = wish[g] - followed[g];
                }
            }
            return followed;
        }

        /// <summary>
        /// The displacement from <paramref name="basis"/> closest to <paramref name="wish"/> that keeps the fabric's points at their
        /// gaps over <paramref name="body"/> and the covered skin under the fabric.
        /// </summary>
        /// <param name="gaps">Per point of the fabric, the least gap; <paramref name="skinGaps"/>: per skin candidate.</param>
        /// <param name="lacks">Per point, how much of its gap <paramref name="basis"/> lacks over the body as it was, <paramref name="skinLacks"/>
        /// per candidate; the motions: of the skin under each point and of each candidate. A contact asking for more is not one.</param>
        /// <param name="begun">Where the first rounds took the fabric beyond that: given, they are not done over; else set, once they are done.</param>
        /// <param name="followed">The wish as the fabric takes it before anything holds it (<see cref="Followed"/>).</param>
        private Vector3[] Drape(Vector3[] basis, Vector3[] wish, Vector3[] followed, ref double[] begun, MeshSnapshot body, MeshBvh bodyIndex, int[] candidates, float[] gaps, float[] skinGaps,
            float[] lacks, float[] skinLacks, Vector3[] pointMotion, Vector3[] skinMotion, Vector3[] pointSkin, ReFitReport report, string label, Action<float> progress)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            // The fabric gives way from the motion asked of it: far around first, then close by.
            var move = new double[groupCount * 3];
            for (int g = 0; g < groupCount; g++) for (int k = 0; k < 3; k++) move[3 * g + k] = followed[g][k];
            var contacts = new List<ReFitElasticCloth.Contact>();
            int iterations = 0;
            var from = followed;
            bool again = begun != null;
            var beyond = again ? (double[])begun.Clone() : new double[move.Length];
            for (int k = 0; again && k < move.Length; k++) move[k] += beyond[k];
            var workspace = new ReFitElasticCloth.Workspace(new Vector3[groupCount]);
            var position = new Vector3[groupCount];
            var surface = MeshSnapshot.FromWorld(basis, groupTriangles, false);
            MeshBvh index = null;
            var search = new ContactSearch(points.Length, candidates.Length);
            var fabricContacts = new ReFitElasticCloth.Contact[points.Length];
            var skinContacts = new ReFitElasticCloth.Contact[candidates.Length];
            var overContacts = new ReFitElasticCloth.Contact[overSkin.Length];
            var linedContacts = new ReFitElasticCloth.Contact[lined.Length];
            var held = new bool[candidates.Length];
            var planes = new List<ReFitElasticCloth.Contact>();
            long queryMs = 0, solveMs = 0;
            float deepest = 0f, worst = 0f;
            int first = again ? WideRounds - AgainRounds : 0, round = first;
            float strength = 0f;
            int wanting = 0;
            // Skin pressed against skin cannot all be met: the round that lacks the least is kept.
            double lacking = 0, least = double.MaxValue;
            double[] best = null;
            for (; ; round++)
            {
                cancellation.ThrowIfCancellationRequested();
                watch.Restart();
                strength = FirstStrength * Mathf.Pow(ContactStrength / FirstStrength, Mathf.Min(1f, (float)round / RampRounds));
                Place();
                if (index == null) index = MeshSnapshot.BuildIndex(surface); else index.Refit(surface.worldVertices);
                if (round == WideRounds)
                {
                    from = Motions();
                    begun = (double[])beyond.Clone();
                    Array.Clear(beyond, 0, beyond.Length);
                    var back = new Vector3[groupCount];
                    for (int g = 0; g < groupCount; g++) back[g] = (followed[g] - from[g]) * Settled;
                    StayOverOtherSkin(back);
                    workspace = new ReFitElasticCloth.Workspace(back);
                }
                worst = FindContacts();
                if (round == first) deepest = worst;
                queryMs += watch.ElapsedMilliseconds;
                bool met = wanting <= MetShare * (points.Length + candidates.Length);
                if (round >= RampRounds && (met || lacking < least)) { least = lacking; best = (double[])move.Clone(); }
                if (met || round == Rounds) break;
                watch.Restart();
                // A contact only pushes: of those near, the ones wanting hold in each solve.
                for (int k = 0; k < RoundSolves; k++)
                {
                    contacts.Clear();
                    for (int i = 0; i < planes.Count; i++)
                    {
                        var plane = planes[i];
                        if (Wanting(plane) <= 0f) continue;
                        plane.amount -= Vector3.Dot(plane.normal, from[plane.a] * plane.bary.x + from[plane.b] * plane.bary.y + from[plane.c] * plane.bary.z);
                        if (round >= WideRounds && plane.amount > FineMost) continue;
                        contacts.Add(plane);
                    }
                    iterations += (round < WideRounds ? elastic : fine).Solve(beyond, workspace, contacts, RoundIterations);
                    for (int g = 0; g < groupCount; g++)
                        for (int a = 0; a < 3; a++) move[3 * g + a] = from[g][a] + beyond[3 * g + a];
                }
                solveMs += watch.ElapsedMilliseconds;
                progress?.Invoke((round + 1f) / Rounds);
            }
            move = best ?? move;
            var result = Motions();
            MoveAsOne(basis, result);
            progress?.Invoke(1f);
            report?.Info("cloth-fit-drape", $"Draped {label}: the skin came {report.Metres(deepest) * 1000f:0.0} mm through at most, {report.Metres(worst) * 1000f:0.0} mm after {round} rounds with " +
                                            $"{contacts.Count} contacts ({iterations} iterations: solving {solveMs} ms, contacts {queryMs} ms; {groupCount} fabric points, {candidates.Length} skin points).");
            return result;

            Vector3[] Motions()
            {
                var motions = new Vector3[groupCount];
                for (int g = 0; g < groupCount; g++) motions[g] = new Vector3((float)move[3 * g], (float)move[3 * g + 1], (float)move[3 * g + 2]);
                return motions;
            }

            void Place()
            {
                for (int g = 0; g < groupCount; g++)
                    position[g] = basis[g] + new Vector3((float)move[3 * g], (float)move[3 * g + 1], (float)move[3 * g + 2]);
                surface.worldVertices = position;
                surface.CacheFaceNormals();
            }

            // Skin that is no candidate (around a tail the source has not) holds nothing out of it: the fabric over it stays where
            // going back would press on it.
            void StayOverOtherSkin(Vector3[] back)
            {
                var stays = new bool[groupCount];
                var hidden = body.HiddenVertices();
                var known = new bool[body.worldVertices.Length];
                foreach (int t in candidates) known[t] = true;
                Parallel.For(0, known.Length, t =>
                {
                    if (known[t] || hidden != null && hidden[t]) return;
                    var up = body.worldNormals[t];
                    var hit = index.Ray(body.worldVertices[t], up, CoverReach, true, SurfaceRules.Facing(surface.FaceNormals, up, Facing));
                    if (!hit.Found) return;
                    var cover = Covering(hit);
                    var way = back[cover.a] * cover.bary.x + back[cover.b] * cover.bary.y + back[cover.c] * cover.bary.z;
                    if (hit.Distance + Vector3.Dot(way, up) < MaxClearance) stays[cover.a] = stays[cover.b] = stays[cover.c] = true;
                });
                for (int g = 0; g < groupCount; g++) if (stays[g]) back[g] = Vector3.zero;
            }

            // The contacts near: the deepest shortfall.
            float FindContacts()
            {
                search.Run(this, body, bodyIndex, index, surface.FaceNormals, position, basis, wish, candidates, gaps, skinGaps, skinMotion);
                Parallel.For(0, points.Length, i =>
                {
                    ref var p = ref points[i];
                    fabricContacts[i].weight = 0f;
                    ref var hit = ref search.hits[i];
                    float missing = gaps[i] - hit.gap;
                    if (hit.over == 0 || missing <= -Nearby) return;
                    var skin = hit.skin;
                    var normal = hit.normal;
                    var moved = Displaced(p.a) * p.bary.x + Displaced(p.b) * p.bary.y + Displaced(p.c) * p.bary.z;
                    if (pointSkin != null && Away(skin, pointSkin[i], pointMotion[i] - (wish[p.a] * p.bary.x + wish[p.b] * p.bary.y + wish[p.c] * p.bary.z), p.apart) ||
                        Vector3.Dot(moved, normal) + missing > Mathf.Max(Most(pointMotion[i], normal, moved, lacks[i]), Given(p.a, p.b, p.c, p.bary, normal))) return;
                    fabricContacts[i] = Hold(p.a, p.b, p.c, p.bary, normal, Vector3.Dot(skin, normal) + gaps[i], p.area);
                });
                Parallel.For(0, candidates.Length, c =>
                {
                    int t = candidates[c];
                    // Skin held last round stays watched where its fabric is clear of it now: let go, it would come through again.
                    bool was = held[c];
                    held[c] = false;
                    skinContacts[c].weight = 0f;
                    var skin = body.worldVertices[t];
                    var normal = body.worldNormals[t];
                    if (search.clear[c] && !was) return;
                    var on = search.covers[c];
                    float off = skinOff[c];
                    var offset = At(position, on) - skin;
                    float height = Vector3.Dot(offset, normal);
                    if (height >= skinGaps[c] + Nearby && !was || Away(offset - normal * height, Vector3.zero, Vector3.zero, off)) return;
                    int a = on.a, b = on.b, d = on.c;
                    if (regions != null && skinMask[t] != 0)
                    {
                        int over = SurfaceBindingSolver.RegionMask(regions[a]) | SurfaceBindingSolver.RegionMask(regions[b]) | SurfaceBindingSolver.RegionMask(regions[d]);
                        if (over != 0 && LimbMask(over) != 0 && (LimbMask(over) & skinMask[t]) == 0) return;
                    }
                    var moved = Over(on);
                    if (Vector3.Dot(moved, normal) + skinGaps[c] - height > Mathf.Max(Most(skinMotion[c], normal, moved, skinLacks[c]), Given(a, b, d, on.bary, normal))) return;
                    held[c] = true;
                    skinContacts[c] = Hold(a, b, d, on.bary, normal, Vector3.Dot(skin, normal) + skinGaps[c], skinArea[t]);
                });
                // Fabric over a tuft's underside goes back beneath it.
                Parallel.For(0, overSkin.Length, k =>
                {
                    overContacts[k].weight = 0f;
                    var skin = body.worldVertices[overSkin[k]];
                    var normal = overWay[k];
                    var above = index.Ray(skin + normal * (overRoom[k] + Nearby), -normal, OverReach, true, SurfaceRules.Facing(surface.FaceNormals, -normal, Facing));
                    if (!above.Found) return;
                    var on = Covering(above);
                    overContacts[k] = Hold(on.a, on.b, on.c, on.bary, normal, Vector3.Dot(skin, normal) + overRoom[k], skinArea[overSkin[k]]);
                });
                // The skin holds out the side of lined fabric next to it; that side, the other.
                Parallel.For(0, lined.Length, k =>
                {
                    ref var pair = ref lined[k];
                    linedContacts[k].weight = 0f;
                    var under = At(position, pair.under);
                    if (Vector3.Dot(At(position, pair.over) - under, pair.outward) >= pair.room + Nearby) return;
                    linedContacts[k] = Hold(pair.over.a, pair.over.b, pair.over.c, pair.over.bary, pair.outward, Vector3.Dot(under, pair.outward) + pair.room, pair.area);
                });
                planes.Clear();
                wanting = 0;
                lacking = 0;
                float most = 0f;
                Collect(fabricContacts);
                Collect(skinContacts);
                Collect(overContacts);
                Collect(linedContacts);
                return most;

                void Collect(ReFitElasticCloth.Contact[] found)
                {
                    for (int i = 0; i < found.Length; i++)
                    {
                        if (found[i].weight <= 0f) continue;
                        float want = Wanting(found[i]);
                        planes.Add(found[i]);
                        if (want > Met) wanting++;
                        if (want > 0f) lacking += (double)want * found[i].weight;
                        most = Mathf.Max(most, want);
                    }
                }
            }

            // How far a contact's point still has to go.
            float Wanting(in ReFitElasticCloth.Contact contact)
            {
                double along = 0;
                for (int k = 0; k < 3; k++)
                {
                    double at = contact.bary.x * move[3 * contact.a + k] + contact.bary.y * move[3 * contact.b + k] + contact.bary.z * move[3 * contact.c + k];
                    along += contact.normal[k] * at;
                }
                return (float)(contact.amount - along);
            }

            Vector3 Displaced(int g) => position[g] - basis[g];

            Vector3 Over(Cover cover) => At(position, cover) - At(basis, cover);

            // The most a contact may move the fabric along normal.
            float Most(Vector3 motion, Vector3 normal, Vector3 moved, float lack) =>
                Vector3.Dot(motion, normal) + lack + Slack + Mathf.Min(MostSlide, SlideShare * (motion - moved).magnitude);

            // How far along normal the first rounds took the fabric: a contact may keep it there as it settles.
            float Given(int a, int b, int c, Vector3 bary, Vector3 normal) => round < WideRounds ? float.MinValue : Vector3.Dot(from[a] * bary.x + from[b] * bary.y + from[c] * bary.z, normal);

            // The contact keeping a point of the fabric at least this far along normal.
            ReFitElasticCloth.Contact Hold(int a, int b, int c, Vector3 bary, Vector3 normal, float along, float over) => new ReFitElasticCloth.Contact
            {
                a = a, b = b, c = c, bary = bary, normal = normal, weight = strength * Mathf.Max(LeastArea, over),
                amount = along - Vector3.Dot(basis[a] * bary.x + basis[b] * bary.y + basis[c] * bary.z, normal),
            };
        }

        // Skin left this deep through its own fabric (within this of the fabric that lay over it) is worth a warning.
        private const float Through = .003f, SameFabric = .03f;

        // What of the skin that was covered comes through the clothing as fitted.
        private void Limited(Vector3[] basis, Vector3[] move, MeshSnapshot body, int[] candidates, ReFitReport report, string label)
        {
            if (report == null || candidates.Length == 0) return;
            var surface = MeshSnapshot.FromWorld(Array.ConvertAll(Enumerable.Range(0, groupCount).ToArray(), g => basis[g] + move[g]), groupTriangles, false);
            var index = MeshSnapshot.BuildIndex(surface);
            var depth = new float[candidates.Length];
            Parallel.For(0, depth.Length, c =>
            {
                var skin = body.worldVertices[candidates[c]];
                var up = body.worldNormals[candidates[c]];
                var facing = SurfaceRules.Facing(surface.FaceNormals, up, Facing);
                if (index.Ray(skin, up, CoverReach, true, facing).Found) return;
                var under = index.Ray(skin, -up, DeepReach, true, facing);
                // Without fabric, or over another part of it: past a hem.
                if (!under.Found || (At(basis, Covering(under)) - At(basis, skinCover[c])).sqrMagnitude >= SameFabric * SameFabric) return;
                var nearest = index.ClosestPoint(skin, under.Distance * 1.001f);
                // On the inner side of the fabric nearest to it: one thigh a shape pushes into the other.
                if (nearest.Found && nearest.Distance > Through && Vector3.Dot(skin - nearest.Position, surface.FaceNormal(nearest.TriangleOrNone)) > 0f) depth[c] = nearest.Distance;
            });
            if (depth.Max() <= Through) return;
            // Skin with the inside of the body straight out of it, or other skin near, lines a hollow of the body: it does not show.
            var bodyIndex = body.Index();
            Parallel.For(0, depth.Length, c =>
            {
                if (depth[c] <= Through) return;
                var up = body.worldNormals[candidates[c]];
                var hit = bodyIndex.Ray(body.worldVertices[candidates[c]] + up * .0005f, up, 2f, true, TriangleRule.All);
                if (hit.Found && (hit.Distance < EnclosedReach || Vector3.Dot(body.FaceNormal(hit.TriangleOrNone), up) > 0f)) depth[c] = 0f;
            });
            int count = depth.Count(d => d > Through);
            if (count == 0) return;
            float deepest = depth.Max();
            report.Limited("cloth-fit-limited", $"{label}: {count} skin vertices still show through the clothing, up to {report.Metres(deepest) * 1000f:F1}mm. " +
                                                "Inspect the garment at individual and combined shape weights.", deepest);
        }

        private static Vector3 At(Vector3[] position, Cover cover) =>
            position[cover.a] * cover.bary.x + position[cover.b] * cover.bary.y + position[cover.c] * cover.bary.z;

        // Farther from where it is to be than it may be, having slid this much and been this far off.
        private static bool Away(Vector3 found, Vector3 expected, Vector3 slid, float off)
        {
            float most = (float)((double)SamePlace + ReFitSolverMath.Length(slid) + off);
            var delta = found - expected;
            return ReFitSolverMath.Dot(delta, delta) > (double)most * most;
        }

        // The gap each point of the fabric has at positions (its own least gap at most): what a shape keeps.
        private float[] Gaps(Vector3[] position, MeshSnapshot body, MeshBvh index)
        {
            var gaps = new float[points.Length];
            shapeLack = new float[points.Length];
            Parallel.For(0, gaps.Length, i =>
            {
                ref var p = ref points[i];
                float gap = Gap(position[p.a] * p.bary.x + position[p.b] * p.bary.y + position[p.c] * p.bary.z, p.outward, p.mask, body, index, bodyMasks,
                    out _, out _, out bool over);
                // Over no skin on the target: its gap is not known, no shape holds it.
                gaps[i] = over ? Mathf.Min(gap, p.gap) : float.NegativeInfinity;
            });
            return gaps;
        }

        // How far the fabric straight out of skin is to lie over it (less than its room, down to negative, where the skin comes
        // through coarse fabric; as far as it lies over it now, up to most); lack: what it has less than that. False: no fabric
        // lies over it there.
        private bool SkinGap(Vector3 point, Vector3 up, MeshSnapshot fabric, MeshBvh index, bool sunk, float most, out float gap, out float lack, out Cover cover)
        {
            gap = resized ? ResizedClearance : MinClearance;
            lack = 0f;
            var facing = SurfaceRules.Facing(fabric.FaceNormals, up, Facing);
            var over = index.Ray(point + up * gap, up, CoverReach, true, facing);
            cover = Covering(over);
            if (over.Found) { gap = Mathf.Max(gap, Mathf.Min(most, gap + over.Distance)); return true; }
            var hit = index.Ray(point + up * gap, -up, DeepReach, true, facing);
            if (!hit.Found) return false;
            cover = Covering(hit);
            if (sunk || resized && hit.Distance < gap + Sag) { lack = hit.Distance; return true; }
            gap -= hit.Distance;
            return gap > -Sag;
        }

        private Cover Covering(MeshBvh.Hit hit)
        {
            if (!hit.Found) return default;
            int t = hit.TriangleOrNone * 3;
            return new Cover { a = groupTriangles[t], b = groupTriangles[t + 1], c = groupTriangles[t + 2], bary = hit.Bary };
        }

        // The connected parts of the body beside its main surface: the vertices of each that are not inside it.
        private static List<List<int>> Parts(MeshSnapshot body, bool[] main, bool[] hidden, bool[] enclosed)
        {
            var part = body.Parts();
            var parts = new Dictionary<int, List<int>>();
            var result = new List<List<int>>();
            for (int v = 0; v < part.Length; v++)
            {
                if (main[v] || enclosed[v] || hidden != null && hidden[v]) continue;
                if (!parts.TryGetValue(part[v], out var list)) { parts[part[v]] = list = new List<int>(); result.Add(list); }
                list.Add(v);
            }
            return result;
        }

        // Each part the source has is on one side of the fabric, the one most of it was on as made: wholly over it (a tuft of a mane)
        // or wholly under it, where fabric is. A thick part it has nothing of (a breast) is body with all that is on it (its nipple).
        // Returns the thin ones it has nothing of.
        private List<List<int>> SettleKnown(MeshSnapshot source, bool[] sourceMain, bool[] onTrunk, List<List<int>> parts, bool[] thick, bool[] unmatched, bool[] covered, bool[] beside,
            Vector3[] at, Vector3[] up, MeshSnapshot fabric, MeshBvh index, List<int> over)
        {
            var trunk = MeshSnapshot.BuildIndex(source, TrianglesOf(source, sourceMain));
            bool[] through = new bool[covered.Length], under = new bool[covered.Length];
            foreach (var part in parts)
                Parallel.For(0, part.Count, i =>
                {
                    int v = part[i];
                    if (unmatched[v]) return;
                    var facing = SurfaceRules.Facing(fabric.FaceNormals, up[v], Facing);
                    under[v] = covered[v] && index.Ray(at[v], up[v], CoverReach, true, facing).Found;
                    if (under[v]) return;
                    // Fabric past the skin beneath the part is another side's (the hood behind the teeth).
                    var below = trunk.Ray(at[v], -up[v], DeepReach, true, SurfaceRules.Facing(source.FaceNormals, up[v], Facing));
                    var cloth = index.Ray(at[v], -up[v], DeepReach, true, facing);
                    through[v] = cloth.Found && detailOf[groupTriangles[cloth.TriangleOrNone * 3]] < 0 && (!below.Found || cloth.Distance < below.Distance + SamePlace);
                });
            var standing = new List<List<int>>();
            foreach (var part in parts)
            {
                int stout = 0, known = 0, beneath = 0, above = 0;
                float plate = 0f;
                foreach (int v in part)
                {
                    if (thick[v]) stout++;
                    if (!unmatched[v]) known++;
                    if (under[v]) beneath++;
                    if (through[v]) above++;
                    if (onTrunk[v]) plate += skinArea[v];
                }
                bool isNew = known < part.Count * KnownShare, isStout = stout * 2 > part.Count || isNew && plate > PlateArea;
                foreach (int v in part) thick[v] = isStout;
                if (isNew && isStout) continue;
                if (isNew) standing.Add(part);
                else if (above > beneath) over.AddRange(part);
                else
                {
                    foreach (int v in part) if (through[v]) covered[v] = beside[v] = true;
                    continue;
                }
                foreach (int v in part) covered[v] = beside[v] = false;
            }
            return standing;
        }

        internal static float[] SkinArea(MeshSnapshot body)
        {
            var area = new float[body.worldVertices.Length];
            for (int t = 0; t + 2 < body.triangles.Length; t += 3)
            {
                int a = body.triangles[t], b = body.triangles[t + 1], c = body.triangles[t + 2];
                float third = Vector3.Cross(body.worldVertices[b] - body.worldVertices[a], body.worldVertices[c] - body.worldVertices[a]).magnitude / 6f;
                area[a] += third; area[b] += third; area[c] += third;
            }
            return area;
        }

        // Thin parts the source has nothing of (feathers) are covered where they lie low, else over the fabric. True: some are covered.
        private bool SettleNew(List<List<int>> parts, MeshSnapshot body, MeshSnapshot fabric, MeshBvh index, bool[] grown, List<int> over)
        {
            bool any = false;
            foreach (var part in parts)
            {
                var height = new float[part.Count];
                Parallel.For(0, height.Length, i =>
                {
                    var p = body.worldVertices[part[i]];
                    var up = body.worldNormals[part[i]];
                    var hit = index.Ray(p, up, CoverReach, true, SurfaceRules.Facing(fabric.FaceNormals, up, Facing));
                    if (hit.Found) { height[i] = -hit.Distance; return; }
                    hit = index.Ray(p, -up, CoverReach, true, SurfaceRules.Facing(fabric.FaceNormals, up, Facing));
                    if (hit.Found) height[i] = hit.Distance;
                });
                float most = Mathf.Max(height);
                if (most <= 0f) continue;
                if (most > LowPart) { over.AddRange(part); continue; }
                any = true;
                foreach (int v in part) grown[v] = true;
            }
            return any;
        }

        // Skin sticking out of the fitted fabric in small islands, all of each no higher than LowIsland and the fabric closed around it:
        // of the body itself (clothing resized onto the source went around that) and of the parts lying over the fabric. Higher ones
        // (a tuft of a mane) come through whole, and covered skin farther out than LowCovered lies in a fold. Their normals become the
        // fabric's: it goes over the sides of a tip, not off them. Lowered: the skin of parts over the fabric that is now under it.
        private HashSet<int> LowIslands(MeshSnapshot body, Vector3[] basis, Vector3[] move, bool[] covered, bool[] main, List<List<int>> parts, List<int> over,
            bool[] head, bool[] hidden, bool[] enclosed, float[] hem, Vector3[] normals, out HashSet<int> lowered)
        {
            lowered = new HashSet<int>();
            var surface = MeshSnapshot.FromWorld(basis.Select((p, g) => p + move[g]).ToArray(), groupTriangles, true);
            var index = MeshSnapshot.BuildIndex(surface);
            var height = new float[body.worldVertices.Length];
            var up = new Vector3[height.Length];
            var looked = resized ? new bool[main.Length] : (bool[])main.Clone();
            foreach (int v in over) looked[v] = true;
            Parallel.For(0, height.Length, v =>
            {
                if (!looked[v] || hidden != null && hidden[v] || enclosed[v]) return;
                var hit = index.ClosestPoint(body.worldVertices[v], CoverReach);
                int t = hit.TriangleOrNone * 3;
                if (head[v] || !hit.Found || hem[groupTriangles[t]] * hit.Bary.x + hem[groupTriangles[t + 1]] * hit.Bary.y + hem[groupTriangles[t + 2]] * hit.Bary.z < HemBand)
                    height[v] = covered[v] ? 0f : float.PositiveInfinity;
                // Skin with fabric beyond it lies between two parts of it (the legs of trousers).
                else if (Vector3.Dot(body.worldVertices[v] - hit.Position, up[v] = surface.BaryNormal(hit.TriangleOrNone, hit.Bary)) > 0f)
                    height[v] = !index.Ray(body.worldVertices[v], up[v], CoverReach, true, SurfaceRules.Facing(surface.FaceNormals, up[v], -1f)).Found ? hit.Distance : covered[v] ? 0f : float.PositiveInfinity;
            });
            var low = new HashSet<int>();
            Islands(0f);
            // Tips of a part joined to more of it by skin that hardly comes out are looked at by themselves too.
            for (int v = 0; v < looked.Length; v++) if (main[v]) height[v] = 0f;
            Islands(LowRidge);
            // Of a part over the fabric, what lies under it by now and the low tips it left standing out go under it.
            foreach (var part in parts)
                if (!main[part[0]] && looked[part[0]] && part.Exists(low.Contains))
                    foreach (int v in part) if (height[v] <= 0f || low.Contains(v)) lowered.Add(v);
            return low;

            void Islands(float least)
            {
                var root = Enumerable.Range(0, height.Length).ToArray();
                int Find(int x) { while (root[x] != x) x = root[x] = root[root[x]]; return x; }
                void Join(int a, int b) { if (height[a] > least && height[b] > least) root[Find(a)] = Find(b); }
                var at = new Dictionary<Vector3, int>();
                for (int v = 0; v < height.Length; v++)
                    if (height[v] > least && !at.TryAdd(body.worldVertices[v], v)) Join(v, at[body.worldVertices[v]]);
                for (int t = 0; t + 2 < body.triangles.Length; t += 3)
                {
                    Join(body.triangles[t], body.triangles[t + 1]);
                    Join(body.triangles[t + 1], body.triangles[t + 2]);
                    Join(body.triangles[t + 2], body.triangles[t]);
                }
                float[] most = new float[height.Length], wide = new float[height.Length];
                for (int v = 0; v < height.Length; v++)
                    if (height[v] > least) { int r = Find(v); most[r] = covered[v] && height[v] > LowCovered ? float.PositiveInfinity : Mathf.Max(most[r], height[v]); wide[r] += skinArea[v]; }
                for (int v = 0; v < height.Length; v++)
                    if (height[v] > least && most[Find(v)] <= LowIsland && most[Find(v)] > MinClearance && wide[Find(v)] <= LowWide) { low.Add(v); normals[v] = up[v]; }
            }
        }

        // The way from the skin of each part over the fabric to the fabric beneath it (out of its underside, into its upper side), and
        // the room there is above the body's own skin: the fabric passes in it. Those without any are dropped.
        private void OverRooms(MeshSnapshot body)
        {
            overWay = new Vector3[overSkin.Length];
            var room = new float[overSkin.Length];
            Parallel.For(0, room.Length, k =>
            {
                var p = body.worldVertices[overSkin[k]];
                var n = body.worldNormals[overSkin[k]];
                var below = solidIndex.Ray(p, n, CoverReach, true, SurfaceRules.Facing(body.FaceNormals, -n, .1f));
                var within = solidIndex.Ray(p, -n, CoverReach, true, SurfaceRules.Facing(body.FaceNormals, n, .1f));
                bool upper = within.Found && (!below.Found || within.Distance < below.Distance);
                overWay[k] = upper ? -n : n;
                float skin = upper ? within.Distance : below.Found ? below.Distance : 0f;
                room[k] = Mathf.Min(MinClearance, skin - MinClearance);
            });
            KeepOver(room);
        }

        // Of the parts over the fabric, the skin the fitted fabric passes beneath: it stays beneath, as near as it lies.
        private void FittedOver(MeshSnapshot body, MeshSnapshot fabric, MeshBvh index)
        {
            var room = new float[overSkin.Length];
            Parallel.For(0, room.Length, k =>
            {
                var beneath = index.Ray(body.worldVertices[overSkin[k]], overWay[k], CoverReach, true, SurfaceRules.Facing(fabric.FaceNormals, -overWay[k], Facing));
                room[k] = beneath.Found ? Mathf.Min(overRoom[k], beneath.Distance) : -1f;
            });
            KeepOver(room);
        }

        private void KeepOver(float[] room)
        {
            var keep = new List<int>();
            for (int k = 0; k < room.Length; k++) if (room[k] > 0f) keep.Add(k);
            var kept = keep.ToArray();
            overSkin = Array.ConvertAll(kept, k => overSkin[k]);
            overWay = Array.ConvertAll(kept, k => overWay[k]);
            overRoom = Array.ConvertAll(kept, k => room[k]);
        }

        // The skin whose fabric straight out of it is known, of these, with its gap and lack.
        private int[] SkinGaps(int[] candidates, Vector3[] at, Vector3[] up, bool[] sunk, MeshSnapshot fabric, MeshBvh index,
            float most, bool[] grown = null, MeshSnapshot target = null, MeshSnapshot start = null, MeshBvh startIndex = null)
        {
            var known = new bool[candidates.Length];
            float[] gaps = new float[known.Length], lacks = new float[known.Length];
            var covers = new Cover[known.Length];
            Parallel.For(0, known.Length, c =>
            {
                int t = candidates[c];
                if (grown != null && grown[t])
                {
                    known[c] = SkinGap(target.worldVertices[t], target.worldNormals[t], start, startIndex, true, 0f, out gaps[c], out lacks[c], out covers[c]) &&
                               (lacks[c] < GrownSunk || At(raised, covers[c]).sqrMagnitude > RaisedLeast * RaisedLeast);
                    return;
                }
                known[c] = SkinGap(at[t], up[t], fabric, index, sunk != null && sunk[t], most, out gaps[c], out lacks[c], out covers[c]);
                if (known[c] && sunk != null && sunk[t])
                {
                    var cover = covers[c];
                    known[c] = ownKnown[cover.a] && ownKnown[cover.b] && ownKnown[cover.c] &&
                               (At(ownSkin, cover) - at[t]).magnitude < SamePlace + OwnShare * lacks[c];
                }
            });
            // The skin of the legs asks for their room, where its fabric lay nearer.
            if (resized && !wrapping && legs != null)
                for (int c = 0; c < known.Length; c++)
                {
                    float more = LeastRoom(legs[candidates[c]], roomOver[candidates[c]]) - ResizedClearance;
                    gaps[c] += more; lacks[c] += more;
                }
            int[] Kept() { var kept = new List<int>(); for (int c = 0; c < known.Length; c++) if (known[c]) kept.Add(c); return kept.ToArray(); }
            var keep = Kept();
            skinGap = Array.ConvertAll(keep, c => gaps[c]);
            skinLack = Array.ConvertAll(keep, c => lacks[c]);
            skinCover = Array.ConvertAll(keep, c => covers[c]);
            // Fabric raised over grown skin slides the more the farther it was raised.
            skinOff = Array.ConvertAll(keep, c => grown != null && grown[candidates[c]] ? OffShare * At(raised, covers[c]).magnitude : 0f);
            return Array.ConvertAll(keep, c => candidates[c]);
        }
    }
}
