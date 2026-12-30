using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using Unity.Burst;
using Orbiters.Toolkit.Meshes;

namespace Orbiters.ReFit
{
    /// <summary>
    /// Fits clothing from one body to another like cloth. The clothing moves with the body under it: each point takes the
    /// motion of the source skin around it (the source laid onto the target, <see cref="ReFitBodyRegistration"/>), averaged over
    /// a reach that grows with its distance from the skin. The fabric follows that motion as one elastic surface
    /// (<see cref="ReFitElasticCloth"/>) held out of the skin it covers: a push spreads over the fabric around it as cloth does.
    /// Skin that showed through the clothing on the source (fluff through a neckline, skin past a cuff) and fluff the source has
    /// no counterpart for never moves it. Clothing resized onto the source from another body goes around the source first. A body
    /// shape is draped the same way from the fitted clothing, over the target with the shape added (or taken away, when the
    /// target is fitted with it). Runs on captured arrays.
    /// </summary>
    internal sealed partial class ReFitClothFit
    {
        /// <summary>The compiled loops of the fit and of a shape's drape, once on this thread (see <see cref="ReFitRegistrationLoops.WarmUp"/>).</summary>
        internal static void WarmUp()
        {
            SkinGrid.WarmUp();
            ContactSearch.WarmUp();
            ReFitElasticKernels.WarmUp();
        }

        // Room kept between the fabric and the skin it covers: the authored room, within these bounds.
        private const float MinClearance = .0006f, MaxClearance = .003f;
        // The motion of a point is averaged over skin within this reach (at least), growing with its distance to the skin.
        private const float MinSpread = .015f, SpreadPerDistance = .3f, MaxReach = .15f;
        private const int MaxSamples = 48;
        // How far past the nearest skin the samples are looked for first.
        private const float FirstShell = .01f;
        // A target skin point has a counterpart on the source where the source laid onto it lies this close.
        private const float CounterpartReach = .012f;
        // How far out of the skin covering fabric is looked for.
        private const float CoverReach = .1f;
        // Fabric turned this far from the skin (dot of normals) does not cover it.
        private const float Facing = .3f;
        // Skin of the target's main surface the laid source does not reach (grown hips, a sculpted edit) takes the source skin
        // met along its normal: inward this far (the target is larger there) or outward (smaller).
        private const float GrownReach = .4f, ShrunkReach = .05f;
        // Rays out of the skin looking for fabric: straight out, and tilted this much (radians) around it.
        private const float RayTilt = .45f;

        /// <summary>Debug (tests only): what the fit found of the target's coverage.</summary>
        internal sealed class CoverageDebug
        {
            /// <summary>Per target vertex: covered, without a source counterpart, and that counterpart on the source.</summary>
            public bool[] covered, unmatched;
            public Vector3[] counterpartPoint, counterpartNormal;
            /// <summary>The clothing as authored (its welded groups) and the target as fitted on.</summary>
            public MeshSnapshot authored, target;
        }

        /// <summary>Debug: the target vertices the fit found covered and without a source counterpart (tests only).</summary>
        internal static Action<CoverageDebug> CoverageCaptured;
        // Pieces this small (a button, a stud) move as one.
        internal const float DetailExtent = .03f;

        private readonly MeshSnapshot asset;
        private readonly int groupCount;
        private readonly SurfaceBinding[] made;
        private readonly int[] groupTriangles;
        private readonly List<int>[] adjacency;
        private readonly GroupGraph graph;
        private readonly BodyRegion[] regions;
        private readonly int[] detailOf;
        private readonly List<int>[] details;
        private readonly CancellationToken cancellation;

        // The fitted clothing and the target skin samples of each group, for shapes added to the fit.
        private Vector3[] fitted;
        private int[][] shapeSamples;
        private float[][] shapeWeights;
        private bool[] shapeCovered;
        private int[] shapeCandidates;
        // The target as FromWorld derives it, for shaped bodies derived again only where a frame moves the skin.
        private MeshSnapshot.WorldSurface shapeSurface;
        public ReFitClothFit(MeshSnapshot asset, SurfaceBinding[] sourceBindings, MeshSnapshot source, BodyRegion[] groupRegions,
            CancellationToken cancellation)
        {
            this.asset = asset;
            this.cancellation = cancellation;
            groupCount = asset.GroupCount;
            made = sourceBindings;
            regions = groupRegions;
            adjacency = asset.groupAdjacency;
            graph = GroupGraph.Of(adjacency);
            var tris = new List<int>(asset.triangles.Length);
            for (int t = 0; t + 2 < asset.triangles.Length; t += 3)
            {
                int a = asset.groupOfVertex[asset.triangles[t]], b = asset.groupOfVertex[asset.triangles[t + 1]], c = asset.groupOfVertex[asset.triangles[t + 2]];
                if (a == b || b == c || a == c) continue;
                tris.Add(a); tris.Add(b); tris.Add(c);
            }
            groupTriangles = tris.ToArray();
            Details(out detailOf, out details);
        }

