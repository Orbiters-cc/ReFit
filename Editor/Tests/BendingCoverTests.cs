using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Orbiters.Toolkit.Meshes;
using UnityEngine;

namespace Orbiters.ReFit.Editor.Tests
{
    /// <summary>Clothing over joints that bend: weighted exactly as the skin under it, it still bares some until it is moved at rest.</summary>
    public sealed class BendingCoverTests
    {
        private const float Knee = .4f, Height = .8f;

        // A leg (or a trouser leg) standing at x, its radius by the angle (0: +x, 90: the front) and height.
        private static MeshSnapshot Leg(float x, Func<float, float, float> radius, int rows, int around, float bottom = 0f, float top = Height)
        {
            var vertices = new Vector3[rows * around];
            var triangles = new List<int>();
            for (int r = 0; r < rows; r++)
                for (int a = 0; a < around; a++)
                {
                    float angle = Mathf.PI * (2f * a / around - 1f), y = Mathf.Lerp(bottom, top, r / (rows - 1f)), reach = radius(angle, y);
                    vertices[r * around + a] = new Vector3(x + Mathf.Cos(angle) * reach, y, Mathf.Sin(angle) * reach);
                    if (r + 1 == rows) continue;
                    int i = r * around + a, j = r * around + (a + 1) % around;
                    triangles.AddRange(new[] { i, i + around, j, j, i + around, j + around });
                }
            return MeshSnapshot.FromWorld(vertices, triangles.ToArray(), true);
        }

        private static Matrix4x4 Turn(Vector3 at, Vector3 axis, float degrees)
        {
            var half = axis * Mathf.Sin(degrees * Mathf.Deg2Rad / 2f);
            return Matrix4x4.Translate(at) * Matrix4x4.Rotate(new Quaternion(half.x, half.y, half.z, Mathf.Cos(degrees * Mathf.Deg2Rad / 2f))) * Matrix4x4.Translate(-at);
        }

        private static Vector3 Posed(Matrix4x4[] moves, BoneWeight w, Vector3 p) =>
            moves[w.boneIndex0].MultiplyPoint3x4(p) * w.weight0 + moves[w.boneIndex1].MultiplyPoint3x4(p) * w.weight1;

        // The skin (cm²) worn under the fabric that is seen bare in a pose.
        private static float Bare(MeshSnapshot body, bool[] worn, MeshSnapshot fabric, Vector3[] positions, BoneWeight[] weights, Matrix4x4[] moves)
        {
            var skin = body.worldVertices.Select((p, v) => Posed(moves, body.boneWeights[v], p)).ToArray();
            var posed = positions.Select((p, g) => Posed(moves, weights[g], p)).ToArray();
            var cloth = MeshSnapshot.BuildIndex(posed, WeightTransfer.GroupTriangles(fabric));
            var bent = MeshSnapshot.BuildIndex(skin, body.triangles);
            float bare = 0f;
            for (int t = 0; t < worn.Length; t++)
            {
                if (!worn[t]) continue;
                Vector3 a = skin[body.triangles[t * 3]], b = skin[body.triangles[t * 3 + 1]], c = skin[body.triangles[t * 3 + 2]];
                var cross = Vector3.Cross(b - a, c - a);
                var normal = cross.normalized;
                var at = (a + b + c) / 3f;
                if (cloth.Ray(at + normal * .0005f, normal, .5f).Found || bent.Ray(at + normal * .0005f, normal, .5f).Found) continue;
                if (BendingCover.InSight(bent, cloth, at, normal) >= 3) bare += cross.magnitude * .5e4f;
            }
            return bare;
        }

