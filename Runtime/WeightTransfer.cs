using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Orbiters.Toolkit.Meshes;
using UnityEngine;

namespace Orbiters.ReFit
{
    /// <summary>
    /// Skin weights of a refitted garment: it moves as the skin it lies on. Fabric whose weights equal those of the skin under it
    /// keeps its distance to it in every pose; the weights its creator gave it are those of the body it was made for (hips far
    /// down the thighs, a knee elsewhere) and the target's skin came through it as soon as it moved.
    /// <para>So each point takes the weights of the target's skin under it as fitted, evened out over the fabric
    /// (<see cref="WeightDiffusion"/>) about as far as it stands off the skin. Which limb it belongs to its creator's weights do
    /// tell: a trouser leg reaching over to the other thigh never takes that one's. Cloth that hangs loose keeps the weights it was
    /// made with: what stands far off the body, and off a limb it does not go around (a jacket's hem over the thighs, a cape). So
    /// do bones the body has no equivalent of (skirt or hood physics), and pieces their creator moves as one (a button, a
    /// buckle), which move as the fabric they sit on.</para>
    /// </summary>
    public static unsafe class WeightTransfer
    {
        // How far off the skin fabric follows it fully, and from where it hangs loose: off a limb it does not go around, off the rest.
        private const float LimbWorn = .02f, LimbLoose = .06f, BodyWorn = .05f, BodyLoose = .1f;
        // The length weights are evened out over: the fabric's distance to the skin, between these.
        private const float LeastLength = .004f, MostLength = .03f;
        // Skin faces the fabric over it: at least this dot product. Fabric that meets none within a little more than the nearest
        // skin (a lining, a fold) takes the nearest, and its surroundings count more.
        private const float Facing = .2f, FacingReach = 2f, FacingSlack = .02f, PoorTrust = .1f;
        private const float Reach = .5f;
        // Fabric with more than this share of its weight on a limb belongs to it, and skin with half of its own.
        private const float FabricOnLimb = .1f, SkinOnLimb = .5f, LimbAlone = .9f, LimbMostly = .5f;
        // Fabric goes around a limb when no gap around the limb's bone is wider than this, over at least so many points.
        private const float WidestGap = 90f;
        private const int LeastAround = 8;
        // A piece whose weights differ by no more than this is moved as one, with the fabric within PieceReach of it.
        private const float OnePiece = .02f, PieceReach = .015f;
        // Smaller changes are rounding: the vertex reports its original weights.
        private const float ChangeEpsilon = .01f;
        private const int FirstLimb = (int)BodyRegion.LeftArm, Limbs = 4;

        /// <summary>The body the clothing is worn on.</summary>
        internal sealed class Wearer
        {
            public MeshSnapshot body;
            public MeshBvh index;
            /// <summary>Per body bone, the clothing bone that moves as it does (-1: none), and its region, an arm starting at the upper arm.</summary>
            public int[] boneToNew;
            public BodyRegion[] boneRegions;
            /// <summary>Per clothing bone, the region of the body bone it stands for (unknown: none).</summary>
            public BodyRegion[] assetBoneRegions;
            /// <summary>Clothing bones the body has no equivalent of.</summary>
            public bool[] assetBoneIsExtra;
            /// <summary>The limbs' segments, joint to joint.</summary>
            public List<(BodyRegion limb, Vector3 from, Vector3 to)> segments;
            /// <summary>The body with its joints bent.</summary>
            public List<BendingCover.Bend> bends;
        }