        // ------------------------------------------------------------------
        // The fit
        // ------------------------------------------------------------------

        /// <summary>
        /// The world motion of each group from the source body onto the target. <paramref name="falloff"/> scales the motion along
        /// the body (accessories far from the skin), never the drape.
        /// </summary>
        /// <param name="targetRegions">The target's triangle regions, or null: skin of the head near a collar is not under it.</param>
        public Vector3[] Fit(MeshSnapshot source, int[] sourceTriangleMasks, ReFitBodyRegistration registration, MeshSnapshot target,
            MeshBvh targetIndex, BodyRegion[] targetRegions, float[] falloff, ReFitReport report, Action<float> progress)
        {
            var authored = Worn(null);
            MeshBvh outerSource = null;
            bodyMasks = targetMasks;
            if (!resized)
                return Fit(authored, source, ref outerSource, sourceTriangleMasks, registration, target, targetIndex, HeadVertices(target, targetRegions), falloff, report, progress);
            // Clothing of another body goes around the body it was resized onto first, and from there onto the target.
            wrapping = true;
            bodyMasks = sourceTriangleMasks;
            var wrap = Fit(authored, source, ref outerSource, sourceTriangleMasks, ReFitBodyRegistration.OntoItself(source), source, source.Index(),
                HeadVertices(source, sourceTriangleMasks), null, report, p => progress?.Invoke(p * .4f));
            wrapping = false;
            bodyMasks = targetMasks;
            for (int g = 0; g < groupCount; g++) authored[g] += wrap[g];
            var fit = Fit(authored, source, ref outerSource, sourceTriangleMasks, registration, target, targetIndex, HeadVertices(target, targetRegions), falloff, report,
                p => progress?.Invoke(.4f + p * .6f));
            for (int g = 0; g < groupCount; g++) fit[g] += wrap[g];
            return fit;
        }

        /// <summary>
        /// Takes the clothing as it lies on the target (authored plus <paramref name="fit"/>, or as authored): what it covers there
        /// and the room it keeps, for shapes added to it (<see cref="PrepareShapes"/>).
        /// </summary>
        public void Rest(Vector3[] fit, MeshSnapshot target, int[] targetTriangleMasks, MeshBvh targetIndex, BodyRegion[] targetRegions, ReFitReport report)
        {
            resting = true;
            bodyMasks = targetMasks;
            MeshBvh outer = null;
            Fit(Worn(fit), target, ref outer, targetTriangleMasks, ReFitBodyRegistration.OntoItself(target), target, targetIndex, HeadVertices(target, targetRegions), null, report, null);
        }

        // The clothing as authored, moved by a fit (or not).
        private Vector3[] Worn(Vector3[] fit)
        {
            var worn = new Vector3[groupCount];
            for (int g = 0; g < groupCount; g++) worn[g] = asset.worldVertices[asset.groupRep[g]] + (fit != null ? fit[g] : Vector3.zero);
            return worn;
        }

        private static bool[] HeadVertices(MeshSnapshot body, BodyRegion[] regions)
        {
            var head = new bool[body.worldVertices.Length];
            if (regions != null)
                for (int t = 0; t < regions.Length; t++)
                    if (regions[t] == BodyRegion.Head)
                        for (int k = 0; k < 3; k++) head[body.triangles[t * 3 + k]] = true;
            return head;
        }

        private static bool[] HeadVertices(MeshSnapshot body, int[] masks) =>
            HeadVertices(body, masks != null ? Array.ConvertAll(masks, m => m == SurfaceBindingSolver.RegionMask(BodyRegion.Head) ? BodyRegion.Head : BodyRegion.Unknown) : null);

