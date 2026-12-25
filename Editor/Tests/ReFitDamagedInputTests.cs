using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Orbiters.Toolkit.Armature;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Orbiters.ReFit.Editor.Tests
{
    /// <summary>Damaged models: what cannot be used is refused or left out by name, what can is fitted as if nothing were wrong.</summary>
    public sealed class ReFitDamagedInputTests
    {
        private const float Larger = .11f;

        // A trouser leg made for a thinner leg, fitted on a larger one, both changed as the test wants.
        private static ReFitComputation Fit(Action<ReFitWeightTransferTests.Leg, SkinnedMeshRenderer> change, ReFitMode mode = ReFitMode.MeshToMesh, params string[] shapes)
        {
            using (var target = new ReFitWeightTransferTests.Leg(.5f, Larger))
            using (var made = new ReFitWeightTransferTests.Leg(.38f))
            {
                var clothing = target.Wear(ReFitWeightTransferTests.Tube(.09f, .1f, .9f, 65));
                change?.Invoke(target, clothing);
                return new ReFitEngine().Run(new ReFitRequest
                {
                    mode = mode, sourceAvatar = made.root, sourceBodyRenderer = made.body, targetAvatar = target.root, targetBodyRenderer = target.body, assetRenderer = clothing,
                    targetBlendshapes = shapes.ToList(), settings = new ReFitSettings { replaceArmature = false, savePrefab = false }
                });
            }
        }

        private static Vector3[] Shape(ReFitComputation result, string name)
        {
            Assert.That(result.success, Is.True, string.Join("\n", result.report.messages));
            var move = new Vector3[result.mesh.vertexCount];
            result.mesh.GetBlendShapeFrameVertices(result.mesh.GetBlendShapeIndex(name), 0, move, null, null);
            Assert.That(move.All(m => m.magnitude < .2f), Is.True, "Every point is a number near the leg");
            return move;
        }

        private static void Destroy(params ReFitComputation[] results)
        {
            foreach (var result in results) if (result?.mesh != null) Object.DestroyImmediate(result.mesh);
        }

        [Test]
        public void AMeshWithPositionsThatAreNoNumbersIsRefusedByName([Values(false, true)] bool clothingToo)
        {
            LogAssert.Expect(LogType.Error, new Regex("mesh-broken"));
            var result = Fit((target, clothing) =>
            {
                var mesh = clothingToo ? clothing.sharedMesh : target.body.sharedMesh;
                var vertices = mesh.vertices;
                vertices[100].y = float.NaN;
                mesh.vertices = vertices;
            });
            Assert.That(result.success, Is.False);
            var error = result.report.messages.Single(m => m.code == "mesh-broken");
            Assert.That(error.text, Does.Contain(clothingToo ? "Trouser leg" : "Body"));
            Destroy(result);
        }

        [Test]
        public void ADamagedBlendshapeCostsOnlyItself([Values(ReFitMode.Blendshape, ReFitMode.MeshAndBlendshape)] ReFitMode mode)
        {
            void Shapes(ReFitWeightTransferTests.Leg target, SkinnedMeshRenderer _)
            {
                var mesh = target.body.sharedMesh;
                void Add(string name, float bad)
                {
                    var deltas = mesh.vertices.Select(p => new Vector3(p.x, 0f, p.z) * (.2f * Mathf.Clamp01(1f - Mathf.Abs(p.y - .7f) / .1f))).ToArray();
                    // Unity takes a delta that is no number for none.
                    if (bad != 0f) deltas[2500].x = bad;
                    mesh.AddBlendShapeFrame(name, 100f, deltas, null, null);
                }
                Add("Muscles", 0f);
                Add("Endless", float.PositiveInfinity);
                Add("Off the world", 1e30f);
            }
            ReFitComputation alone = null, among = null;
            try
            {
                alone = Fit(Shapes, mode, "Muscles");
                among = Fit(Shapes, mode, "Muscles", "Endless", "Off the world");
                Assert.That(among.success, Is.True, string.Join("\n", among.report.messages));
                Assert.That(among.secondarySourceShapeNames, Is.EqualTo(new[] { "Muscles" }));
                Assert.That(among.report.messages.Count(m => m.code == "blendshape-broken" && m.severity == ReFitSeverity.Warning), Is.EqualTo(2));
                var shape = Shape(among, among.secondaryShapeNames[0]);
                Assert.That(shape.Max(m => m.magnitude), Is.GreaterThan(.01f), "The clothing follows the good one");
                Assert.That(shape, Is.EqualTo(Shape(alone, alone.secondaryShapeNames[0])), "As if it had been asked for alone");
                if (mode != ReFitMode.Blendshape) Assert.That(Shape(among, among.primaryShapeName), Is.EqualTo(Shape(alone, alone.primaryShapeName)));
            }
            finally { Destroy(alone, among); }
        }

        [Test]
        public void UnsoundWeightsAndTrianglesWithoutAreaAreFitted()
        {
            ReFitComputation sound = null, unsound = null;
            try
            {
                sound = Fit(null);
                unsound = Fit((target, clothing) =>
                {
                    foreach (var renderer in new[] { target.body, clothing })
                    {
                        var mesh = renderer.sharedMesh;
                        var weights = mesh.boneWeights;
                        for (int v = 0; v < weights.Length; v += 7) { weights[v].weight0 *= .5f; weights[v].weight1 *= .5f; }
                        weights[1000] = default;
                        weights[1001].boneIndex3 = 99;
                        weights[1001].weight3 = .5f;
                        LogAssert.Expect(LogType.Error, "Bone index is not within the number of bones.");
                        mesh.boneWeights = weights;
                        mesh.triangles = mesh.triangles.Concat(new[] { 40, 40, 41, 1200, 1200, 1200 }).ToArray();
                    }
                });
                Vector3[] expected = Shape(sound, sound.primaryShapeName), given = Shape(unsound, unsound.primaryShapeName);
                for (int v = 0; v < given.Length; v++) Assert.That((given[v] - expected[v]).magnitude, Is.LessThan(.004f), "Vertex " + v);
                Assert.That(unsound.report.messages.Select(m => m.code), Has.Member("bending-covered"));
                Assert.That(unsound.mesh.boneWeights.All(w => Mathf.Abs(w.weight0 + w.weight1 + w.weight2 + w.weight3 - 1f) < .001f && w.boneIndex3 < 4), Is.True);
            }
            finally { Destroy(sound, unsound); }
        }

        [Test]
        public void AMirroredAvatarGetsTheSameFit()
        {
            ReFitComputation plain = null, mirrored = null;
            try
            {
                plain = Fit(null);
                mirrored = Fit((target, clothing) =>
                {
                    foreach (var mesh in new[] { target.body.sharedMesh, clothing.sharedMesh })
                    {
                        mesh.vertices = mesh.vertices.Select(p => new Vector3(-p.x, p.y, p.z)).ToArray();
                        mesh.triangles = mesh.triangles.Reverse().ToArray();
                        mesh.RecalculateNormals();
                    }
                    target.root.transform.localScale = new Vector3(-1f, 1f, 1f);
                });
                Vector3[] expected = Shape(plain, plain.primaryShapeName), given = Shape(mirrored, mirrored.primaryShapeName);
                for (int v = 0; v < given.Length; v++)
                    Assert.That((new Vector3(-given[v].x, given[v].y, given[v].z) - expected[v]).magnitude, Is.LessThan(.002f), "Vertex " + v);
            }
            finally { Destroy(plain, mirrored); }
        }

        [Test]
        public void LinesAndPointsInAModelAreLeftOut()
        {
            ReFitComputation plain = null, guided = null;
            try
            {
                plain = Fit(null);
                guided = Fit((target, clothing) =>
                {
                    foreach (var mesh in new[] { target.body.sharedMesh, clothing.sharedMesh })
                    {
                        mesh.subMeshCount = 3;
                        mesh.SetIndices(new[] { 0, 1, 1, 2 }, MeshTopology.Lines, 1);
                        mesh.SetIndices(new[] { 5 }, MeshTopology.Points, 2);
                    }
                });
                Assert.That(Shape(guided, guided.primaryShapeName), Is.EqualTo(Shape(plain, plain.primaryShapeName)));
                Assert.That(guided.mesh.GetTopology(1), Is.EqualTo(MeshTopology.Lines), "The clothing keeps them");
            }
            finally { Destroy(plain, guided); }
        }

        [Test]
        public void AnAvatarWithoutAnimatorKeepsItsArmatureWithClothingAboveIt()
        {
            using (var leg = new ReFitWeightTransferTests.Leg(.5f))
            {
                var toes = new GameObject("LeftToeBase").transform;
                toes.SetParent(leg.root.transform.Find("Hips").GetComponentsInChildren<Transform>().First(t => t.name == "LeftFoot"), false);
                leg.Wear(ReFitWeightTransferTests.Tube(.09f, .1f, .9f, 65)).transform.parent.SetAsFirstSibling();
                var hips = leg.root.transform.Find("Hips");
                var index = HumanoidBoneMapper.BuildNameIndex(leg.root.transform);
                foreach (string name in new[] { "Hips", "LeftUpperLeg", "LeftFoot" })
                    Assert.That(index[BoneNames.Normalize(name)].IsChildOf(hips), Is.True, name);
            }
        }
    }
}