        /// <param name="asset">The clothing as authored.</param>
        /// <param name="motion">Per welded group, the world motion of the fit.</param>
        /// <param name="wearer">The body under it as fitted.</param>
        /// <param name="assetBoneToNew">Maps an asset bone to the produced weights' bone list (-1: none).</param>
        /// <param name="newBoneCount">Length of the produced weights' bone list.</param>
        internal static BoneWeight[] Transfer(MeshSnapshot asset, Vector3[] motion, Wearer wearer, int[] assetBoneToNew, int newBoneCount,
            bool keepExtraBones, ReFitReport report, CancellationToken cancellation, out ReFitWeightTransferDebugInfo debug)
        {
            int groupCount = asset.GroupCount, vertexCount = asset.localVertices.Length;
            var positions = new Vector3[groupCount];
            for (int g = 0; g < groupCount; g++) positions[g] = asset.worldVertices[asset.groupRep[g]] + motion[g];
            var triangles = GroupTriangles(asset);
            var pieceOf = Pieces(asset, out int pieceCount);

            // The creator's weights on the bones the body has too (own, adding up to 1) and the share on bones of the clothing only.
            var authored = new Influences[groupCount];
            var own = new Influences[groupCount];
            var extraShare = new float[groupCount];
            bool skinned = !asset.rigid && asset.boneWeights != null && asset.boneWeights.Length == vertexCount;
            for (int g = 0; skinned && g < groupCount; g++)
            {
                var w = asset.boneWeights[asset.groupRep[g]];
                authored[g] = Influences.Of(w, assetBoneToNew);
                own[g] = keepExtraBones ? Influences.Of(w, assetBoneToNew, wearer.assetBoneIsExtra) : authored[g];
                float total = authored[g].Total;
                extraShare[g] = total > 1e-6f ? Mathf.Clamp01(1f - own[g].Total / total) : 0f;
                authored[g].Normalize();
                own[g].Normalize();
            }

            // The skin under each point.
            var hits = new MeshBvh.Hit[groupCount];
            var facing = new bool[groupCount];
            var limbShares = new float[groupCount * Limbs];
            var faceNormals = wearer.body.KnownFaceNormals();
            var skinLimbs = SkinLimbs(wearer);
            Parallel.For(0, groupCount, g =>
            {
                var ofItsLimb = TriangleRule.All.InMasks(skinLimbs, skinned ? FabricLimbs(asset.boneWeights[asset.groupRep[g]], wearer.assetBoneRegions) : 0);
                var nearest = wearer.index.ClosestPoint(positions[g], Reach, ofItsLimb);
                if (!nearest.Found) return;
                var faced = wearer.index.ClosestPoint(positions[g], Mathf.Min(Reach, nearest.Distance * FacingReach + FacingSlack),
                    ofItsLimb.Facing(faceNormals, asset.worldNormals[asset.groupRep[g]], Facing));
                facing[g] = faced.Found;
                hits[g] = faced.Found ? faced : nearest;
                var skin = Skin(wearer.body, hits[g]);
                for (int k = 0; k < skin.Count; k++)
                {
                    int limb = (int)wearer.boneRegions[skin.Bone(k)] - FirstLimb;
                    if (limb >= 0 && limb < Limbs) limbShares[g * Limbs + limb] += skin.Weight(k);
                }
            });
            cancellation.ThrowIfCancellationRequested();
            var around = GoesAround(wearer, positions, pieceOf, pieceCount, limbShares);

            // Each point's weights before they are evened out: the skin's where the fabric is worn, the creator's where it is loose.
            var given = new Influences[groupCount];
            var lengths = new float[groupCount];
            var trust = new float[groupCount];
            var openEdge = new bool[groupCount];
            GroupGraph.OfTriangles(triangles, groupCount, openEdge);
            int loose = 0;
            Parallel.For(0, groupCount, () => 0, (g, _, looseHere) =>
            {
                lengths[g] = LeastLength;
                trust[g] = 1f;
                given[g] = own[g];
                var hit = hits[g];
                if (!hit.Found) return looseHere + 1;
                if (!facing[g]) trust[g] = PoorTrust;
                // Evened out, an open edge would lean to its own side of it: the two sides of a fly or a slit would part.
                if (!facing[g] || !openEdge[g]) lengths[g] = Mathf.Clamp(hit.Distance, LeastLength, MostLength);
                if (own[g].IsEmpty) { given[g] = SkinWeights(wearer, hit); return looseHere; }
                float offLimb = Mathf.InverseLerp(LimbWorn, LimbLoose, hit.Distance), offBody = Mathf.InverseLerp(BodyWorn, BodyLoose, hit.Distance);
                float wrapped = 0f;
                for (int limb = 0; limb < Limbs; limb++) if (around[pieceOf[g] * Limbs + limb]) wrapped += limbShares[g * Limbs + limb];
                float worn = 1f - offBody * (1f - Mathf.Clamp01(wrapped));
                var mix = new Influences();
                var skin = Skin(wearer.body, hit);
                for (int k = 0; k < skin.Count; k++)
                {
                    int limb = (int)wearer.boneRegions[skin.Bone(k)] - FirstLimb;
                    bool open = limb >= 0 && limb < Limbs && !around[pieceOf[g] * Limbs + limb];
                    mix.Add(wearer.boneToNew[skin.Bone(k)], skin.Weight(k) * worn * (open ? 1f - offLimb : 1f));
                }
                float kept = Mathf.Max(0f, 1f - mix.Total);
                mix.Add(own[g], kept);
                mix.Normalize();
                given[g] = mix;
                lengths[g] = Mathf.Lerp(lengths[g], LeastLength, kept);
                return looseHere + (kept > .5f ? 1 : 0);
            }, count => Interlocked.Add(ref loose, count));
            cancellation.ThrowIfCancellationRequested();

            // Evened out, a few bones at a time.
            var used = new bool[newBoneCount];
            foreach (var influences in given) influences.Mark(used);
            var bones = new List<int>();
            for (int b = 0; b < newBoneCount; b++) if (used[b]) bones.Add(b);
            var diffusion = new WeightDiffusion(positions, triangles, lengths, trust);
            var fields = new double[bones.Count][];
            int unconverged = 0;
            Parallel.For(0, (bones.Count + WeightDiffusion.AtOnce - 1) / WeightDiffusion.AtOnce, n =>
            {
                int first = n * WeightDiffusion.AtOnce;
                var some = new double[Mathf.Min(WeightDiffusion.AtOnce, bones.Count - first)][];
                for (int k = 0; k < some.Length; k++)
                {
                    var field = fields[first + k] = some[k] = new double[groupCount];
                    for (int g = 0; g < groupCount; g++) field[g] = given[g][bones[first + k]];
                }
                if (!diffusion.Solve(some)) Interlocked.Increment(ref unconverged);
            });
            cancellation.ThrowIfCancellationRequested();

            var final = new BoneWeight[groupCount];
            Parallel.For(0, groupCount, g =>
            {
                int* on = stackalloc int[bones.Count];
                float* by = stackalloc float[bones.Count];
                int count = 0;
                float total = 0f;
                for (int k = 0; k < bones.Count; k++)
                {
                    float weight = (float)fields[k][g];
                    if (weight <= 0f) continue;
                    on[count] = bones[k];
                    total += by[count++] = weight;
                }
                if (total <= 1e-6f) count = 0;
                for (int k = 0; k < count; k++) by[k] /= total;
                var sum = new Influences();
                sum.AddLargest(on, by, count);
                if (extraShare[g] > 0f)
                {
                    var mixed = new Influences();
                    mixed.Add(sum, 1f - extraShare[g]);
                    mixed.Add(Influences.Of(asset.boneWeights[asset.groupRep[g]], assetBoneToNew, wearer.assetBoneIsExtra, true).Normalized(), extraShare[g]);
                    sum = mixed;
                }
                final[g] = sum.IsEmpty ? new BoneWeight { boneIndex0 = 0, weight0 = 1f } : sum.TopFour();
            });
            int whole = KeepPiecesWhole(positions, triangles, pieceOf, pieceCount, authored, final);

            // Back to the vertices, and what became of each (debug view).
            var result = new BoneWeight[vertexCount];
            debug = new ReFitWeightTransferDebugInfo
            {
                projectedByGroup = new BoneWeight[groupCount], projectedValidByGroup = new bool[groupCount],
                originalByVertex = new BoneWeight[vertexCount], originalValidByVertex = new bool[vertexCount],
                finalByVertex = result, decisionsByVertex = new ReFitWeightDecision[vertexCount]
            };
            var info = debug;
            var originals = new BoneWeight[groupCount];
            var decisions = new ReFitWeightDecision[groupCount];
            var moved = new bool[groupCount];
            Parallel.For(0, groupCount, g =>
            {
                if (hits[g].Found)
                {
                    info.projectedByGroup[g] = SkinWeights(wearer, hits[g]).TopFour();
                    info.projectedValidByGroup[g] = true;
                }
                if (authored[g].IsEmpty)
                {
                    decisions[g] = hits[g].Found ? ReFitWeightDecision.Projected : ReFitWeightDecision.Fallback;
                    return;
                }
                originals[g] = authored[g].TopFour();
                moved[g] = authored[g].Difference(Influences.Of(final[g])) > ChangeEpsilon;
                decisions[g] = extraShare[g] > .5f ? ReFitWeightDecision.ExtraPreserved
                    : moved[g] ? ReFitWeightDecision.Blended : ReFitWeightDecision.Original;
            });
            int followed = 0;
            for (int i = 0; i < vertexCount; i++)
            {
                int g = asset.groupOfVertex[i];
                result[i] = final[g];
                debug.originalByVertex[i] = originals[g];
                debug.originalValidByVertex[i] = !authored[g].IsEmpty;
                debug.decisionsByVertex[i] = decisions[g];
                if (moved[g]) followed++;
            }
            report?.Info("weights-transferred", $"Skin weights: {followed} of {vertexCount} vertices now move as the skin under them; {loose} of {groupCount} " +
                $"points hang loose and keep the weights they were made with; {whole} of {pieceCount} pieces move as one; {bones.Count} bones" +
                (unconverged > 0 ? $", {unconverged} solves stopped at their limit" : "") + ".");
            return result;
        }