        private Vector3[] Fit(Vector3[] authored, MeshSnapshot source, ref MeshBvh outerSource, int[] sourceTriangleMasks, ReFitBodyRegistration registration, MeshSnapshot target,
            MeshBvh targetIndex, bool[] head, float[] falloff, ReFitReport report, Action<float> progress)
        {
            var steps = new ReFitEngine.StepTimer();
            // 1. The motion of the skin under each group (the skin around it where none is under it).
            this.authored = authored;
            var authoredSurface = MeshSnapshot.FromWorld(authored, groupTriangles, false);
            var authoredIndex = MeshSnapshot.BuildIndex(authoredSurface);
            var sourceIndex = source.Index();
            var motions = new Vector3[groupCount];
            BodyPoints skin = null;
            int[][] samples = null;
            float[][] weights = null;
            // Wrapping uses OntoItself. Every skin sample moves by zero and only ownKnown
            // determines trust, so no source coverage, neighbourhood or sample weights are needed.
            if (!wrapping)
            {
                var sourceCovered = new bool[source.worldVertices.Length];
                using (var pin = authoredIndex.PinScope())
                {
                    var rays = new CoverageRays(pin.View, authoredSurface);
                    Parallel.For(0, sourceCovered.Length, v =>
                        sourceCovered[v] = rays.Covered(source.worldVertices[v], source.worldNormals[v]));
                }
                skin = BodyPoints.FromSource(source, sourceTriangleMasks, registration, sourceCovered);
                Samples(authored, skin, sourceIndex, out samples, out weights);
                Parallel.For(0, groupCount, g =>
                {
                    var motion = Vector3.zero;
                    var s = samples[g];
                    for (int k = 0; k < s.Length; k++) motion += skin.motion[s[k]] * weights[g][k];
                    motions[g] = motion * (falloff != null ? falloff[g] : 1f);
                });
            }
            pieceSkin = PieceSkin(source, authoredSurface);
            FollowSkin(source, registration.registered, falloff, motions);
            // Even a zero motion goes through the rounded rigid transform of each detail.
            MoveAsOne(authored, motions);
            steps.Lap("motion");
            var start = new Vector3[groupCount];
            for (int g = 0; g < groupCount; g++) start[g] = authored[g] + motions[g];
            progress?.Invoke(.3f);
            cancellation.ThrowIfCancellationRequested();
            float largest = 0f, total = 0f;
            for (int g = 0; g < groupCount; g++) { float m = (start[g] - authored[g]).magnitude; largest = Mathf.Max(largest, m); total += m; }
            report?.Info("cloth-fit-motion", $"The skin under the clothing moves it by {report.Metres(total / Mathf.Max(1, groupCount)) * 1000f:0.0} mm on average, " +
                                             $"{report.Metres(largest) * 1000f:0} mm at most.");

            // 2. Which target skin the fabric covers: where its counterpart on the source was under the authored fabric.
            var registered = MeshSnapshot.FromWorld(registration.registered, source.triangles, false);
            registered.hiddenTriangles = source.hiddenTriangles;
            var registeredIndex = wrapping ? sourceIndex : MeshSnapshot.BuildIndex(registered);
            int targetCount = target.worldVertices.Length;
            var covered = new bool[targetCount];
            var unmatched = new bool[targetCount];
            // Its counterpart lies beneath it, out of reach of the registration (hips twice the source's).
            var beyond = new bool[targetCount];
            // The skin the fabric rests on: also the body's skin beside it, where it was made for this body (thin links and hems cover
            // none of the skin they lie on).
            var beside = new bool[targetCount];
            var sunk = new bool[targetCount];
            steps.Lap("indices");
            var hem = wrapping ? HemDistance() : null;
            var counterpartPoint = new Vector3[targetCount];
            var counterpartNormal = new Vector3[targetCount];
            var hidden = target.HiddenVertices();
            var main = target.MainSurface();
            var sourceMain = source.MainSurface();
            var onTrunk = new bool[targetCount];
            var enclosed = Enclosed(target, targetIndex);
            // The body's own skin well away from the clothing plays no part.
            var nearest = Vector3.one * float.MaxValue;
            var furthest = -nearest;
            for (int g = 0; g < groupCount; g++)
            {
                nearest = Vector3.Min(nearest, Vector3.Min(start[g], authored[g]));
                furthest = Vector3.Max(furthest, Vector3.Max(start[g], authored[g]));
            }
            bool Far(int t)
            {
                Vector3 p = target.worldVertices[t], before = nearest - p, past = p - furthest;
                return main[t] && Mathf.Max(Mathf.Max(before.x, before.y), Mathf.Max(before.z, Mathf.Max(past.x, Mathf.Max(past.y, past.z)))) > GrownReach;
            }
            using var authoredPin = authoredIndex.PinScope();
            var authoredRays = new CoverageRays(authoredPin.View, authoredSurface);
            Parallel.For(0, targetCount, t =>
            {
                if (hidden != null && hidden[t] || Far(t)) return;
                var p = target.worldVertices[t];
                var n = target.worldNormals[t];
                var facing = SurfaceRules.Facing(registered.FaceNormals, n, Facing);
                var counterpart = registeredIndex.ClosestPoint(p, CounterpartReach, facing);
                if (!counterpart.Found && main[t] && !head[t])
                {
                    // Grown skin: the skin beneath it on the laid source, or above it where the target is smaller, whichever is
                    // nearer: a ray in through a thigh smaller than the source's goes on to the
                    // other thigh.
                    var inward = registeredIndex.Ray(p, -n, GrownReach, true, facing);
                    var outward = registeredIndex.Ray(p, n, ShrunkReach, true, facing);
                    counterpart = outward.Found && (!inward.Found || outward.Distance < inward.Distance) ? outward : inward;
                    beyond[t] = counterpart.Found && !outward.Found;
                }
                if (!counterpart.Found) { unmatched[t] = true; beside[t] = !resized && main[t]; return; }
                var sp = source.BaryPoint(counterpart.TriangleOrNone, counterpart.Bary);
                var sn = source.BaryNormal(counterpart.TriangleOrNone, counterpart.Bary);
                covered[t] = authoredRays.Covered(sp, sn) && !Behind(sp, sn, source, sourceIndex, authoredSurface, authoredIndex);
                if (!covered[t] && wrapping) covered[t] = sunk[t] = Sunk(sp, sn, authoredSurface, authoredIndex, hem);
                beside[t] = covered[t] || !resized && main[t];
                onTrunk[t] = sourceMain[source.triangles[counterpart.TriangleOrNone * 3]];
                counterpartPoint[t] = sp;
                counterpartNormal[t] = sn;
            });
            progress?.Invoke(.4f);
            CoverageCaptured?.Invoke(new CoverageDebug { covered = covered, unmatched = unmatched, counterpartPoint = counterpartPoint,
                counterpartNormal = counterpartNormal, authored = authoredSurface, target = target });

            steps.Lap("covered skin");

            // 3. The drape over the target.
            var grown = new bool[targetCount];
            raised = null;
            skinArea = SkinArea(target);
            var over = new List<int>();
            var thick = new bool[targetCount];
            Parallel.For(0, targetCount, t => thick[t] = !enclosed[t] && !Far(t) && Thick(target.worldVertices[t], target.worldNormals[t], target, targetIndex));
            var parts = Parts(target, main, hidden, enclosed);
            var standing = SettleKnown(source, sourceMain, onTrunk, parts, thick, unmatched, covered, beside, counterpartPoint, counterpartNormal, authoredSurface, authoredIndex, over);
            if (!wrapping)
            {
                for (int t = 0; t < targetCount; t++) grown[t] = (unmatched[t] || beyond[t] && covered[t]) && !head[t] && thick[t];
                raised = Raise(start, target, grown, main);
                for (int g = 0; raised != null && g < groupCount; g++) { motions[g] += raised[g]; start[g] += raised[g]; }
            }
            // Only parts of the body and grown skin look at the start surface's normals.
            var startSurface = raised != null || standing.Count > 0 ? MeshSnapshot.FromWorld(start, groupTriangles, false) : null;
            var startIndex = wrapping && details.Length == 0 ? authoredIndex : MeshSnapshot.BuildIndex(start, groupTriangles);
            bool anyGrown = raised != null | SettleNew(standing, target, startSurface, startIndex, grown, over);
            if (anyGrown) raised ??= new Vector3[groupCount];
            var under = new bool[targetCount];
            Parallel.For(0, targetCount, t => under[t] = (covered[t] || anyGrown && grown[t]) && (hidden == null || !hidden[t]) && startIndex.ClosestPoint(target.worldVertices[t], GrownReach).Found);
            if (anyGrown)
            {
                hem ??= HemDistance();
                using var startPin = startIndex.PinScope();
                var startRays = new CoverageRays(startPin.View, startSurface);
                Parallel.For(0, targetCount, t => grown[t] = grown[t] && under[t] &&
                    (startRays.Covered(target.worldVertices[t], target.worldNormals[t]) ||
                     Sunk(target.worldVertices[t], target.worldNormals[t], startSurface, startIndex, hem)));
                for (int t = 0; t < targetCount; t++) { covered[t] |= grown[t]; beside[t] |= grown[t]; }
            }
            else grown = null;
            var near = new bool[targetCount];
            for (int t = 0; t < targetCount; t++) near[t] = covered[t] && under[t] && !(sunk[t] && head[t]) && !enclosed[t];
            var candidateList = new List<int>();
            for (int t = 0; t < targetCount; t++) if (near[t]) candidateList.Add(t);
            var skinTrust = new float[skin?.position.Length ?? 0];
            // A point can contribute to many groups. Mark the union once before the parallel walk.
            if (samples != null)
                foreach (var group in samples)
                    foreach (int k in group) skinTrust[k] = -1f;
            Parallel.For(0, skinTrust.Length, k =>
            {
                if (skinTrust[k] == 0f) return;
                var laid = targetIndex.ClosestPoint(skin.position[k] + skin.motion[k], MaxReach);
                float apart = (laid.Found ? laid.Distance : MaxReach) / CounterpartReach;
                skinTrust[k] = 1f / (1f + apart * apart);
            });
            steps.Lap("grown skin");
            BuildSolid(target, main, beside, enclosed);
            overSkin = over.ToArray();
            OverRooms(target);
            // Wrapping and final placement share the source, including its enclosure tests and face mask.
            outerSource ??= MeshSnapshot.BuildIndex(source, Outer(source, source == target ? enclosed : Enclosed(source, sourceIndex)));
            BuildPoints(made, source, outerSource, sourceTriangleMasks,
                registered, target, targetIndex, resized ? FabricUp(authoredSurface, authoredIndex) : null);
            steps.Lap("points");
            if (wrapping) Lift(motions);
            BuildElastic(authoredSurface, authoredIndex, sourceIndex, samples, weights, skin?.motion, skinTrust, motions);
            var candidates = SkinGaps(candidateList.ToArray(), counterpartPoint, counterpartNormal, sunk, authoredSurface, authoredIndex, 0f, grown, target, startSurface, startIndex);
            for (int c = 0; c < candidates.Length; c++)
                if (grown != null && grown[candidates[c]]) counterpartPoint[candidates[c]] = target.worldVertices[candidates[c]] - At(motions, skinCover[c]);
            if (!wrapping && !resting && tightness != ReFitSettings.AsMade) Tighten(target, targetIndex, falloff, motions);
            steps.Lap("elastic system");
            var followed = resting ? null : Followed(motions);
            steps.Lap("following the skin");
            report?.Info("cloth-fit-timing", "Setting up the drape: " + steps);
            if (resting) return null;
            double[] begun = null;
            var fit = Draped(.4f, .9f);
            // Going around the source is a step of the fit: nobody sees what still shows through it there, only on the target.
            if (wrapping)
            {
                progress?.Invoke(1f);
                return fit;
            }
            // 4. What still sticks out of it a little (the tips of short fur) goes under it too.
            var normals = (Vector3[])target.worldNormals.Clone();
            var low = LowIslands(target, authored, fit, covered, main, parts, over, head, hidden, enclosed, hem ?? HemDistance(), normals, out var lowered);
            if (low.Count == 0) return Checked(fit);
            grown ??= new bool[targetCount];
            raised ??= new Vector3[groupCount];
            startSurface ??= MeshSnapshot.FromWorld(start, groupTriangles, false);
            foreach (int t in low) { grown[t] = covered[t] = beside[t] = true; skinArea[t] = Mathf.Max(skinArea[t], TipArea); }
            target = new MeshSnapshot { worldVertices = target.worldVertices, worldNormals = normals, triangles = target.triangles, hiddenTriangles = target.hiddenTriangles };
            target.CacheFaceNormals();
            BuildSolid(target, main, beside, enclosed);
            if (lowered.Count > 0)
            {
                overSkin = over.FindAll(v => !lowered.Contains(v)).ToArray();
                OverRooms(target);
            }
            candidateList.RemoveAll(low.Contains);
            candidateList.AddRange(low);
            candidates = SkinGaps(candidateList.ToArray(), counterpartPoint, counterpartNormal, sunk, authoredSurface, authoredIndex, 0f, grown, target, startSurface, startIndex);
            for (int c = 0; c < candidates.Length; c++)
                if (low.Contains(candidates[c])) counterpartPoint[candidates[c]] = target.worldVertices[candidates[c]] - At(motions, skinCover[c]);
            report?.Info("cloth-fit-low", $"{low.Count} skin vertices stuck out of the fit in small islands: it goes over them.");
            return Checked(Draped(.9f, 1f));

            Vector3[] Checked(Vector3[] fitted)
            {
                Limited(authored, fitted, target, candidates, report, "the fit");
                progress?.Invoke(1f);
                return fitted;
            }

            Vector3[] Draped(float from, float to) => Drape(authored, motions, followed, ref begun, target, solidIndex, candidates, Array.ConvertAll(points, p => p.gap), skinGap,
                Array.ConvertAll(points, p => p.lack + p.apart), skinLack, Array.ConvertAll(points, p => p.motion),
                Array.ConvertAll(candidates, t => target.worldVertices[t] - counterpartPoint[t]), Array.ConvertAll(points, p => p.at), report, "the fit",
                p => progress?.Invoke(from + (to - from) * p));
        }

