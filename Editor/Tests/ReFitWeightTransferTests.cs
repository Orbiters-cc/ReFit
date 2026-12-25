using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Orbiters.ReFit.Editor.Tests
{
    /// <summary>A refitted garment moves as the skin it lies on: what it takes from the skin, what it keeps, and how that is evened out.</summary>
    public sealed class ReFitWeightTransferTests
    {
        // A leg from the hip (y 1) over the knee to the foot (y 0), skinned to the thigh above the knee and the shin below it: the
        // avatar's, and that of the base the clothing was made for.
        private const float Hip = 1f, Knee = .5f, MadeForKnee = .38f, LegRadius = .08f, KneeBlend = .04f;

        private static float Thigh(float y, float knee, float blend = KneeBlend) => Mathf.Clamp01((y - knee) / blend * .5f + .5f);

        internal sealed class Leg : IDisposable
        {
            private readonly List<Mesh> meshes = new List<Mesh>();
            public readonly GameObject root = new GameObject("__ReFitWeights") { hideFlags = HideFlags.HideAndDontSave };
            internal readonly SkinnedMeshRenderer body;
            private readonly float knee;

            public Leg(float knee, float radius = LegRadius)
            {
                this.knee = knee;
                body = Skin("Body", root.transform, new[] { "Hips", "LeftUpperLeg", "LeftLowerLeg", "LeftFoot" }, Tube(radius, 0f, Hip, 81), y => Thigh(y, knee));
            }

            /// <summary>A mesh on an armature of its own; <paramref name="thigh"/>: the thigh's share by height, the shin has the rest.</summary>
            private SkinnedMeshRenderer Skin(string name, Transform parent, string[] names, (Vector3[] vertices, int[] triangles) shape, Func<float, float> thigh, string extra = null, Func<Vector3, float> extraShare = null)
            {
                Transform Bone(string bone, Transform under, Vector3 at)
                {
                    var t = new GameObject(bone).transform;
                    t.SetParent(under, false);
                    t.position = at;
                    return t;
                }
                var hips = Bone(names[0], parent, Vector3.up * (Hip + .05f));
                var upper = Bone(names[1], hips, Vector3.up * Hip);
                var lower = Bone(names[2], upper, Vector3.up * knee);
                var foot = Bone(names[3], lower, Vector3.zero);
                var bones = new List<Transform> { hips, upper, lower, foot };
                if (extra != null) bones.Add(Bone(extra, upper, Vector3.up * .8f));
                var mesh = new Mesh { name = name, vertices = shape.vertices, triangles = shape.triangles };
                meshes.Add(mesh);
                mesh.RecalculateNormals();
                mesh.boneWeights = shape.vertices.Select(v =>
                {
                    float share = extraShare != null ? extraShare(v) : 0f, t = thigh(v.y);
                    return new BoneWeight { boneIndex0 = 1, weight0 = t * (1f - share), boneIndex1 = 2, weight1 = (1f - t) * (1f - share), boneIndex2 = extra != null ? 4 : 0, weight2 = share };
                }).ToArray();
                mesh.bindposes = bones.Select(b => b.worldToLocalMatrix).ToArray();
                var renderer = new GameObject(name).AddComponent<SkinnedMeshRenderer>();
                renderer.transform.SetParent(parent, false);
                renderer.sharedMesh = mesh;
                renderer.bones = bones.ToArray();
                renderer.rootBone = hips;
                return renderer;
            }

            /// <summary>Clothing worn on the avatar, on its own armature, bending where its base did.</summary>
            public SkinnedMeshRenderer Wear((Vector3[] vertices, int[] triangles) shape, string extra = null, Func<Vector3, float> extraShare = null)
            {
                var clothing = new GameObject("Trousers").transform;
                clothing.SetParent(root.transform, false);
                return Skin("Trouser leg", clothing, new[] { "Hips", "Left leg", "Left knee", "Left foot" }, shape, y => Thigh(y, MadeForKnee, .1f), extra, extraShare);
            }

            /// <summary>Clothing worn on the avatar and made for it: refitted onto the avatar it is on.</summary>
            internal ReFitComputation FitInPlace(SkinnedMeshRenderer clothing) => Fit(clothing, this, new ReFitSettings { coverDifferentBaseBody = true, savePrefab = false });

            /// <summary>
            /// The refit's weights, on the clothing's own bones: as Orbiters Toolkit asks for them (the clothing keeps its armature)
            /// or on an armature rebuilt from the avatar's.
            /// </summary>
            public BoneWeight[] Refit(SkinnedMeshRenderer clothing, bool rebuilt = false)
            {
                using (var made = new Leg(MadeForKnee)) return Refit(clothing, rebuilt, made);
            }

            internal ReFitComputation Fit(SkinnedMeshRenderer clothing, Leg made, ReFitSettings settings) => new ReFitEngine().Run(new ReFitRequest
            {
                mode = ReFitMode.MeshToMesh, sourceAvatar = made.root, sourceBodyRenderer = made.body, targetAvatar = root, targetBodyRenderer = body,
                assetRenderer = clothing, settings = settings
            });

            private BoneWeight[] Refit(SkinnedMeshRenderer clothing, bool rebuilt, Leg made)
            {
                var result = Fit(clothing, made, new ReFitSettings { replaceArmature = rebuilt, savePrefab = false });
                try
                {
                    Assert.That(result.success, Is.True, string.Join("\n", result.report.messages));
                    Assert.That(result.armatureReplaced, Is.EqualTo(rebuilt));
                    if (!rebuilt) return result.mesh.boneWeights;
                    int Own(int bone) => Mathf.Max(0, Array.IndexOf(result.assetBoneToNewBoneIndices, bone));
                    return Array.ConvertAll(result.mesh.boneWeights, w =>
                    {
                        (w.boneIndex0, w.boneIndex1, w.boneIndex2, w.boneIndex3) = (Own(w.boneIndex0), Own(w.boneIndex1), Own(w.boneIndex2), Own(w.boneIndex3));
                        return w;
                    });
                }
                finally { if (result.mesh != null) Object.DestroyImmediate(result.mesh); }
            }

            public void Dispose()
            {
                Object.DestroyImmediate(root);
                foreach (var mesh in meshes) Object.DestroyImmediate(mesh);
            }
        }

        // A tube around the leg, or the part of one within so many degrees of its front.
        internal static (Vector3[] vertices, int[] triangles) Tube(float radius, float bottom, float top, int rows, float halfAngle = 180f, int around = 48)
        {
            bool closed = halfAngle >= 180f;
            int columns = closed ? around : around + 1;
            var vertices = new Vector3[rows * columns];
            for (int r = 0; r < rows; r++)
                for (int a = 0; a < columns; a++)
                {
                    float angle = Mathf.Deg2Rad * (90f - halfAngle + 2f * halfAngle * a / around);
                    vertices[r * columns + a] = new Vector3(Mathf.Cos(angle) * radius, Mathf.Lerp(bottom, top, r / (rows - 1f)), Mathf.Sin(angle) * radius);
                }
            var triangles = new List<int>();
            for (int r = 0; r + 1 < rows; r++)
                for (int a = 0; a < around; a++)
                {
                    int i = r * columns + a, j = r * columns + (a + 1) % columns, k = i + columns, l = j + columns;
                    triangles.AddRange(new[] { i, k, j, j, k, l });
                }
            return (vertices, triangles.ToArray());
        }

        private static (Vector3[] vertices, int[] triangles) Joined(params (Vector3[] vertices, int[] triangles)[] parts)
        {
            var vertices = new List<Vector3>(); var triangles = new List<int>();
            foreach (var part in parts) { triangles.AddRange(part.triangles.Select(i => i + vertices.Count)); vertices.AddRange(part.vertices); }
            return (vertices.ToArray(), triangles.ToArray());
        }

        private static float On(BoneWeight w, int bone) => (w.boneIndex0 == bone ? w.weight0 : 0f) + (w.boneIndex1 == bone ? w.weight1 : 0f) +
                                                          (w.boneIndex2 == bone ? w.weight2 : 0f) + (w.boneIndex3 == bone ? w.weight3 : 0f);

        /// <summary>The knee bent by 90°: how deep the fabric goes into the leg, along the skin under each point at rest.</summary>
        private static float DeepestWhenBent(Vector3[] vertices, BoneWeight[] weights)
        {
            var bend = Matrix4x4.TRS(Vector3.up * Knee, Quaternion.Euler(90f, 0f, 0f), Vector3.one) * Matrix4x4.Translate(Vector3.down * Knee);
            float deepest = 0f;
            for (int v = 0; v < vertices.Length; v++)
            {
                var p = vertices[v];
                float bodyThigh = Thigh(p.y, Knee), thigh = On(weights[v], 1);
                var outward = new Vector3(p.x, 0f, p.z).normalized;
                var skin = outward * LegRadius + Vector3.up * p.y;
                Vector3 Posed(Vector3 at, float share) => Vector3.Lerp(bend.MultiplyPoint3x4(at), at, share);
                var normal = Vector3.Lerp(bend.MultiplyVector(outward), outward, bodyThigh).normalized;
                deepest = Mathf.Max(deepest, -Vector3.Dot(Posed(p, thigh) - Posed(skin, bodyThigh), normal));
            }
            return deepest;
        }

        [Test]
        public void ClothingBendsWhereTheAvatarDoes([Values(false, true)] bool rebuilt)
        {
            using (var leg = new Leg(Knee))
            {
                var shape = Tube(LegRadius + .008f, .1f, .9f, 65);
                var clothing = leg.Wear(shape);
                Assert.That(DeepestWhenBent(shape.vertices, clothing.sharedMesh.boneWeights), Is.GreaterThan(.05f), "As made, the knee comes through");
                Assert.That(DeepestWhenBent(shape.vertices, leg.Refit(clothing, rebuilt)), Is.LessThan(.002f), "Refitted, it stays under the fabric");
            }
        }

        [Test]
        public void ClothingRefittedOntoTheAvatarItIsWornOnBendsWithIt()
        {
            using (var leg = new Leg(Knee))
            {
                var shape = Tube(LegRadius + .008f, .1f, .9f, 65);
                var result = leg.FitInPlace(leg.Wear(shape));
                try
                {
                    Assert.That(result.success, Is.True, string.Join("\n", result.report.messages));
                    var said = result.report.messages.Select(m => m.code).Where(code => code != "phase-timing").Distinct().ToArray();
                    Assert.That(said, Has.Member("weights-transferred"));
                    Assert.That(said, Has.Member("bending-covered"));
                    Assert.That(DeepestWhenBent(result.mesh.vertices, result.mesh.boneWeights), Is.LessThan(.002f));
                }
                finally { if (result.mesh != null) Object.DestroyImmediate(result.mesh); }
            }
        }

        [Test]
        public void ARebuiltArmatureHoldsTheAvatarsBonesAndTheClothingsOwn([Values(false, true)] bool othersWorn)
        {
            using (var leg = new Leg(Knee))
            using (var made = new Leg(MadeForKnee))
            {
                // Under the avatar the clothing has a copy of itself, bones of the same names; other clothing there may share them all.
                Func<Vector3, float> front = p => p.z > .05f && p.y > .7f ? .6f : 0f;
                if (othersWorn) leg.Wear(Tube(LegRadius + .02f, .1f, .9f, 65), "Ribbon physics", front);
                var clothing = leg.Wear(Tube(LegRadius + .008f, .1f, .9f, 65), "Ribbon physics", front);
                var result = leg.Fit(clothing, made, new ReFitSettings { replaceArmature = true, savePrefab = false });
                try
                {
                    Assert.That(result.success, Is.True, string.Join("\n", result.report.messages));
                    foreach (var bone in result.bones)
                    {
                        if (bone.name == "Ribbon physics") { Assert.That(bone.origin, Is.EqualTo(ReFitBoneOrigin.Asset)); continue; }
                        Assert.That(bone.origin, Is.EqualTo(ReFitBoneOrigin.Target), bone.name);
                        Assert.That(ReFitUtility.ResolvePath(leg.root.transform, bone.path).IsChildOf(leg.root.transform.Find("Hips")), Is.True, bone.name + " is one of the avatar's bones");
                    }
                    var kept = result.keptPlacements.Single();
                    Assert.That(result.bones[kept.boneIndex].name, Is.EqualTo("Ribbon physics"));
                    Assert.That(ReFitUtility.ResolvePath(leg.root.transform, kept.targetParentPath).name, Is.EqualTo("LeftUpperLeg"));
                }
                finally { if (result.mesh != null) Object.DestroyImmediate(result.mesh); }
            }
        }

        [Test]
        public void ClothingAboveTheAvatarsArmatureIsNotItsSkeleton()
        {
            var root = new GameObject("__ReFitHumanoid") { hideFlags = HideFlags.HideAndDontSave };
            Avatar avatar = null;
            try
            {
                var armature = Skeleton("Body", "Armature");
                avatar = AvatarBuilder.BuildHumanAvatar(root, new HumanDescription
                {
                    human = Bones.Select(b => new HumanBone { boneName = b.name, humanName = HumanTrait.BoneName[(int)b.bone], limit = new HumanLimit { useDefaultValues = true } }).ToArray(),
                    skeleton = new[] { root.transform, armature }.Concat(armature.GetComponentsInChildren<Transform>().Skip(1))
                        .Select(t => new SkeletonBone { name = t.name, position = t.localPosition, rotation = t.localRotation, scale = t.localScale }).ToArray(),
                    upperArmTwist = .5f, lowerArmTwist = .5f, upperLegTwist = .5f, lowerLegTwist = .5f, armStretch = .05f, legStretch = .05f
                });
                Assert.That(avatar.isValid && avatar.isHuman, Is.True, "The avatar of the test is a humanoid");
                root.AddComponent<Animator>().avatar = avatar;
                var worn = Skeleton("Coat", "Outfit");
                worn.SetAsFirstSibling();
                new GameObject("Strap").transform.SetParent(worn, false);
                foreach (var (_, name, _, _) in Bones)
                    Assert.That(HumanoidBoneMapper.BuildNameIndex(root.transform)[Orbiters.Toolkit.Armature.BoneNames.Normalize(name)].IsChildOf(armature), Is.True, name);
                Assert.That(HumanoidBoneMapper.BuildNameIndex(root.transform).ContainsKey(Orbiters.Toolkit.Armature.BoneNames.Normalize("Strap")), Is.False);
                Assert.That(HumanoidBoneMapper.BuildHumanoidBoneIndex(root.transform).Values.All(t => t.IsChildOf(armature)), Is.True);
            }
            finally { Object.DestroyImmediate(root); if (avatar != null) Object.DestroyImmediate(avatar); }

            Transform Skeleton(string mesh, string name)
            {
                var top = new GameObject(name).transform;
                top.SetParent(root.transform, false);
                foreach (var (_, bone, parent, at) in Bones)
                {
                    var t = new GameObject(bone).transform;
                    t.SetParent(parent == null ? top : top.GetComponentsInChildren<Transform>().First(p => p.name == parent), false);
                    t.position = at;
                }
                var skinned = new GameObject(mesh).AddComponent<SkinnedMeshRenderer>();
                skinned.transform.SetParent(root.transform, false);
                skinned.bones = top.GetComponentsInChildren<Transform>().Skip(1).ToArray();
                return top;
            }
        }

        private static readonly (HumanBodyBones bone, string name, string parent, Vector3 at)[] Bones =
        {
            (HumanBodyBones.Hips, "Hips", null, new Vector3(0f, 1f, 0f)), (HumanBodyBones.Spine, "Spine", "Hips", new Vector3(0f, 1.1f, 0f)),
            (HumanBodyBones.Head, "Head", "Spine", new Vector3(0f, 1.6f, 0f)),
            (HumanBodyBones.LeftUpperArm, "Left arm", "Spine", new Vector3(-.2f, 1.45f, 0f)), (HumanBodyBones.LeftLowerArm, "Left elbow", "Left arm", new Vector3(-.45f, 1.45f, 0f)),
            (HumanBodyBones.LeftHand, "Left wrist", "Left elbow", new Vector3(-.7f, 1.45f, 0f)),
            (HumanBodyBones.RightUpperArm, "Right arm", "Spine", new Vector3(.2f, 1.45f, 0f)), (HumanBodyBones.RightLowerArm, "Right elbow", "Right arm", new Vector3(.45f, 1.45f, 0f)),
            (HumanBodyBones.RightHand, "Right wrist", "Right elbow", new Vector3(.7f, 1.45f, 0f)),
            (HumanBodyBones.LeftUpperLeg, "Left leg", "Hips", new Vector3(-.1f, .95f, 0f)), (HumanBodyBones.LeftLowerLeg, "Left knee", "Left leg", new Vector3(-.1f, .5f, 0f)),
            (HumanBodyBones.LeftFoot, "Left ankle", "Left knee", new Vector3(-.1f, .1f, 0f)),
            (HumanBodyBones.RightUpperLeg, "Right leg", "Hips", new Vector3(.1f, .95f, 0f)), (HumanBodyBones.RightLowerLeg, "Right knee", "Right leg", new Vector3(.1f, .5f, 0f)),
            (HumanBodyBones.RightFoot, "Right ankle", "Right knee", new Vector3(.1f, .1f, 0f)),
        };

        [Test]
        public void LooseClothKeepsItsOwnWeights()
        {
            using (var leg = new Leg(Knee))
            {
                // A coat's front hanging 8 cm off the leg, open behind: it does not go around it.
                var clothing = leg.Wear(Tube(LegRadius + .08f, .1f, .9f, 65, 60f));
                var weights = leg.Refit(clothing);
                var made = clothing.sharedMesh.boneWeights;
                for (int v = 0; v < weights.Length; v++) Assert.That(On(weights[v], 1), Is.EqualTo(On(made[v], 1)).Within(.02f), "Vertex " + v);
            }
        }

        [Test]
        public void BonesOfTheClothingOnlyKeepTheirShare([Values(false, true)] bool rebuilt)
        {
            using (var leg = new Leg(Knee))
            {
                // Physics on the front of the thigh.
                var shape = Tube(LegRadius + .008f, .1f, .9f, 65);
                var clothing = leg.Wear(shape, "Ribbon physics", p => p.z > .05f && p.y > .7f ? .6f : 0f);
                var weights = leg.Refit(clothing, rebuilt);
                for (int v = 0; v < weights.Length; v++)
                    Assert.That(On(weights[v], 4), Is.EqualTo(On(clothing.sharedMesh.boneWeights[v], 4)).Within(1e-4f), "Vertex " + v);
                Assert.That(DeepestWhenBent(shape.vertices.Where(p => p.y < .7f).ToArray(), weights.Where((_, v) => shape.vertices[v].y < .7f).ToArray()), Is.LessThan(.002f));
            }
        }

        [Test]
        public void APieceMadeToMoveAsOneStaysWhole()
        {
            using (var leg = new Leg(Knee))
            {
                // A patch over the knee, wholly on the thigh as made, on trousers that bend under it.
                var trousers = Tube(LegRadius + .008f, .1f, .9f, 65);
                var patch = Tube(LegRadius + .012f, Knee - .05f, Knee + .05f, 9, 20f, 8);
                var clothing = leg.Wear(Joined(trousers, patch));
                var made = clothing.sharedMesh.boneWeights;
                for (int v = trousers.vertices.Length; v < made.Length; v++) made[v] = new BoneWeight { boneIndex0 = 1, weight0 = 1f };
                clothing.sharedMesh.boneWeights = made;
                var weights = leg.Refit(clothing);
                for (int v = trousers.vertices.Length; v < weights.Length; v++) Assert.That(weights[v], Is.EqualTo(weights[trousers.vertices.Length]), "Vertex " + v);
                Assert.That(DeepestWhenBent(trousers.vertices, weights), Is.LessThan(.002f));
            }
        }

        // Half a tube given 1 and half given 0.
        private static (WeightDiffusion diffusion, double[] values) Step(int rings, int around, float length)
        {
            var (positions, triangles) = Tube(.05f, 0f, rings * .004f, rings, 180f, around);
            var values = positions.Select((_, i) => i / around < rings / 2 ? 1.0 : 0.0).ToArray();
            return (new WeightDiffusion(positions, triangles, positions.Select(_ => length).ToArray(), positions.Select(_ => 1f).ToArray()), values);
        }

        [Test]
        public void AStepIsSpreadOverTheLengthAsked()
        {
            const int rings = 150, around = 40;
            foreach (float length in new[] { .01f, .03f })
            {
                var (diffusion, values) = Step(rings, around, length);
                Assert.That(diffusion.Solve(values), Is.True, "The solve converges");
                for (int r = 1; r < rings; r++) Assert.That(values[r * around], Is.LessThanOrEqualTo(values[(r - 1) * around] + 1e-6), "Row " + r + " is not above the one before");
                Assert.That(values.Min(), Is.GreaterThan(-1e-6));
                Assert.That(values.Max(), Is.LessThan(1 + 1e-6));
                // Past the step the field falls off as e^(-x / length).
                double fall = values[(rings / 2 + 1) * around] / values[(rings / 2 + 6) * around];
                Assert.That(fall, Is.EqualTo(Math.Exp(5 * .004 * rings / (rings - 1) / length)).Within(5).Percent, "At a length of " + length);
            }
        }

        [Test]
        public void ASolveCompiledGivesTheManagedBits()
        {
            if (!Unity.Burst.BurstCompiler.IsEnabled) Assert.Ignore("Burst compilation is off: nothing compiled to compare with.");
            var (diffusion, viaBurst) = Step(60, 40, .02f);
            var viaManaged = (double[])viaBurst.Clone();
            diffusion.Solve(viaBurst);
            try { WeightDiffusion.managed = true; diffusion.Solve(viaManaged); }
            finally { WeightDiffusion.managed = false; }
            Assert.That(viaBurst, Is.EqualTo(viaManaged));
        }
    }
}