        // Covers the fabric over the body in the bends: the bare skin in each before and after, and how far each of its points was moved.
        // Each vertex of both is weighted by its place and its order.
        private static (float[] before, float[] after, float[] moved) Cover(MeshSnapshot body, MeshSnapshot fabric, Func<Vector3, bool, BoneWeight> weigh, bool twoLegs, params (Matrix4x4[] moves, bool deep)[] bends)
        {
            body.boneWeights = body.worldVertices.Select((p, v) => weigh(p, v < body.worldVertices.Length / 2)).ToArray();
            var triangles = WeightTransfer.GroupTriangles(fabric);
            var made = Array.ConvertAll(fabric.groupRep, v => fabric.worldVertices[v]);
            BoneWeight[] Weigh(Vector3[] at) => at.Select((p, g) => weigh(p, fabric.groupRep[g] < fabric.worldVertices.Length / 2)).ToArray();
            var limbs = Enumerable.Range(0, body.triangles.Length / 3).Select(t => twoLegs && body.triangles[t * 3] >= body.worldVertices.Length / 2 ? 1 : 0).ToArray();
            float bottom = made.Min(p => p.y) + .02f, top = made.Max(p => p.y) - .02f;
            var worn = limbs.Select((_, t) => body.worldVertices[body.triangles[t * 3]].y > bottom && body.worldVertices[body.triangles[t * 3]].y < top).ToArray();
            // Fabric that touches other fabric is tied to it, as the fit does.
            var ties = new List<ReFitElasticCloth.Tie>();
            if (twoLegs)
                for (int g = 0; g < made.Length / 2; g++)
                {
                    int on = Enumerable.Range(made.Length / 2, made.Length - made.Length / 2).OrderBy(h => (made[h] - made[g]).sqrMagnitude).First();
                    if ((made[on] - made[g]).magnitude < .003f) ties.Add(new ReFitElasticCloth.Tie { group = g, a = on, b = on, c = on, bary = Vector3.right, strength = 1f });
                }
            ReFitElasticCloth Elastic(Predicate<ReFitElasticCloth.Tie> tied) =>
                new ReFitElasticCloth(made, triangles, fabric.groupAdjacency, Enumerable.Repeat(1f, made.Length).ToArray(), ties.FindAll(tied), .03);
            var cover = new BendingCover(Elastic, triangles, fabric.groupAdjacency, body, body.Index(), limbs, Enumerable.Repeat(true, limbs.Length).ToArray(),
                bends.Select(b => new BendingCover.Bend { body = b.moves, clothing = b.moves, deep = b.deep }).ToList(), default);
            var positions = (Vector3[])made.Clone();
            cover.Cover(positions, Weigh, out var weighed, out _, out _);
            float[] Measure(Vector3[] at, Vector3[] from) => bends.Select(b => Bare(body, worn, fabric, at, Weigh(from), b.moves)).ToArray();
            return (Measure(made, made), Measure(positions, weighed), positions.Select((p, g) => (p - made[g]).magnitude).ToArray());
        }

        // The knee bent back by so many degrees, thigh (bone 0) above it and shin (bone 1) below.
        private static Matrix4x4[] Bent(float degrees) => new[] { Matrix4x4.identity, Turn(Vector3.up * Knee, Vector3.right, degrees) };

        private static BoneWeight KneeWeights(Vector3 p, bool _)
        {
            float thigh = Mathf.SmoothStep(0f, 1f, (p.y - Knee) / .1f + .5f);
            return new BoneWeight { boneIndex0 = 0, weight0 = thigh, boneIndex1 = 1, weight1 = 1f - thigh };
        }

        [Test]
        public void CoarseFabricStaysOverABendingKnee()
        {
            // Panels of 3.5 by 3 cm, 4 mm over fine skin that rounds as the knee bends.
            var body = Leg(0f, (_, __) => .07f, 161, 64);
            var fabric = Leg(0f, (_, __) => .074f, 21, 16, .05f, .75f);
            var (before, after, moved) = Cover(body, fabric, KneeWeights, false, (Bent(90f), true), (Bent(50f), false));
            Assert.That(before.Min(), Is.GreaterThan(5f), "As fitted, the knee comes through, bent and half bent");
            for (int k = 0; k < before.Length; k++) Assert.That(after[k], Is.LessThan(before[k] * .1f), "It stays under the fabric, but for the fold behind it");
            Assert.That(moved.Max(), Is.LessThan(.01f), "Which is raised by millimetres");
        }

        // Behind the knee the skin goes 3 cm in, with steep sides. Deep in there it follows the shin late.
        private static MeshSnapshot HollowLeg() =>
            Leg(0f, (angle, y) => .07f - .03f * Mathf.Max(0f, -Mathf.Sin(angle)) * Mathf.Exp(-(y - Knee) * (y - Knee) / .001f), 161, 64);

        private static BoneWeight LateWeights(Vector3 p, bool _)
        {
            float deep = Mathf.Clamp01((.072f - new Vector2(p.x, p.z).magnitude) / .02f);
            return KneeWeights(p + Vector3.up * (deep * .08f), _);
        }