        // ------------------------------------------------------------------
        // Shapes added to the fit
        // ------------------------------------------------------------------

        /// <summary>The fitted clothing (authored plus <paramref name="fit"/>) on the target, for <see cref="Shape"/>.</summary>
        public void PrepareShapes(Vector3[] fit, MeshSnapshot target, int[] targetTriangleMasks)
        {
            fitted = Worn(fit);
            // The target skin the fitted fabric covers keeps it covered while the shape moves it.
            var surface = MeshSnapshot.FromWorld(fitted, groupTriangles, false);
            var index = MeshSnapshot.BuildIndex(surface);
            int count = target.worldVertices.Length;
            shapeCovered = new bool[count];
            var hidden = target.HiddenVertices();
            var near = new bool[count];
            using var shapePin = index.PinScope();
            var shapeRays = new CoverageRays(shapePin.View, surface);
            Parallel.For(0, count, t =>
            {
                if (hidden != null && hidden[t]) return;
                var p = target.worldVertices[t];
                shapeCovered[t] = shapeRays.Covered(p, target.worldNormals[t]);
                near[t] = shapeCovered[t] && index.ClosestPoint(p, CoverReach).Found;
            });
            var candidates = new List<int>();
            for (int t = 0; t < count; t++) if (shapeCovered[t] && near[t]) candidates.Add(t);
            shapeCandidates = candidates.ToArray();
            var skin = BodyPoints.FromTarget(target, targetTriangleMasks, shapeCovered);
            Samples(fitted, skin, target.Index(), out shapeSamples, out shapeWeights);
            shapeSurface = MeshSnapshot.WorldSurface.Of(target.worldVertices, target.triangles);
            shapeGaps = Gaps(fitted, target, solidIndex);
            shapeCandidates = SkinGaps(shapeCandidates, target.worldVertices, target.worldNormals, null, surface, index, MostShapeRoom);
            FittedOver(target, surface, index);
        }

