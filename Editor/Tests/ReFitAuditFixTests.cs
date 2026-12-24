using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using Orbiters.Toolkit.Meshes;

namespace Orbiters.ReFit.Editor.Tests
{
    /// <summary>
    /// Fixes from the 2026-10-28 audit: closest points on collapsed triangles, shown shapes turning the captured normals, inert staging copies and the four-influence notice.
    /// </summary>
    public sealed class ReFitAuditFixTests
    {
        [Test]
        public void CollapsedTrianglesGiveFiniteClosestPoints()
        {
            var cases = new[]
            {
                // two corners on one point, all three on a line, all three on one point
                (Vector3.zero, Vector3.zero, Vector3.right, new Vector3(.5f, 1f, 0f), new Vector3(.5f, 0f, 0f)),
                (Vector3.right, Vector3.zero, Vector3.zero, new Vector3(.5f, 1f, 0f), new Vector3(.5f, 0f, 0f)),
                (Vector3.zero, Vector3.right, Vector3.right * 2f, new Vector3(1.5f, 1f, 0f), new Vector3(1.5f, 0f, 0f)),
                (Vector3.zero, Vector3.right * 2f, Vector3.right, new Vector3(3f, 1f, 0f), new Vector3(2f, 0f, 0f)),
                (Vector3.one, Vector3.one, Vector3.one, Vector3.zero, Vector3.one),
            };
            foreach (var (a, b, c, p, expected) in cases)
            {
                var q = MeshBvh.ClosestPointOnTriangle(p, a, b, c, out var bary);
                Assert.That(Finite(q) && Finite(bary), Is.True, $"{a} {b} {c} from {p}: {q} {bary}");
                Assert.That((q - expected).magnitude, Is.LessThan(1e-5f), $"{a} {b} {c} from {p}: {q}");
                Assert.That(bary.x + bary.y + bary.z, Is.EqualTo(1f).Within(1e-5f));
                Assert.That((a * bary.x + b * bary.y + c * bary.z - q).magnitude, Is.LessThan(1e-5f), "Barycentric coordinates give the point.");
            }

            // A triangle with area answers as before.
            var flat = MeshBvh.ClosestPointOnTriangle(new Vector3(.25f, .25f, 1f), Vector3.zero, Vector3.right, Vector3.up, out var flatBary);
            Assert.That((flat - new Vector3(.25f, .25f, 0f)).magnitude, Is.LessThan(1e-6f));
            Assert.That((flatBary - new Vector3(.5f, .25f, .25f)).magnitude, Is.LessThan(1e-6f));
        }

        [Test]
        public void ShownShapesTurnTheCapturedNormals()
        {
            var scene = EditorSceneManager.NewPreviewScene();
            var mesh = new Mesh
            {
                vertices = new[] { Vector3.zero, Vector3.right, Vector3.forward },
                normals = new[] { Vector3.up, Vector3.up, Vector3.up },
                triangles = new[] { 0, 2, 1 },
            };
            // The shape lifts the triangle and tilts its normals towards +x.
            var tilt = (new Vector3(1f, 1f, 0f).normalized - Vector3.up);
            mesh.AddBlendShapeFrame("Tilt", 100f, new[] { Vector3.up, Vector3.up, Vector3.up }, new[] { tilt, tilt, tilt }, null);
            try
            {
                var go = new GameObject("Shaped");
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, scene);
                var renderer = go.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = mesh;
                renderer.SetBlendShapeWeight(0, 100f);

                var shown = MeshSnapshot.Capture(renderer, false, null, null);
                Assert.That(shown.localVertices[0], Is.EqualTo(Vector3.up));
                Assert.That(Vector3.Angle(shown.worldNormals[0], new Vector3(1f, 1f, 0f)), Is.LessThan(.01f), "Normals follow the shown shape.");
                Assert.That(shown.baseNormals[0], Is.EqualTo(Vector3.up), "The authored normals stay the rest normals.");

                var rest = MeshSnapshot.Capture(renderer, false, new Dictionary<int, float> { [0] = 0f }, null);
                Assert.That(Vector3.Angle(rest.worldNormals[0], Vector3.up), Is.LessThan(.01f));
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
                Object.DestroyImmediate(mesh);
            }
        }

        [Test]
        public void StagingCopiesNeverEnableTheirScripts()
        {
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var original = new GameObject("Original");
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(original, scene);
                var child = new GameObject("Child").transform;
                child.SetParent(original.transform, false);
                child.gameObject.AddComponent<EnableCounter>();
                var parent = new GameObject("Stage").transform;
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(parent.gameObject, scene);
                original.transform.position = new Vector3(1f, 2f, 3f);

                EnableCounter.enables = 0;
                var clone = PoseNormalizer.Clone(original, parent);
                try
                {
                    Assert.That(EnableCounter.enables, Is.Zero, "OnEnable ran on the staging copy.");
                    Assert.That(clone.activeInHierarchy, Is.True);
                    Assert.That(clone.transform.parent, Is.SameAs(parent));
                    Assert.That(clone.transform.position, Is.EqualTo(original.transform.position));
                    Assert.That(clone.GetComponentInChildren<EnableCounter>(true).enabled, Is.False);
                }
                finally
                {
                    Object.DestroyImmediate(clone);
                }
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        [Test]
        public void ReducedSkinInfluencesAreReported()
        {
            var six = SkinnedQuad(6);
            var four = SkinnedQuad(4);
            try
            {
                var report = new ReFitReport();
                ReFitEngine.ReportReducedInfluences(six, four, report);
                Assert.That(report.messages.Select(m => m.code), Is.EqualTo(new[] { "skin-influences-reduced" }));
                Assert.That(report.messages[0].severity, Is.EqualTo(ReFitSeverity.Warning));

                var kept = new ReFitReport();
                ReFitEngine.ReportReducedInfluences(six, six, kept);
                ReFitEngine.ReportReducedInfluences(four, four, kept);
                Assert.That(kept.messages, Is.Empty);
            }
            finally
            {
                Object.DestroyImmediate(six);
                Object.DestroyImmediate(four);
            }
        }

        private static Mesh SkinnedQuad(int influences)
        {
            var mesh = new Mesh { vertices = new[] { Vector3.zero, Vector3.right, Vector3.up }, triangles = new[] { 0, 1, 2 } };
            mesh.bindposes = Enumerable.Repeat(Matrix4x4.identity, influences).ToArray();
            var perVertex = new Unity.Collections.NativeArray<byte>(3, Unity.Collections.Allocator.Temp);
            var weights = new Unity.Collections.NativeArray<BoneWeight1>(3 * influences, Unity.Collections.Allocator.Temp);
            for (int v = 0; v < 3; v++)
            {
                perVertex[v] = (byte)influences;
                for (int k = 0; k < influences; k++)
                    weights[v * influences + k] = new BoneWeight1 { boneIndex = k, weight = (influences - k) / (influences * (influences + 1) / 2f) };
            }
            mesh.SetBoneWeights(perVertex, weights);
            perVertex.Dispose();
            weights.Dispose();
            return mesh;
        }

        /// <summary>Counts OnEnable calls, in edit mode too (a staging copy must never enable it).</summary>
        [ExecuteAlways]
        private sealed class EnableCounter : MonoBehaviour
        {
            public static int enables;
            private void OnEnable() => enables++;
        }

        private static bool Finite(Vector3 v) => !float.IsNaN(v.x + v.y + v.z) && !float.IsInfinity(v.x + v.y + v.z);

    }

}
