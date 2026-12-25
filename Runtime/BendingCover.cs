using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Orbiters.Toolkit.Meshes;
using UnityEngine;

namespace Orbiters.ReFit
{
    /// <summary>
    /// Keeps the skin covered while the joints bend. Fabric weighted like the skin under it stays over skin that moves as one; at a
    /// joint three things still bare it, and they only show with the wearer bent, so it is bent (<see cref="Bend"/>) and looked at:
    /// <list type="bullet">
    /// <item>Fabric that spans the hollow of a joint turns in with the limb before the skin deep in the hollow does. No weights
    /// change that: where such skin shows, the fabric is drawn into the hollow at rest, but for hems, which keep their line;
    /// what is still under the skin then, bent, comes out again by as much as that.</item>
    /// <item>Limbs that pass through each other at rest (thick thighs) hide fabric lying inside their skin until they part: there
    /// it is raised out of the skin of its own limb, into the other.</item>
    /// <item>Fabric lying close comes a millimetre or two through skin that rounds more as it bends (a seat over raised thighs):
    /// there it is raised as much at rest.</item>
    /// </list>
    /// What the bare skin asks is solved with the elastic clothing (<see cref="ReFitElasticCloth"/>), so the fabric around gives way
    /// with it, and what lies on it (a button, a lining) comes along.
    /// </summary>
    internal sealed class BendingCover
    {
        /// <summary>One pose: how each bone of the body, and of the clothing, moves from the rest pose (world).</summary>
        internal sealed class Bend
        {
            public Matrix4x4[] body, clothing;
            /// <summary>The joints are bent as far as they go: skin that shows here is what fabric is drawn in for.</summary>
            public bool deep;
        }

        // Fabric over the skin at rest is no further off than this, and bent than Covers: past it lies another limb's.
        private const float Worn = .06f, Covers = .1f;
        // Skin shows when, of the directions looked from (straight and at these angles, four each), at least so many are free.
        private const float NearAngle = 35f, FarAngle = 60f, Sight = .5f, Off = .0005f;
        private const int Open = 3;
        // Skin closer than this to other skin is pressed to it.
        private const float Apart = .004f;
        // Drawn in, fabric goes down to this off the skin, raised, this far over it, and never more than MostRaise in all.
        private const float Close = .008f, DrawnTo = .004f, SmallArea = 3e-5f, RaisedTo = .001f, MostRaise = .006f;
        // Fabric drawn in that is still under the skin bent goes out by what shows and this.
        private const float DrawnOver = .003f;
        // Limbs of a wearer pass through each other at rest by up to this.
        private const float Overlap = .04f, HemWide = .05f;
        // Fabric nearer to its end than this is not drawn in: nothing past it holds it there (shorts that end above the knee).
        private const float LooseEnd = .12f;
        // Faces of a turned-over hem and of the fabric a point further look apart by at least this (dot product).
        private const float TurnedOver = -.8f;
        // No hollow the fabric is drawn into is deeper.
        private const float Deep = .04f, Swing = 1.3f, Wall = .1f, Parts = .02f;
        // Rounds of looking and moving; how strongly the skin asks, per area of it, and by how much more each time it asks again.
        private const int Rounds = 3, Iterations = 200;
        private const double Tolerance = 1e-3;
        private const float Strength = 700f, Insist = 16f;

        private readonly int[] triangles;
        private readonly Func<Predicate<ReFitElasticCloth.Tie>, ReFitElasticCloth> fabricTied;
        private readonly List<int>[] adjacency;
        private readonly MeshSnapshot body;
        private readonly MeshBvh index;
        private readonly int[] limbs;
        private readonly bool[] alone;
        private readonly CancellationToken cancellation;
        private readonly Posed[] poses;

        // The wearer bent; its skin only once something may show on it.
        private sealed class Posed
        {
            public Bend bend;
            public MeshBvh index;
            public bool bares = true;
        }