        /// <summary>
        /// The world motion of each group for a body shape moving the target's vertices by <paramref name="shapeMotion"/>, from the
        /// fitted clothing (<see cref="PrepareShapes"/>). Thread safe: shapes may be draped concurrently.
        /// </summary>
        public Vector3[] Shape(MeshSnapshot target, Vector3[] shapeMotion, float[] falloff, ReFitReport report, string shapeName,
            int smoothingIterations = 0, float smoothingStrength = 0f)
        {
            if (fitted == null) throw new InvalidOperationException("PrepareShapes first.");
            var motions = new Vector3[groupCount];
            Parallel.For(0, groupCount, g =>
            {
                var motion = Vector3.zero;
                var s = shapeSamples[g];
                for (int k = 0; k < s.Length; k++) motion += shapeMotion[s[k]] * shapeWeights[g][k];
                motions[g] = motion * (falloff != null ? falloff[g] : 1f);
            });
            DeltaField.Smooth(motions, graph, smoothingIterations, smoothingStrength);
            MoveAsOne(fitted, motions);
            var shaped = new Vector3[target.worldVertices.Length];
            for (int i = 0; i < shaped.Length; i++) shaped[i] = target.worldVertices[i] + shapeMotion[i];
            // FromWorld's normals, derived again only around the skin the frame moves (the same bits).
            var body = MeshSnapshot.MovedSurface(shapeSurface, shaped);
            body.hiddenTriangles = target.hiddenTriangles;
            // The skin's hierarchy follows the frame where it moves the skin: the same answers as one built anew.
            var solid = solidIndex.Clone(shaped);
            solid.RefitTriangles(MeshSnapshot.MovedTriangles(target.triangles, shapeMotion));
            // Skin moving out past the fabric's own motion keeps the room it had: another shape may move it out again.
            var rooms = new float[shapeCandidates.Length];
            for (int c = 0; c < rooms.Length; c++)
                rooms[c] = Mathf.Min(skinGap[c], ShapeRoom + ShapeShare * (shapeMotion[shapeCandidates[c]] - At(motions, skinCover[c])).magnitude);
            double[] begun = null;
            var move = Drape(fitted, motions, Followed(motions), ref begun, body, solid, shapeCandidates, shapeGaps, rooms, shapeLack, skinLack,
                Array.ConvertAll(points, p => motions[p.a] * p.bary.x + motions[p.b] * p.bary.y + motions[p.c] * p.bary.z),
                Array.ConvertAll(shapeCandidates, t => shapeMotion[t]), null, report, "'" + shapeName + "'", null);
            Limited(fitted, move, body, shapeCandidates, report, "'" + shapeName + "'");
            return move;
        }