        // Per body triangle, the limb it is on, or the rest of the body: one bit each, as FabricLimbs gives them.
        private static int[] SkinLimbs(Wearer wearer)
        {
            var body = wearer.body;
            var limbs = new int[body.triangles.Length / 3];
            Parallel.For(0, limbs.Length, t =>
            {
                Span<float> shares = stackalloc float[Limbs];
                for (int corner = 0; corner < 3; corner++) AddLimbs(shares, body.boneWeights[body.triangles[t * 3 + corner]], wearer.boneRegions);
                limbs[t] = 1 << Limbs;
                for (int limb = 0; limb < Limbs; limb++) if (shares[limb] >= SkinOnLimb * 3f) limbs[t] = 1 << limb;
            });
            return limbs;
        }

        // The limbs the creator put a point of the clothing on, and the rest of the body; 0 (all of it) when on none.
        private static int FabricLimbs(in BoneWeight weight, BodyRegion[] boneRegions)
        {
            Span<float> shares = stackalloc float[Limbs];
            AddLimbs(shares, weight, boneRegions);
            int limbs = 0;
            for (int limb = 0; limb < Limbs; limb++) if (shares[limb] > FabricOnLimb) limbs |= 1 << limb;
            return limbs == 0 ? 0 : limbs | 1 << Limbs;
        }