        /// <param name="fabricTied">The clothing as the elastic surface its fit solved, with the ties to what lies on it that are asked for: what is moved takes the fabric around and on it along.</param>
        /// <param name="triangles">The fabric's triangles over its welded groups.</param>
        public BendingCover(Func<Predicate<ReFitElasticCloth.Tie>, ReFitElasticCloth> fabricTied, int[] triangles, List<int>[] adjacency, MeshSnapshot body, MeshBvh index, int[] limbs, bool[] alone, IReadOnlyList<Bend> bends, CancellationToken cancellation)
        {
            this.fabricTied = fabricTied; this.triangles = triangles; this.adjacency = adjacency; this.body = body; this.index = index; this.limbs = limbs; this.alone = alone; this.cancellation = cancellation;
            poses = new Posed[bends.Count];
            for (int k = 0; k < poses.Length; k++) poses[k] = new Posed { bend = bends[k] };
        }

        /// <summary>
        /// Moves the fabric (<paramref name="positions"/>) at rest so that the skin under it stays covered in the poses.
        /// <paramref name="weigh"/>: the weights of the fabric lying so. Returns how many points moved;
        /// <paramref name="bare"/> and <paramref name="left"/>: the triangles of the skin found bare first and last.
        /// <paramref name="weighed"/>: where the fabric took its last weights from: drawn in, from the skin it then lay on; raised, from
        /// where it lay, or fabric raised out of its own limb would take those of the limb it is raised into.
        /// </summary>
        public int Cover(Vector3[] positions, Func<Vector3[], BoneWeight[]> weigh, out Vector3[] weighed, out int bare, out int left)
        {
            bare = left = 0;
            int groups = positions.Length;
            var made = (Vector3[])positions.Clone();
            var from = weighed = (Vector3[])positions.Clone();
            var weights = weigh(made);
            var fabric = MeshSnapshot.BuildIndex(made, triangles);
            // The triangles of the skin under the fabric; only those are looked at.
            var rooms = Rooms(fabric, out var covers);
            var worn = new List<int>();
            for (int t = 0; t < rooms.Length; t++) if (rooms[t] != 0f) worn.Add(t);
            var room = new float[worn.Count];
            var cover = new int[worn.Count];
            for (int k = 0; k < room.Length; k++) { room[k] = rooms[worn[k]]; cover[k] = covers[worn[k]]; }
            if (room.Length == 0) return 0;
            bool[] sunk = new bool[room.Length], drawnIn = new bool[room.Length];
            // How far the fabric is from its open edges, and from where it ends in any way.
            var ends = new Lazy<(float[] hem, float[] end)>(() => Ends(made));
            float[] madeRoom = null;
            ReFitElasticCloth elastic = null;
            // What each of them asks of the fabric, kept from round to round: together they move it as one cloth. First to
            // be drawn in, then to be raised: once drawn in, other fabric than that may lie under the skin.
            var asked = new ReFitElasticCloth.Contact[room.Length * 2];
            var move = new double[groups * 3];
            for (int round = 0; round < Rounds; round++)
            {
                cancellation.ThrowIfCancellationRequested();
                if (round > 0) fabric = Bent(fabric, (Vector3[])positions.Clone());
                // Weighed once more where it was moved to, and then no more: what is looked at from here on is how it will bend.
                if (round == 1) weights = weigh(from);
                // The worst of each triangle in all the poses; drawing in goes first.
                var worst = new Bare[room.Length];
                foreach (var pose in poses)
                {
                    // Where nothing showed at first nothing will.
                    if (!pose.bares) continue;
                    var shows = Shows(pose, positions, fabric, weights, worn, room, cover, sunk, drawnIn, ends);
                    if (round == 0) pose.bares = false;
                    for (int k = 0; k < shows.Length; k++)
                    {
                        pose.bares |= shows[k].shows;
                        bool either = worst[k].shows | shows[k].shows;
                        if (shows[k].fabric.Found && !worst[k].drawn && (shows[k].drawn || shows[k].by > worst[k].by)) worst[k] = shows[k];
                        worst[k].shows = either;
                    }
                }
                int found = 0;
                for (int k = 0; k < worst.Length; k++)
                {
                    var spot = worst[k];
                    if (spot.shows) found++;
                    if (!spot.fabric.Found) continue;
                    int a = triangles[spot.fabric.Triangle * 3], b = triangles[spot.fabric.Triangle * 3 + 1], c = triangles[spot.fabric.Triangle * 3 + 2];
                    var bary = spot.fabric.Bary;
                    // Asked from where the fit left the fabric.
                    var gone = (positions[a] - made[a]) * bary.x + (positions[b] - made[b]) * bary.y + (positions[c] - made[c]) * bary.z;
                    var to = gone + spot.way * spot.by;
                    var way = spot.drawn ? to.normalized : spot.way;
                    int slot = spot.drawn ? k : room.Length + k;
                    asked[slot] = new ReFitElasticCloth.Contact
                    {
                        a = a, b = b, c = c, bary = bary, normal = way, amount = Mathf.Min(Vector3.Dot(to, way), spot.most),
                        weight = asked[slot].weight > 0f ? asked[slot].weight * Insist : Strength * Mathf.Max(Area(worn[k]), SmallArea),
                    };
                }
                left = found;
                if (round == 0) bare = left;
                if (!Array.Exists(worst, spot => spot.fabric.Found)) break;
                if (madeRoom == null)
                {
                    madeRoom = new float[groups];
                    Parallel.For(0, groups, g => madeRoom[g] = Room(made[g]));
                    elastic = fabricTied(tie => Together(tie, made, weights));
                }
                var contacts = new List<ReFitElasticCloth.Contact>();
                // Asked near one corner of a wide triangle, the others would swing: none goes much further than what was asked of it.
                var limit = new float[groups];
                float furthest = 0f;
                foreach (var contact in asked)
                {
                    if (contact.weight <= 0f) continue;
                    contacts.Add(contact);
                    foreach (int g in new[] { contact.a, contact.b, contact.c }) limit[g] = Mathf.Max(limit[g], contact.amount * Swing);
                    furthest = Mathf.Max(furthest, contact.amount);
                }
                elastic.Solve(move, new Vector3[groups], contacts, Iterations, Tolerance);
                Parallel.For(0, groups, g =>
                {
                    var by = new Vector3((float)move[3 * g], (float)move[3 * g + 1], (float)move[3 * g + 2]);
                    positions[g] = made[g] + Vector3.ClampMagnitude(by, limit[g] > 0f ? limit[g] : furthest);
                    if (madeRoom[g] <= 0f || (positions[g] - made[g]).sqrMagnitude < 1e-10f) return;
                    var skin = index.ClosestPoint(positions[g], Worn);
                    if (!skin.Found) return;
                    var n = Normal(body.worldVertices, skin.Triangle);
                    // What lay over the skin stays over it, pushed back no further than it came.
                    float least = Mathf.Min(DrawnTo, madeRoom[g]), over = Vector3.Dot(positions[g] - skin.Position, n);
                    if (over < least) positions[g] += n * Mathf.Min(least - over, by.magnitude);
                    if (round == 0) from[g] = Vector3.Lerp(made[g], positions[g], (madeRoom[g] - over) / DrawnTo);
                });
            }
            int moved = 0;
            for (int g = 0; g < groups; g++) if ((positions[g] - made[g]).sqrMagnitude > 1e-6f) moved++;
            return moved;
        }