        // Small pieces (a chain's links, a button) move as one: each piece takes the rigid motion (a turn and a move) closest to
        // the moves asked of its groups, so it turns with the skin under it and keeps its shape. Groups of one link on either
        // side of a body boundary (neck and chest) would otherwise move apart and tear it.
        private void MoveAsOne(Vector3[] basis, Vector3[] move)
        {
            foreach (var piece in details) RigidFit.Apply(piece, basis, move);
        }

        /// <summary>
        /// Skin at point (turned up) is under the fabric: fabric turned the same way is met straight out of the skin, or along
        /// two of four rays tilted around it (skin in a fold of the body, where the fabric bridges the fold). Skin past a hem
        /// is not under it, however close.
        /// </summary>
        [BurstCompile]
        private readonly unsafe struct CoverageRays
        {
            private readonly BvhView tree;
            private readonly Vector3[] normals;
            private readonly float cosine, sine;
            private readonly bool compiled;

            // The caller keeps the index pinned until its workers have joined.
            public CoverageRays(BvhView tree, MeshSnapshot surface)
            {
                this.tree = tree;
                normals = surface.FaceNormals;
                cosine = Mathf.Cos(RayTilt);
                sine = Mathf.Sin(RayTilt);
                compiled = MeshBvh.QueriesCompiled && ReFitBurst.Entries.Ready(() => CoveredCompiled(default, null, default, default, 0, 0));
            }

            public bool Covered(Vector3 point, Vector3 up)
            {
                fixed (Vector3* faces = normals)
                    return (compiled ? CoveredCompiled(tree, faces, point, up, cosine, sine)
                                     : Test(tree, faces, point, up, cosine, sine)) != 0;
            }

            [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.Standard, CompileSynchronously = true)]
            private static int CoveredCompiled(in BvhView tree, Vector3* faces, in Vector3 point, in Vector3 up, float c, float s) =>
                Test(tree, faces, point, up, c, s);