        private static void AddLimbs(Span<float> shares, in BoneWeight weight, BodyRegion[] boneRegions)
        {
            Add(shares, weight.boneIndex0, weight.weight0);
            Add(shares, weight.boneIndex1, weight.weight1);
            Add(shares, weight.boneIndex2, weight.weight2);
            Add(shares, weight.boneIndex3, weight.weight3);
            void Add(Span<float> to, int bone, float share)
            {
                int limb = share > 0f ? (int)boneRegions[bone] - FirstLimb : -1;
                if (limb >= 0 && limb < Limbs) to[limb] += share;
            }
        }

        /// <summary>Per body triangle, the limb it moves mostly with (none: -1), and whether it is that limb's <paramref name="alone"/>.</summary>
        internal static int[] LimbsOf(Wearer wearer, out bool[] alone)
        {
            var body = wearer.body;
            var limbs = new int[body.triangles.Length / 3];
            var wholly = alone = new bool[limbs.Length];
            Parallel.For(0, limbs.Length, t =>
            {
                Span<float> shares = stackalloc float[Limbs];
                for (int corner = 0; corner < 3; corner++) AddLimbs(shares, body.boneWeights[body.triangles[t * 3 + corner]], wearer.boneRegions);
                limbs[t] = -1;
                for (int limb = 0; limb < Limbs; limb++)
                {
                    if (shares[limb] <= 3f * LimbMostly) continue;
                    limbs[t] = limb; wholly[t] = shares[limb] > 3f * LimbAlone;
                }
            });
            return limbs;
        }