        [Test]
        public void FabricOverTheHollowOfAKneeIsDrawnIn()
        {
            var (before, after, moved) = Cover(HollowLeg(), Leg(0f, (_, __) => .074f, 36, 32, .05f, .75f), LateWeights, false, (Bent(-80f), true));
            Assert.That(before[0], Is.GreaterThan(20f), "As fitted, the skin of the hollow gets ahead of the fabric");
            Assert.That(after[0], Is.LessThan(before[0] * .2f), "It stays behind it");
            Assert.That(moved.Max(), Is.GreaterThan(.02f), "Which lies in the hollow at rest");
        }

        [Test]
        public void WidePanelsDrawnIntoAHollowDoNotSpringBackOut()
        {
            // Panels of 3.5 by 3 cm lie flat over the bottom of the hollow: drawn in for the skin at one place, they bare it at the next.
            var (before, after, moved) = Cover(HollowLeg(), Leg(0f, (_, __) => .074f, 21, 16, .05f, .75f), LateWeights, false, (Bent(-80f), true));
            Assert.That(before[0], Is.GreaterThan(20f), "As fitted, the skin of the hollow gets ahead of the fabric");
            Assert.That(after[0], Is.LessThan(before[0] * .1f), $"It stays behind it: {before[0]:F1} cm2, then {after[0]:F1}");
            Assert.That(moved.Max(), Is.GreaterThan(.02f), "Which lies in the hollow at rest");
        }

        [Test]
        public void AFoldedHemNearAHollowIsNotDrawnIn()
        {
            // The trouser leg ends 9 cm under the hollow, its last 4 cm turned up inside: at the hem it has no open edge.
            const float hem = .31f, turned = .04f;
            var flat = Leg(0f, (_, y) => y < hem - .001f ? .073f : .074f, 40, 32, hem - turned, .75f);
            var fabric = MeshSnapshot.FromWorld(flat.worldVertices.Select(p => p.y < hem ? new Vector3(p.x, 2f * hem - p.y, p.z) : p).ToArray(), flat.triangles, true);
            var (before, _, moved) = Cover(HollowLeg(), fabric, LateWeights, false, (Bent(-80f), true));
            Assert.That(before[0], Is.GreaterThan(10f), "The skin of the hollow gets ahead of the fabric");
            float atHem = fabric.groupRep.Select((v, g) => fabric.worldVertices[v].y < hem + .03f ? moved[g] : 0f).Max();
            Assert.That(atHem, Is.LessThan(.002f), "The hem keeps its line");
        }

        [Test]
        public void ThighsThatPassThroughEachOtherAreCoveredWhenTheyPart()
        {
            // 3 cm into each other; the trousers meet halfway, inside the skin of both.
            const float apart = .065f, thick = .08f;
            MeshSnapshot Both(float radius, int rows, int around, float bottom, float top, bool halfway)
            {
                var vertices = new List<Vector3>(); var triangles = new List<int>();
                foreach (float side in new[] { -1f, 1f })
                {
                    var leg = Leg(side * apart, (_, __) => radius, rows, around, bottom, top);
                    triangles.AddRange(leg.triangles.Select(v => v + vertices.Count));
                    vertices.AddRange(leg.worldVertices.Select(p => halfway && p.x * side < .001f ? new Vector3(.001f * side, p.y, p.z) : p));
                }
                return MeshSnapshot.FromWorld(vertices.ToArray(), triangles.ToArray(), true);
            }
            var body = Both(thick, 81, 64, 0f, Height, false);
            var fabric = Both(thick + .004f, 36, 32, .1f, .7f, true);
            var parted = new[] { Turn(new Vector3(-apart, Height, 0f), Vector3.forward, -30f), Turn(new Vector3(apart, Height, 0f), Vector3.forward, 30f) };
            var (before, after, _) = Cover(body, fabric, (_, left) => new BoneWeight { boneIndex0 = left ? 0 : 1, weight0 = 1f }, true, (parted, false));
            Assert.That(before[0], Is.GreaterThan(50f), "As fitted, each thigh shows an oval of skin");
            Assert.That(after[0], Is.LessThan(before[0] * .1f), "Each leg's fabric lies outside its own leg");
        }
    }
}