            private static int Test(in BvhView tree, Vector3* faces, Vector3 point, Vector3 up, float c, float s)
            {
                if (tree.NodeCount == 0) return 0;
                var filter = new ContactSearch.Filter { faces = faces, direction = up, minimum = Facing };
                var origin = point + up * .0005f;
                BvhKernels.Raycast(tree, origin, ReFitSolverMath.Normalized(up), CoverReach, true, true, ref filter, out var hit);
                if (hit.Triangle >= 0) return 1;
                var side = ReFitSolverMath.Unit(ReFitSolverMath.Cross(up, Mathf.Abs(up.y) < .9f ? Vector3.up : Vector3.right));
                var other = ReFitSolverMath.Cross(up, side);
                var straight = up * c;
                int hits = 0;
                for (int k = 0; k < 4; k++)
                {
                    if (hits + 4 - k < 2) break;
                    var around = k == 0 ? side : k == 1 ? -side : k == 2 ? other : -other;
                    BvhKernels.Raycast(tree, origin, ReFitSolverMath.Normalized(straight + around * s), CoverReach, true, true, ref filter, out hit);
                    if (hit.Triangle >= 0 && ++hits >= 2) return 1;
                }
                return 0;
            }
        }

        // Skin whose fabric straight out of it lies past other skin of its body (the underside of a feather) holds none of it.
        private static bool Behind(Vector3 point, Vector3 up, MeshSnapshot body, MeshBvh bodyIndex, MeshSnapshot fabric, MeshBvh index)
        {
            var origin = point + up * .0005f;
            var cover = index.Ray(origin, up, CoverReach, true, SurfaceRules.Facing(fabric.FaceNormals, up, Facing));
            return cover.Found && bodyIndex.Ray(origin, up, cover.Distance, true, SurfaceRules.Facing(body.FaceNormals, -up, .1f)).Found;
        }

        // ------------------------------------------------------------------
        // Motion samples
        // ------------------------------------------------------------------

        /// <summary>
        /// Per group, the body points whose motion it takes and their weights: points turned towards it, of a compatible region,
        /// within a reach growing with its distance to the body, weighted down from the nearest.
        /// </summary>
        private void Samples(Vector3[] points, BodyPoints body, MeshBvh bodyIndex, out int[][] samples, out float[][] weights)
        {
            samples = new int[groupCount][];
            weights = new float[groupCount][];
            SkinGrid.Gather(body, points, bodyIndex, regions, samples, weights);
        }