        // Whether fabric tied to other fabric stays on it in the poses: the two legs of trousers touch, and part.
        private bool Together(ReFitElasticCloth.Tie tie, Vector3[] at, BoneWeight[] weights)
        {
            float apart = Gap(null);
            foreach (var pose in poses) if (Gap(pose.bend.clothing) > apart + Parts) return false;
            return true;

            float Gap(Matrix4x4[] moves)
            {
                Vector3 Place(int g) => moves == null ? at[g] : Moved(moves, weights[g], at[g]);
                return (Place(tie.group) - Place(tie.a) * tie.bary.x - Place(tie.b) * tie.bary.y - Place(tie.c) * tie.bary.z).magnitude;
            }
        }

        // Per point, how far along the fabric its open edges are (a hem or waistband keeps its line), and where it ends: those, or
        // where it turns over (a hem modelled as a fold).
        private (float[] hem, float[] end) Ends(Vector3[] at)
        {
            var uses = new Dictionary<(int, int), int>();
            var faces = new List<Vector3>[at.Length];
            for (int t = 0; t < triangles.Length; t += 3)
            {
                var normal = MeshSnapshot.Unit(Vector3.Cross(at[triangles[t + 1]] - at[triangles[t]], at[triangles[t + 2]] - at[triangles[t]]));
                for (int k = 0; k < 3; k++)
                {
                    int a = triangles[t + k], b = triangles[t + (k + 1) % 3];
                    var side = a < b ? (a, b) : (b, a);
                    uses[side] = uses.TryGetValue(side, out int n) ? n + 1 : 1;
                    (faces[a] = faces[a] ?? new List<Vector3>()).Add(normal);
                }
            }
            var ends = new bool[at.Length];
            foreach (var side in uses) if (side.Value == 1) ends[side.Key.Item1] = ends[side.Key.Item2] = true;
            var hem = Far(at, ends, HemWide);
            for (int g = 0; g < ends.Length; g++)
            {
                if (ends[g] || faces[g] == null) continue;
                foreach (int n in adjacency[g]) if (faces[n] != null && Turned(faces[g], faces[n])) { ends[g] = true; break; }
            }
            return (hem, Far(at, ends, LooseEnd));

            bool Turned(List<Vector3> some, List<Vector3> others)
            {
                foreach (var a in some) foreach (var b in others) if (Vector3.Dot(a, b) < TurnedOver) return true;
                return false;
            }
        }