        /// <summary>The clothing's triangles over its welded groups, none that weld to a line.</summary>
        internal static int[] GroupTriangles(MeshSnapshot asset)
        {
            var triangles = new List<int>(asset.triangles.Length);
            for (int t = 0; t + 2 < asset.triangles.Length; t += 3)
            {
                int a = asset.groupOfVertex[asset.triangles[t]], b = asset.groupOfVertex[asset.triangles[t + 1]], c = asset.groupOfVertex[asset.triangles[t + 2]];
                if (a == b || b == c || a == c) continue;
                triangles.Add(a); triangles.Add(b); triangles.Add(c);
            }
            return triangles.ToArray();
        }

        // The separate pieces of the clothing: per group, the piece it is part of.
        private static int[] Pieces(MeshSnapshot asset, out int count)
        {
            var piece = new int[asset.GroupCount];
            for (int g = 0; g < piece.Length; g++) piece[g] = -1;
            count = 0;
            var open = new Stack<int>();
            for (int seed = 0; seed < piece.Length; seed++)
            {
                if (piece[seed] >= 0) continue;
                piece[seed] = count;
                open.Push(seed);
                while (open.Count > 0)
                    foreach (int n in asset.groupAdjacency[open.Pop()])
                        if (piece[n] < 0) { piece[n] = count; open.Push(n); }
                count++;
            }
            return piece;
        }

        // Per piece and limb, whether the fabric over the limb goes around it (a trouser leg, a sleeve, a stocking): seen from the
        // bone of one of its segments it leaves no wide gap. A jacket's hem, a skirt or a cape leaves the inner side open.
        private static bool[] GoesAround(Wearer wearer, Vector3[] positions, int[] pieceOf, int pieceCount, float[] limbShares)
        {
            var result = new bool[pieceCount * Limbs];
            var angles = new List<float>[pieceCount];
            foreach (var (region, from, to) in wearer.segments)
            {
                int limb = (int)region - FirstLimb;
                var axis = to - from;
                float length = axis.magnitude;
                if (length < 1e-4f) continue;
                axis /= length;
                var side = Vector3.Cross(axis, Mathf.Abs(axis.y) < .9f ? Vector3.up : Vector3.right).normalized;
                var other = Vector3.Cross(axis, side);
                Array.Clear(angles, 0, pieceCount);
                for (int g = 0; g < positions.Length; g++)
                {
                    if (limbShares[g * Limbs + limb] <= .5f) continue;
                    var offset = positions[g] - from;
                    float along = Vector3.Dot(offset, axis) / length;
                    if (along < -.1f || along > 1.1f) continue;
                    (angles[pieceOf[g]] = angles[pieceOf[g]] ?? new List<float>()).Add(Mathf.Atan2(Vector3.Dot(offset, other), Vector3.Dot(offset, side)) * Mathf.Rad2Deg);
                }
                for (int piece = 0; piece < pieceCount; piece++)
                {
                    var seen = angles[piece];
                    if (seen == null || seen.Count < LeastAround) continue;
                    seen.Sort();
                    float gap = seen[0] + 360f - seen[seen.Count - 1];
                    for (int k = 1; k < seen.Count; k++) gap = Mathf.Max(gap, seen[k] - seen[k - 1]);
                    if (gap < WidestGap) result[piece * Limbs + limb] = true;
                }
            }
            return result;
        }