        // Pieces of the clothing (connected groups) small enough to move as one.
        private void Details(out int[] of, out List<int>[] pieces) => pieces = RigidFit.Pieces(asset, DetailExtent, out of);

        private static Vector3[] Normals(Vector3[] positions, int[] triangles, int count, Vector3[] into = null)
        {
            var normals = into ?? new Vector3[count];
            if (into != null) Array.Clear(normals, 0, count);
            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
                var n = Vector3.Cross(positions[b] - positions[a], positions[c] - positions[a]);
                normals[a] += n; normals[b] += n; normals[c] += n;
            }
            for (int i = 0; i < count; i++) normals[i] = MeshSnapshot.Unit(normals[i]);
            return normals;
        }

        /// <summary>Welded skin points of a body with their normal, regions and motion, in a grid for radius queries.</summary>
        private sealed class BodyPoints
        {
            public const float Cell = .02f;
            public Vector3[] position, normal, motion;
            public int[] mask;
            /// <summary>The point is under the fabric.</summary>
            public bool[] under;
            // Per body vertex, its point (welded); -1 for hidden skin.
            private int[] pointOf;
            public readonly List<int> visiblePoints = new List<int>();
            private MeshSnapshot body;

            public static BodyPoints FromSource(MeshSnapshot source, int[] triangleMasks, ReFitBodyRegistration registration, bool[] covered)
            {
                var points = Build(source, triangleMasks, covered);
                points.motion = new Vector3[points.position.Length];
                for (int v = 0; v < source.worldVertices.Length; v++)
                {
                    int k = points.pointOf[v];
                    if (k >= 0) points.motion[k] = registration.registered[v] - source.worldVertices[v];
                }
                return points;
            }

            /// <summary>Points indexed by target vertex (a shape moves each vertex): no welding, every visible vertex.</summary>
            public static BodyPoints FromTarget(MeshSnapshot target, int[] triangleMasks, bool[] covered) => Build(target, triangleMasks, covered, false);

            private static BodyPoints Build(MeshSnapshot body, int[] triangleMasks, bool[] covered, bool weld = true)
            {
                int vertexCount = body.worldVertices.Length;
                var visible = new bool[vertexCount];
                var vertexMask = new int[vertexCount];
                for (int t = 0; t < body.triangles.Length / 3; t++)
                {
                    bool hidden = body.hiddenTriangles != null && body.hiddenTriangles[t];
                    for (int k = 0; k < 3; k++)
                    {
                        int v = body.triangles[t * 3 + k];
                        if (!hidden) visible[v] = true;
                        if (triangleMasks != null) vertexMask[v] |= triangleMasks[t];
                    }
                }
                var points = new BodyPoints { body = body, pointOf = new int[vertexCount] };
                var positions = new List<Vector3>();
                var normals = new List<Vector3>();
                var masks = new List<int>();
                var unders = new List<bool>();
                var byPosition = weld ? new Dictionary<Vector3, int>() : null;
                for (int v = 0; v < vertexCount; v++)
                {
                    points.pointOf[v] = -1;
                    if (!visible[v]) continue;
                    var p = body.worldVertices[v];
                    bool isUnder = covered != null && covered[v];
                    if (weld && byPosition.TryGetValue(p, out int existing))
                    {
                        points.pointOf[v] = existing;
                        masks[existing] |= vertexMask[v];
                        unders[existing] |= isUnder;
                        continue;
                    }
                    int k = weld ? positions.Count : v;
                    if (!weld)
                    {
                        // Indexed by vertex: fill the gaps of hidden vertices.
                        while (positions.Count < v) { positions.Add(Vector3.zero); normals.Add(Vector3.zero); masks.Add(0); unders.Add(false); }
                    }
                    positions.Add(p);
                    normals.Add(body.worldNormals[v]);
                    masks.Add(vertexMask[v]);
                    unders.Add(isUnder);
                    if (weld) byPosition[p] = k;
                    points.pointOf[v] = k;
                    points.visiblePoints.Add(k);
                }
                if (!weld) while (positions.Count < vertexCount) { positions.Add(Vector3.zero); normals.Add(Vector3.zero); masks.Add(0); unders.Add(false); }
                points.under = unders.ToArray();
                points.position = positions.ToArray();
                points.normal = normals.ToArray();
                points.mask = masks.ToArray();
                return points;
            }

            public int NearestCorner(int triangle, Vector3 bary)
            {
                int corner = bary.x >= bary.y && bary.x >= bary.z ? 0 : bary.y >= bary.z ? 1 : 2;
                return pointOf[body.triangles[triangle * 3 + corner]];
            }
        }
    }
}