        // How far each point is from the nearest of some, along the fabric, up to most (else as far as can be).
        private float[] Far(Vector3[] at, bool[] some, float most)
        {
            var from = new float[at.Length];
            var next = new Queue<int>();
            for (int g = 0; g < from.Length; g++) if (some[g]) next.Enqueue(g); else from[g] = float.MaxValue;
            while (next.Count > 0)
            {
                int g = next.Dequeue();
                foreach (int n in adjacency[g])
                {
                    float way = from[g] + (at[n] - at[g]).magnitude;
                    if (way >= from[n] || way > most) continue;
                    from[n] = way; next.Enqueue(n);
                }
            }
            return from;
        }

        // How far a point is over its skin at rest (under it: 0).
        private float Room(Vector3 at)
        {
            var skin = index.ClosestPoint(at, Worn);
            return skin.Found ? Mathf.Max(0f, Vector3.Dot(at - skin.Position, Normal(body.worldVertices, skin.Triangle))) : Worn;
        }

        // Skin that shows bare in a pose: the place of the fabric to move (none where moving it would not cover it), which way at
        // rest, by how much, and how far in all.
        private struct Bare
        {
            public bool shows;
            public MeshBvh.Hit fabric;
            public Vector3 way;
            public float by, most;
            public bool drawn;
        }

        // Per triangle of the skin, the room of the fabric over it (none over it: 0; of skin inside another limb, less than none:
        // how far the fabric is under it), and the triangle of the fabric over it (else -1).
        private float[] Rooms(MeshBvh fabric, out int[] cover)
        {
            var room = new float[body.triangles.Length / 3];
            var covers = cover = new int[room.Length];
            Vector3 low = fabric.Vertices[0], high = low;
            foreach (var p in fabric.Vertices) { low = Vector3.Min(low, p); high = Vector3.Max(high, p); }
            low -= Vector3.one * Worn; high += Vector3.one * Worn;
            Parallel.For(0, room.Length, t =>
            {
                covers[t] = -1;
                var at = Middle(body.worldVertices, t);
                if (at.x < low.x || at.y < low.y || at.z < low.z || at.x > high.x || at.y > high.y || at.z > high.z) return;
                var normal = Normal(body.worldVertices, t);
                if (normal == Vector3.zero) return; // No area: nothing to show.
                var over = Over(fabric, at, normal, t);
                if (over.Found) { room[t] = Mathf.Max(over.Distance, 1e-6f); covers[t] = over.Triangle; return; }
                if (limbs[t] >= 0)
                {
                    var under = fabric.Ray(at + normal * Off, -normal, Overlap, true, TriangleRule.All);
                    if (under.Found && Inside(at, normal, t)) { room[t] = -under.Distance; return; }
                }
                // Deep in a hollow the other side of it is in the way: covered when what is seen from there is fabric.
                if (!alone[t] || body.hiddenTriangles != null && body.hiddenTriangles[t]) return;
                var near = fabric.ClosestPoint(at, Worn);
                if (near.Found && near.Distance > Close && InSight(index, null, at, normal, 1) > 0 && InSight(index, fabric, at, normal, 1) == 0) room[t] = near.Distance;
            });
            return room;
        }