        // Pieces weighted alike all over stay whole: they move as the nearest point of the fabric they sit on, or as they were
        // made to. Returns how many there are.
        private static int KeepPiecesWhole(Vector3[] positions, int[] triangles, int[] pieceOf, int pieceCount, Influences[] authored, BoneWeight[] final)
        {
            var first = new int[pieceCount];
            var one = new bool[pieceCount];
            for (int p = 0; p < pieceCount; p++) first[p] = -1;
            for (int g = 0; g < pieceOf.Length; g++)
            {
                int p = pieceOf[g];
                if (first[p] < 0) { first[p] = g; one[p] = !authored[g].IsEmpty; }
                else if (one[p] && authored[first[p]].Difference(authored[g]) > OnePiece) one[p] = false;
            }
            var members = new Dictionary<int, List<int>>();
            for (int g = 0; g < pieceOf.Length; g++)
            {
                if (!one[pieceOf[g]]) continue;
                if (!members.TryGetValue(pieceOf[g], out var list)) members[pieceOf[g]] = list = new List<int>();
                list.Add(g);
            }
            if (members.Count == 0) return 0;
            var soft = new bool[triangles.Length / 3];
            bool any = false;
            for (int t = 0; t < soft.Length; t++) any |= soft[t] = !one[pieceOf[triangles[t * 3]]];
            var fabric = any ? MeshSnapshot.BuildIndex(positions, triangles, null, soft) : null;
            foreach (var piece in members.Values)
            {
                var weights = authored[piece[0]].TopFour();
                float nearest = PieceReach;
                if (fabric != null)
                    foreach (int g in piece)
                    {
                        var hit = fabric.ClosestPoint(positions[g], nearest);
                        if (!hit.Found || hit.Distance >= nearest) continue;
                        nearest = hit.Distance;
                        int corner = hit.Bary.x >= hit.Bary.y && hit.Bary.x >= hit.Bary.z ? 0 : hit.Bary.y >= hit.Bary.z ? 1 : 2;
                        weights = final[triangles[hit.TriangleOrNone * 3 + corner]];
                    }
                foreach (int g in piece) final[g] = weights;
            }
            return members.Count;
        }

        // The skin's weights at a point of the body: those of its triangle's corners, a bone of several of them more than once.
        private static Influences Skin(MeshSnapshot body, in MeshBvh.Hit hit)
        {
            var result = new Influences();
            for (int corner = 0; corner < 3; corner++)
            {
                float share = hit.Bary[corner];
                if (share <= 0f) continue;
                var w = body.boneWeights[body.triangles[hit.TriangleOrNone * 3 + corner]];
                result.Append(w.boneIndex0, w.weight0 * share);
                result.Append(w.boneIndex1, w.weight1 * share);
                result.Append(w.boneIndex2, w.weight2 * share);
                result.Append(w.boneIndex3, w.weight3 * share);
            }
            return result;
        }

        private static Influences SkinWeights(Wearer wearer, in MeshBvh.Hit hit)
        {
            var skin = Skin(wearer.body, hit);
            var result = new Influences();
            for (int k = 0; k < skin.Count; k++) result.Add(wearer.boneToNew[skin.Bone(k)], skin.Weight(k));
            result.Normalize();
            return result;
        }

        /// <summary>
        /// A point's bones and their weights: a few of hundreds, so only those are kept, and in place: the threads weighing the
        /// points would wait for each other to allocate. The most a point meets are the four of each corner of the skin's
        /// triangle and its own four.
        /// </summary>
        private struct Influences
        {
            private const int Most = 16;
            private fixed int bones[Most];
            private fixed float weights[Most];
            private int count;

            public int Count => count;
            public int Bone(int k) => bones[k];
            public float Weight(int k) => weights[k];

            public bool IsEmpty => Total <= 1e-6f;

            public float Total
            {
                get
                {
                    float sum = 0f;
                    for (int k = 0; k < count; k++) sum += weights[k];
                    return sum;
                }
            }

            public float this[int bone]
            {
                get
                {
                    for (int k = 0; k < count; k++) if (bones[k] == bone) return weights[k];
                    return 0f;
                }
            }

            public static Influences Of(BoneWeight w)
            {
                var result = new Influences();
                result.Add(w.boneIndex0, w.weight0);
                result.Add(w.boneIndex1, w.weight1);
                result.Add(w.boneIndex2, w.weight2);
                result.Add(w.boneIndex3, w.weight3);
                return result;
            }

