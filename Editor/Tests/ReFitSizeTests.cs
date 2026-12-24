using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Orbiters.ReFit.Editor.Tests
{
    /// <summary>Avatars run from well under a metre to several: the same clothing on the same body fits alike at any size.</summary>
    public sealed class ReFitSizeTests
    {
        // A trouser leg made for a leg of 8 cm radius, on one of 11 cm that bends elsewhere, all of it scaled.
        private static (Vector3[] move, BoneWeight[] weights) Fit(float size, float tightness)
        {
            using (var target = new ReFitWeightTransferTests.Leg(.5f, .11f))
            using (var made = new ReFitWeightTransferTests.Leg(.38f))
            {
                var clothing = target.Wear(ReFitWeightTransferTests.Tube(.09f, .1f, .9f, 65));
                foreach (var leg in new[] { target, made })
                {
                    // An avatar, not a leg: measured from hips to head and down to the foot.
                    var head = new GameObject("Head").transform;
                    head.SetParent(leg.root.transform.Find("Hips"), false);
                    head.position = Vector3.up * 1.6f;
                }
                target.root.transform.localScale = made.root.transform.localScale = Vector3.one * size;
                var result = target.Fit(clothing, made, new ReFitSettings { replaceArmature = false, savePrefab = false, tightness = tightness });
                try
                {
                    Assert.That(result.success, Is.True, string.Join("\n", result.report.messages));
                    var move = new Vector3[result.mesh.vertexCount];
                    result.mesh.GetBlendShapeFrameVertices(result.mesh.GetBlendShapeIndex(result.primaryShapeName), 0, move, null, null);
                    return (move, result.mesh.boneWeights);
                }
                finally { if (result.mesh != null) Object.DestroyImmediate(result.mesh); }
            }
        }

        [Test]
        public void AnAvatarOfAnySizeIsFittedAlike([Values(.4f, 3f)] float size, [Values(.5f, .9f)] float tightness)
        {
            var (move, weights) = Fit(1f, tightness);
            var (sized, sizedWeights) = Fit(size, tightness);
            Assert.That(move.Max(m => m.magnitude), Is.GreaterThan(.02f), "The larger leg pushes it out");
            // In the clothing's own space, so up to the scale.
            for (int v = 0; v < move.Length; v++)
            {
                Assert.That((sized[v] - move[v]).magnitude, Is.LessThan(2e-4f), "Vertex " + v);
                Assert.That(sizedWeights[v].boneIndex0, Is.EqualTo(weights[v].boneIndex0).Or.Matches<int>(_ => weights[v].weight0 < .51f), "Vertex " + v);
                Assert.That(sizedWeights[v].weight0, Is.EqualTo(weights[v].weight0).Within(.01f), "Vertex " + v);
            }
        }
    }
}