        // Whether skin lies inside another limb at rest: the first skin before it is seen from within.
        private bool Inside(Vector3 at, Vector3 normal, int t)
        {
            var hit = index.Ray(at + normal * Off, normal, Sight, true, TriangleRule.All);
            return hit.Found && limbs[hit.Triangle] >= 0 && limbs[hit.Triangle] != limbs[t] && Vector3.Dot(index.FaceNormal(hit.Triangle), normal) > 0f;
        }

        // Per worn triangle of the skin, whether it shows bare in the pose.
        private Bare[] Shows(Posed pose, Vector3[] positions, MeshBvh fabric, BoneWeight[] weights, List<int> worn, float[] room, int[] cover, bool[] sunk, bool[] drawnIn, Lazy<(float[] hem, float[] end)> ends)
        {
            var result = new Bare[worn.Count];
            float[] hem = null, end = null;
            var bent = new Vector3[positions.Length];
            Parallel.For(0, bent.Length, g => bent[g] = Moved(pose.bend.clothing, weights[g], positions[g]));
            var cloth = Bent(fabric, bent);
            // Most skin stays under the triangle over it, or has other fabric over it: the rest is looked at from outside, past the bent body.
            var may = new bool[worn.Count];
            Parallel.For(0, may.Length, k => may[k] = Checks(k, false));
            if (Array.IndexOf(may, true) < 0) return result;
            (hem, end) = ends.Value;
            if (pose.index == null)
            {
                var skin = new Vector3[body.worldVertices.Length];
                Parallel.For(0, skin.Length, v => skin[v] = Moved(pose.bend.body, body.boneWeights[v], body.worldVertices[v]));
                pose.index = Bent(index, skin);
            }
            Parallel.For(0, may.Length, k => { if (may[k]) Checks(k, true); });
            return result;

            bool Checks(int k, bool seen)
            {
                int t = worn[k];
                float most = room[k] < 0f ? Overlap : MostRaise;
                Vector3 a = Corner(t, 0), b = Corner(t, 1), c = Corner(t, 2);
                var n = MeshSnapshot.Unit(Vector3.Cross(b - a, c - a));
                bool draw = pose.bend.deep && alone[t] && room[k] > Close;
                for (int point = 0; point < (draw && !drawnIn[k] || !Large(t) ? 1 : 4); point++)
                {
                    var bary = point == 0 ? Vector3.one / 3f : new Vector3(point == 1 ? .9f : .05f, point == 2 ? .9f : .05f, point == 3 ? .9f : .05f);
                    var at = a * bary.x + b * bary.y + c * bary.z;
                    if (cover[k] >= 0 && Passes(at, n, bent[triangles[cover[k] * 3]], bent[triangles[cover[k] * 3 + 1]], bent[triangles[cover[k] * 3 + 2]]) ||
                        cloth.Ray(at + n * Off, n, Covers, true, TriangleRule.All).Found) continue;
                    var under = cloth.Ray(at + n * Off, -n, draw ? Worn : room[k] > Close ? most + Worn / 2f : most, true, TriangleRule.All);
                    if (!under.Found && !sunk[k]) continue;
                    if (!seen) return true;
                    // A corner bare at rest already is none of the bending's.
                    if (point > 0 && room[k] > 0f && !Over(fabric, On(body.worldVertices, t, bary), Normal(body.worldVertices, t), t).Found) continue;
                    if (!Free(pose.index, at, n) || InSight(pose.index, cloth, at, n, Open) < Open) continue;
                    sunk[k] = result[k].shows = true;
                    var normal = Normal(body.worldVertices, t);
                    if (draw)
                    {
                        var skin = On(body.worldVertices, t, bary);
                        var over = Over(fabric, skin, normal, t);
                        if (!over.Found) over = fabric.ClosestPoint(skin, Worn);
                        if (over.Found && (drawnIn[k] || over.Distance > DrawnTo && over.Distance < Deep && Hollow(skin, normal, t)))
                        {
                            if (Least(end, over.Triangle) <= LooseEnd) return true;
                            var way = skin + normal * DrawnTo - over.Position;
                            if (!drawnIn[k]) result[k] = new Bare { shows = true, fabric = over, way = way.normalized, by = way.magnitude, most = Deep, drawn = true };
                            // In the hollow, and the skin still ahead of it: out by as much as shows, the way that is out when bent.
                            else if (under.Found) result[k] = new Bare { shows = true, fabric = under, way = AtRest(under, n), by = under.Distance + DrawnOver, most = Deep };
                            drawnIn[k] = true;
                            return true;
                        }
                    }
                    if (under.Found && under.Distance + RaisedTo > result[k].by)
                        result[k] = new Bare { shows = true, fabric = under, way = normal, by = under.Distance + RaisedTo, most = Least(hem, under.Triangle) > HemWide ? most : MostRaise };
                }
                return false;
            }

            // The way at rest that bending turns into this one, for a point of the fabric.
            Vector3 AtRest(MeshBvh.Hit at, Vector3 way) => (Back(triangles[at.Triangle * 3], way) * at.Bary.x +
                Back(triangles[at.Triangle * 3 + 1], way) * at.Bary.y + Back(triangles[at.Triangle * 3 + 2], way) * at.Bary.z).normalized;

            Vector3 Back(int g, Vector3 way) =>
                new Vector3(Vector3.Dot(Turned(g, Vector3.right), way), Vector3.Dot(Turned(g, Vector3.up), way), Vector3.Dot(Turned(g, Vector3.forward), way)).normalized;

            Vector3 Turned(int g, Vector3 axis) => Moved(pose.bend.clothing, weights[g], axis) - Moved(pose.bend.clothing, weights[g], Vector3.zero);

            float Least(float[] far, int triangle) => Mathf.Min(far[triangles[triangle * 3]], Mathf.Min(far[triangles[triangle * 3 + 1]], far[triangles[triangle * 3 + 2]]));

            Vector3 Corner(int t, int corner)
            {
                int v = body.triangles[t * 3 + corner];
                return Moved(pose.bend.body, body.boneWeights[v], body.worldVertices[v]);
            }
        }

