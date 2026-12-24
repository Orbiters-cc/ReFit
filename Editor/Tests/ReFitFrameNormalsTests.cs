using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Orbiters.ReFit.Editor.Tests
{
    /// <summary>Normals the refit writes: those of clothing posed on moved bones, and those of a transfer's frames.</summary>
    public sealed class ReFitFrameNormalsTests
    {
        [Test]
        public void NormalsFollowFabricBetweenBonesThatMovedApart()
        {
            var root = new GameObject("Bones moved apart") { hideFlags = HideFlags.HideAndDontSave };
            Mesh mesh = null, posed = null;
            try
            {
                var renderer = root.AddComponent<SkinnedMeshRenderer>();
                Transform Bone(string name)
                {
                    var bone = new GameObject(name).transform;
                    bone.SetParent(root.transform, false);
                    return bone;
                }
                var still = Bone("Still");
                var raised = Bone("Raised");
                BoneWeight On(int bone) => new BoneWeight { boneIndex0 = bone, weight0 = 1f };
                mesh = new Mesh
                {
                    vertices = new[] { Vector3.zero, Vector3.forward, Vector3.right, new Vector3(1f, 0f, 1f) },
                    normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up },
                    tangents = new[] { new Vector4(1f, 0f, 0f, 1f), new Vector4(1f, 0f, 0f, 1f), new Vector4(1f, 0f, 0f, 1f), new Vector4(1f, 0f, 0f, 1f) },
                    triangles = new[] { 0, 1, 2, 2, 1, 3 },
                    boneWeights = new[] { On(0), On(0), On(1), On(1) },
                    bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity },
                };
                renderer.sharedMesh = mesh;
                renderer.bones = new[] { still, raised };
                raised.localPosition = Vector3.up;

                Assert.That(PoseNormalizer.BakeCurrentSkinPoseAsDefault(renderer), Is.True);
                posed = renderer.sharedMesh;
                foreach (var normal in posed.normals) Assert.That(Vector3.Angle(normal, new Vector3(-1f, 1f, 0f)), Is.LessThan(.1f));
                foreach (var tangent in posed.tangents) Assert.That(Vector3.Angle(tangent, new Vector3(1f, 1f, 0f)), Is.LessThan(.1f));
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(posed);
            }
        }

        [Test]
        public void KeptWeldedNormalsGiveTheSameDeltas()
        {
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            const int cells = 12;
            for (int z = 0; z <= cells; z++)
                for (int x = 0; x <= cells; x++)
                    vertices.Add(new Vector3(x * .01f, Mathf.Sin(x * .5f) * .005f, z * .01f));
            for (int z = 0; z < cells; z++)
                for (int x = 0; x < cells; x++)
                {
                    int i = z * (cells + 1) + x;
                    triangles.AddRange(new[] { i, i + cells + 1, i + 1, i + 1, i + cells + 1, i + cells + 2 });
                }
            var asset = MeshSnapshot.FromWorld(vertices.ToArray(), triangles.ToArray(), true);
            var random = new System.Random(2);
            Vector3[] Field(float size)
            {
                var field = new Vector3[vertices.Count];
                for (int i = 0; i < field.Length; i++)
                    field[i] = new Vector3((float)random.NextDouble() - .5f, (float)random.NextDouble() - .5f, (float)random.NextDouble() - .5f) * size;
                return field;
            }
            var fit = Field(.004f);
            var cache = new ReFitEngine.WeldedNormalsCache(asset, fit);
            for (int frame = 0; frame < 3; frame++)
            {
                var deltas = Field(.003f);
                foreach (var baseDeltas in new[] { null, fit, Field(.002f) })
                {
                    var expected = ReFitEngine.SurfaceDeltas(asset, deltas, baseDeltas);
                    var kept = ReFitEngine.SurfaceDeltas(asset, deltas, baseDeltas, cache);
                    Assert.That(kept.normals, Is.EqualTo(expected.normals), "Frame " + frame);
                    Assert.That(kept.tangents, Is.EqualTo(expected.tangents), "Frame " + frame);
                }
            }
        }
    }
}