            /// <summary>In the new bone list; with <paramref name="extra"/>, only the bones it marks (or only those it does not).</summary>
            public static Influences Of(BoneWeight w, int[] toNew, bool[] extra = null, bool marked = false)
            {
                var result = new Influences();
                void Take(int bone, float weight)
                {
                    if (bone >= 0 && bone < toNew.Length && (extra == null || extra[bone] == marked)) result.Add(toNew[bone], weight);
                }
                Take(w.boneIndex0, w.weight0);
                Take(w.boneIndex1, w.weight1);
                Take(w.boneIndex2, w.weight2);
                Take(w.boneIndex3, w.weight3);
                return result;
            }

            public void Add(int bone, float weight)
            {
                if (bone < 0 || weight <= 0f) return;
                for (int k = 0; k < count; k++) if (bones[k] == bone) { weights[k] += weight; return; }
                Append(bone, weight);
            }

            /// <summary>As <see cref="Add(int, float)"/>, a bone met before listed once more.</summary>
            public void Append(int bone, float weight)
            {
                if (weight <= 0f) return;
                bones[count] = bone;
                weights[count++] = weight;
            }

            public void Add(in Influences other, float scale)
            {
                for (int k = 0; k < other.count; k++) Add(other.bones[k], other.weights[k] * scale);
            }

            public void Normalize()
            {
                float total = Total;
                if (total <= 1e-6f) { count = 0; return; }
                for (int k = 0; k < count; k++) weights[k] /= total;
            }

            public Influences Normalized() { Normalize(); return this; }

            public void Mark(bool[] used) { for (int k = 0; k < count; k++) used[bones[k]] = true; }

            /// <summary>The share of the weight on other bones than <paramref name="other"/>'s (0 the same, 1 none in common).</summary>
            public float Difference(in Influences other)
            {
                float sum = 0f;
                for (int k = 0; k < count; k++) sum += Mathf.Abs(weights[k] - other[bones[k]]);
                for (int k = 0; k < other.count; k++) if (this[other.bones[k]] == 0f) sum += other.weights[k];
                return sum * .5f;
            }

            /// <summary>The largest of a longer list, as many as leave room for a point's own four.</summary>
            public void AddLargest(int* from, float* by, int length)
            {
                int* order = stackalloc int[Most - 4];
                int kept = Largest(from, by, length, order, Most - 4);
                for (int k = 0; k < kept; k++) Append(from[order[k]], by[order[k]]);
            }

            // The places of the largest weights, largest first; equal weights keep the lower bone first.
            private static int Largest(int* bones, float* weights, int length, int* order, int most)
            {
                int kept = 0;
                for (int k = 0; k < length; k++)
                {
                    int at = kept;
                    while (at > 0 && Before(k, order[at - 1])) at--;
                    if (at == most) continue;
                    kept = Mathf.Min(most, kept + 1);
                    for (int j = kept - 1; j > at; j--) order[j] = order[j - 1];
                    order[at] = k;
                }
                return kept;
                bool Before(int a, int b) => weights[a] != weights[b] ? weights[a] > weights[b] : bones[a] < bones[b];
            }

            /// <summary>The four largest, adding up to 1; equal weights keep the lower bone first.</summary>
            public BoneWeight TopFour()
            {
                int* order = stackalloc int[4];
                int kept;
                fixed (int* on = bones) fixed (float* by = weights) kept = Largest(on, by, count, order, 4);
                float total = 0f;
                for (int k = 0; k < kept; k++) total += weights[order[k]];
                var result = new BoneWeight();
                if (kept > 0) { result.boneIndex0 = bones[order[0]]; result.weight0 = weights[order[0]] / total; }
                if (kept > 1) { result.boneIndex1 = bones[order[1]]; result.weight1 = weights[order[1]] / total; }
                if (kept > 2) { result.boneIndex2 = bones[order[2]]; result.weight2 = weights[order[2]] / total; }
                if (kept > 3) { result.boneIndex3 = bones[order[3]]; result.weight3 = weights[order[3]] / total; }
                return result;
            }
        }
    }
}