        // Whether a way out goes through a triangle ahead, well inside its edges.
        private static bool Passes(Vector3 from, Vector3 way, Vector3 a, Vector3 b, Vector3 c)
        {
            a -= from; b -= from; c -= from;
            float u = Vector3.Dot(way, Vector3.Cross(b, c)), v = Vector3.Dot(way, Vector3.Cross(c, a)), w = Vector3.Dot(way, Vector3.Cross(a, b)), sum = u + v + w;
            if (Mathf.Abs(sum) < 1e-12f || u / sum < .001f || v / sum < .001f || w / sum < .001f) return false;
            float ahead = (Vector3.Dot(a, way) * u + Vector3.Dot(b, way) * v + Vector3.Dot(c, way) * w) / sum;
            return ahead > Off && ahead < Covers;
        }

        // The fabric straight over the skin at rest, nothing of the body between them.
        private MeshBvh.Hit Over(MeshBvh fabric, Vector3 at, Vector3 normal, int triangle)
        {
            if (body.hiddenTriangles != null && body.hiddenTriangles[triangle]) return default;
            var over = fabric.Ray(at + normal * Off, normal, Worn, true, TriangleRule.All);
            return over.Found && !index.Ray(at + normal * Off, normal, over.Distance, true, TriangleRule.All).Found ? over : default;
        }

        // Whether skin lies in a hollow at rest: to some side a wall of the same limb stands beside it.
        private bool Hollow(Vector3 at, Vector3 normal, int t)
        {
            for (int k = 5; k < 9; k++)
            {
                var wall = index.Ray(at + normal * Off, Look(normal, k), Wall, true, TriangleRule.All);
                if (wall.Found && limbs[wall.Triangle] == limbs[t]) return true;
            }
            return false;
        }

        // The tree of a surface, on the surface bent.
        private static MeshBvh Bent(MeshBvh rest, Vector3[] moved)
        {
            var bent = rest.Clone(moved);
            bent.Refit();
            return bent;
        }

        // Skin of the bent body that is not inside it, or pressed to other skin.
        private static bool Free(MeshBvh bent, Vector3 at, Vector3 normal)
        {
            var hit = bent.Ray(at + normal * Off, normal, Sight, true, TriangleRule.All);
            return !hit.Found || hit.Distance >= Apart && Vector3.Dot(bent.FaceNormal(hit.Triangle), normal) <= 0f;
        }

        // From how many of nine directions a point is seen past the bent body (and the fabric); counted up to the number asked.
        internal static int InSight(MeshBvh bent, MeshBvh cloth, Vector3 at, Vector3 normal, int upTo = 9)
        {
            int free = 0;
            for (int k = 0; k < 9 && free < upTo; k++)
            {
                var way = Look(normal, k);
                if (!bent.Ray(at + normal * Off, way, Sight, true, TriangleRule.All).Found &&
                    (cloth == null || !cloth.Ray(at + normal * Off, way, Sight, true, TriangleRule.All).Found)) free++;
            }
            return free;
        }

        // The nine directions: straight, four at NearAngle, four at FarAngle.
        private static Vector3 Look(Vector3 normal, int k)
        {
            if (k == 0) return normal;
            var side = Vector3.Cross(normal, Mathf.Abs(normal.y) < .9f ? Vector3.up : Vector3.right).normalized;
            var across = (k & 1) == 0 ? side : Vector3.Cross(normal, side);
            if (((k - 1) & 2) != 0) across = -across;
            float tilt = (k <= 4 ? NearAngle : FarAngle) * Mathf.Deg2Rad;
            return normal * Mathf.Cos(tilt) + across * Mathf.Sin(tilt);
        }

        private float Area(int t)
        {
            var a = body.worldVertices[body.triangles[t * 3]];
            return .5f * Vector3.Cross(body.worldVertices[body.triangles[t * 3 + 1]] - a, body.worldVertices[body.triangles[t * 3 + 2]] - a).magnitude;
        }

        // Of small triangles the corners tell no more than the middle.
        private bool Large(int t) => Area(t) > SmallArea;

        private Vector3 On(Vector3[] at, int t, Vector3 bary) =>
            at[body.triangles[t * 3]] * bary.x + at[body.triangles[t * 3 + 1]] * bary.y + at[body.triangles[t * 3 + 2]] * bary.z;

        private Vector3 Middle(Vector3[] at, int t) => On(at, t, Vector3.one / 3f);

        private Vector3 Normal(Vector3[] at, int t)
        {
            var a = at[body.triangles[t * 3]];
            return MeshSnapshot.Unit(Vector3.Cross(at[body.triangles[t * 3 + 1]] - a, at[body.triangles[t * 3 + 2]] - a));
        }

        private static Vector3 Moved(Matrix4x4[] matrices, in BoneWeight w, Vector3 p)
        {
            if (w.weight0 + w.weight1 + w.weight2 + w.weight3 <= 0f) return p; // On no bone: it stays.
            var sum = Vector3.zero;
            if (w.weight0 > 0f) sum += matrices[w.boneIndex0].MultiplyPoint3x4(p) * w.weight0;
            if (w.weight1 > 0f) sum += matrices[w.boneIndex1].MultiplyPoint3x4(p) * w.weight1;
            if (w.weight2 > 0f) sum += matrices[w.boneIndex2].MultiplyPoint3x4(p) * w.weight2;
            if (w.weight3 > 0f) sum += matrices[w.boneIndex3].MultiplyPoint3x4(p) * w.weight3;
            return sum;
        }
    }
}
