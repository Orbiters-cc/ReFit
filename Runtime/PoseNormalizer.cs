using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Orbiters.Toolkit.Meshes;

namespace Orbiters.ReFit
{
    /// <summary>
    /// A temporary, hidden copy of the source avatar, target avatar and asset in their authored/imported pose,
    /// scale-matched and root-aligned so their surfaces can be compared in world space.
    /// Dispose to destroy the staged clones.
    /// </summary>
    public class NormalizedStage : IDisposable
    {
        public GameObject stagingRoot;
        /// <summary>Clone of the source avatar (same object as <see cref="targetRoot"/> when source == target).</summary>
        public GameObject sourceRoot;
        /// <summary>Clone of the target avatar.</summary>
        public GameObject targetRoot;
        /// <summary>Clone of the asset renderer.</summary>
        public SkinnedMeshRenderer assetRenderer;
        public SkinnedMeshRenderer sourceBody;
        public SkinnedMeshRenderer targetBody;
        internal MeshSnapshot sourceSurface;
        internal Mesh ownedAssetMesh;

        internal Mesh TakeAssetMesh()
        {
            var mesh = ownedAssetMesh;
            ownedAssetMesh = null;
            return mesh;
        }
        public Dictionary<HumanBodyBones, Transform> sourceHumanMap;
        public Dictionary<HumanBodyBones, Transform> targetHumanMap;
        /// <summary>Root transform of the staged standalone asset (null when the asset lives on the source avatar).</summary>
        public Transform assetStageRoot;
        /// <summary>
        /// The clothing's own copy within the staged target when it is worn there: neither its bones nor its meshes are the
        /// avatar's, and nothing that looks for the avatar's skeleton or body may find them.
        /// </summary>
        public Transform wornAssetCopy;
        /// <summary>Body shapes the asset sets while worn (see <see cref="ReFitRequest.wornBodyShapes"/>).</summary>
        internal Dictionary<string, float> wornBodyShapes;
        /// <summary>True when the asset renderer is part of the source avatar hierarchy (shares its armature).</summary>
        public bool assetOnSourceAvatar;
        /// <summary>
        /// True when the asset already lives in the TARGET avatar's space (it is parented under the target, and
        /// the source is a separate reference). Such assets must NOT be scaled/posed onto the source — they are
        /// already at the target's scale and position; the source body is brought to target space for comparison.
        /// </summary>
        public bool assetInTargetSpace;
        /// <summary>True when the asset's joints lay elsewhere than the source's and taking the source's pose moved it by more than
        /// <see cref="PoseNormalizer.ReposedBy"/>: it was not made in place over the source body, whose limbs may come through it.</summary>
        internal bool assetReposed;
        /// <summary>The clothing's normals as skinning alone poses them (renderer space), or null when its pose was not baked: what
        /// finds the skin under it. Turned with the surface, as its mesh has them, the lapels beside a neck took the neck for theirs.</summary>
        internal Vector3[] skinnedAssetNormals;
        /// <summary>True when source and target are the same avatar (Blendshape mode without a distinct source).</summary>
        public bool sourceIsTarget;
        /// <summary>Name-based map of staged asset bones to staged source bones (standalone assets only; values may be null).</summary>
        public Dictionary<Transform, Transform> assetBoneToSource = new Dictionary<Transform, Transform>();
        /// <summary>Uniform scale of the whole stage: what brings the target body to a person's size (<see cref="PoseNormalizer.PersonLength"/>).</summary>
        public float size = 1f;
        /// <summary>Uniform scale applied to the source side so it matches the target size.</summary>
        public float appliedScale = 1f;
        /// <summary>The real object the asset paths are relative to (asset hierarchy root, or the avatar carrying it).</summary>
        public GameObject realAssetObject;
        /// <summary>Child-index path of the asset renderer inside <see cref="realAssetObject"/>.</summary>
        public int[] assetRendererPath;

        public void Dispose()
        {
            if (stagingRoot != null) UnityEngine.Object.DestroyImmediate(stagingRoot);
            if (ownedAssetMesh != null) UnityEngine.Object.DestroyImmediate(ownedAssetMesh);
            ownedAssetMesh = null;
            stagingRoot = null;
        }
    }

    /// <summary>Builds <see cref="NormalizedStage"/> instances: cloning, scale matching and asset armature posing.</summary>
    public static class PoseNormalizer
    {
        /// <summary>
        /// Creates the normalized stage for a request. Returns null (with errors in <paramref name="report"/>) when the
        /// request cannot be staged at all. Warnings never abort.
        /// </summary>
        public static NormalizedStage CreateStage(ReFitRequest request, ReFitReport report)
        {
            if (request == null) { report.Error("bad-request", "Request is null."); return null; }
            if (request.assetRenderer == null) { report.Error("missing-asset", "No asset renderer set."); return null; }
            if (request.assetRenderer.sharedMesh == null) { report.Error("missing-asset-mesh", "The asset renderer has no mesh."); return null; }
            if (request.targetAvatar == null) { report.Error("missing-target", "No target avatar set."); return null; }

            var stage = new NormalizedStage();
            stage.stagingRoot = new GameObject("__ReFit_Staging__") { hideFlags = HideFlags.HideAndDontSave };

            try
            {
                BuildClones(request, stage, report);
                if (stage.assetRenderer == null || stage.targetBody == null || stage.sourceBody == null)
                {
                    report.Error("staging-failed", "Could not resolve the staged renderers (see previous messages).");
                    stage.Dispose();
                    return null;
                }

                foreach (var renderer in new[] { stage.assetRenderer, stage.targetBody, stage.sourceBody })
                    if (!MeshSnapshot.Usable(MeshSnapshot.SkinnedPositions(renderer, null)))
                    {
                        report.Error("mesh-broken", $"'{renderer.name}' cannot be fitted: positions of its mesh '{renderer.sharedMesh.name}', of a blendshape it shows or of its " +
                                                    "bones are no numbers. Import or export the model again.");
                        stage.Dispose();
                        return null;
                    }

                stage.sourceHumanMap = HumanoidBoneMapper.GetHumanoidMap(stage.sourceRoot, report, stage.sourceIsTarget ? stage.wornAssetCopy : null);
                stage.targetHumanMap = stage.sourceIsTarget
                    ? stage.sourceHumanMap
                    : HumanoidBoneMapper.GetHumanoidMap(stage.targetRoot, report, stage.wornAssetCopy);

                ScaleToPerson(stage, report);
                if (!stage.sourceIsTarget) ScaleAndAlign(stage, report);

                stage.wornBodyShapes = request.wornBodyShapes;
                PoseAsset(stage, report);
                if (!stage.assetOnSourceAvatar && stage.assetRenderer != null &&
                    BakeCurrentSkinPoseAsDefault(stage.assetRenderer, out stage.skinnedAssetNormals, report))
                    stage.ownedAssetMesh = stage.assetRenderer.sharedMesh;
                if (request.settings.coverDifferentBaseBody && !request.settings.replaceArmature && request.mode != ReFitMode.Blendshape)
                    SeparateLegsForCoverage(stage, report);
                return stage;
            }
            catch (Exception e)
            {
                report.Error("staging-exception", $"Unexpected error while staging: {e.Message}\n{e.StackTrace}");
                stage.Dispose();
                return null;
            }
        }

        private static void SeparateLegsForCoverage(NormalizedStage stage, ReFitReport report)
        {
            // Only garments actually skinned to both thighs need a temporary star pose. Bake the
            // authored rest pose first; inverse skin matrices then return fitted deltas to that pose.
            var assetBones = stage.assetRenderer.bones;
            var assetMatching = HumanoidBoneMapper.MatchBonesByName(assetBones, stage.sourceRoot.transform,
                stage.sourceIsTarget ? stage.wornAssetCopy : null);
            var used = new HashSet<Transform>();
            foreach (var weight in stage.assetRenderer.sharedMesh.boneWeights)
            {
                AddUsedBone(used, assetBones, weight.boneIndex0, weight.weight0);
                AddUsedBone(used, assetBones, weight.boneIndex1, weight.weight1);
                AddUsedBone(used, assetBones, weight.boneIndex2, weight.weight2);
                AddUsedBone(used, assetBones, weight.boneIndex3, weight.weight3);
            }
            foreach (var kind in Thighs)
            {
                if (!stage.sourceHumanMap.TryGetValue(kind, out var source) || source == null ||
                    !stage.targetHumanMap.TryGetValue(kind, out var target) || target == null) return;
                bool matched = false;
                foreach (var pair in assetMatching) if (used.Contains(pair.Key) && pair.Value == source) { matched = true; break; }
                if (!matched) return;
            }
            // Thighs apart have room for fabric between them as they are. Spread, clothing skinned to the hips there (shorts often
            // are, down to the knees) stays where the thighs were and they come back through it.
            if (!ThighsMeet(stage))
            {
                report.Info("coverage-star-pose-skipped", "The target's thighs do not meet: fitted as they stand, without spreading them.");
                return;
            }
            if (SpreadThighs(stage, 20f) == null) return;
            stage.sourceSurface = null;
            report.Info("coverage-star-pose", "Separated both thighs by 20 degrees on temporary copies for cross-base coverage. The clothing keeps its authored pose and skin weights.");
        }

        private static readonly HumanBodyBones[] Thighs = { HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg };

        // Skin of either thigh this close to the other's (at the shapes the clothing is worn with) makes them meet; closer
        // than ThighSeam it is one point of the mesh (a pole on the middle), not two thighs.
        private const float ThighContact = .01f, ThighSeam = .0005f;
        private const int ContactPoints = 16;

        /// <summary>
        /// Whether the target's thighs touch: skin moved mostly by one thigh (or a bone under it) lies within ThighContact of
        /// skin moved mostly by the other, facing it, at ContactPoints points or more. Skin of one surface across the crotch,
        /// weighted to either thigh on its side of the middle, faces the same way and does not count; nor do vertices of one
        /// point (the Ultipaw's crotch gathers hundreds on the middle, each thigh's half facing the other's).
        /// </summary>
        private static bool ThighsMeet(NormalizedStage stage)
        {
            var body = stage.targetBody;
            if (body == null || body.sharedMesh == null || stage.targetHumanMap == null ||
                !stage.targetHumanMap.TryGetValue(HumanBodyBones.LeftUpperLeg, out var left) || left == null ||
                !stage.targetHumanMap.TryGetValue(HumanBodyBones.RightUpperLeg, out var right) || right == null) return true;
            var snapshot = MeshSnapshot.Capture(body, false, ReFitWornShapes.Overrides(body, stage.wornBodyShapes), null);
            var bones = body.bones;
            var side = new sbyte[bones.Length];
            for (int b = 0; b < bones.Length; b++)
                if (bones[b] != null) side[b] = bones[b].IsChildOf(left) ? (sbyte)1 : bones[b].IsChildOf(right) ? (sbyte)2 : (sbyte)0;
            var weights = body.sharedMesh.boneWeights;
            var vertexSide = new sbyte[snapshot.worldVertices.Length];
            for (int v = 0; v < vertexSide.Length && v < weights.Length; v++)
            {
                var w = weights[v];
                float l = 0, r = 0;
                void Add(int index, float weight)
                {
                    if (index < 0 || index >= side.Length) return;
                    if (side[index] == 1) l += weight; else if (side[index] == 2) r += weight;
                }
                Add(w.boneIndex0, w.weight0); Add(w.boneIndex1, w.weight1); Add(w.boneIndex2, w.weight2); Add(w.boneIndex3, w.weight3);
                vertexSide[v] = l > .5f ? (sbyte)1 : r > .5f ? (sbyte)2 : (sbyte)0;
            }
            var include = new bool[snapshot.triangles.Length / 3];
            int included = 0;
            for (int t = 0; t < include.Length; t++)
                if (include[t] = vertexSide[snapshot.triangles[t * 3]] == 2 && vertexSide[snapshot.triangles[t * 3 + 1]] == 2 && vertexSide[snapshot.triangles[t * 3 + 2]] == 2)
                    included++;
            // Thigh skin is not told apart by its skinning: spread them as before.
            if (included == 0) return true;
            var rightIndex = MeshSnapshot.BuildIndex(snapshot, include);
            var faces = snapshot.CacheFaceNormals();
            int touching = 0;
            for (int v = 0; v < vertexSide.Length; v++)
            {
                if (vertexSide[v] != 1) continue;
                var hit = rightIndex.ClosestPoint(snapshot.worldVertices[v], ThighContact);
                if (hit.Found && hit.Distance > ThighSeam && Vector3.Dot(snapshot.worldNormals[v], faces[hit.TriangleOrNone]) < -.5f &&
                    ++touching >= ContactPoints) return true;
            }
            return false;
        }

        /// <summary>
        /// Turns both thighs of every staged rig away from the midline by <paramref name="degrees"/> (around the target's
        /// forward axis): the source and target thighs and every staged renderer bone named like a source thigh (the
        /// clothing's own armature). Returns their previous local rotations to restore, or null (nothing turned) when a body
        /// has no humanoid thigh.
        /// </summary>
        private static Dictionary<Transform, Quaternion> SpreadThighs(NormalizedStage stage, float degrees)
        {
            var legs = new HashSet<Transform>();
            var sourceThighs = new HashSet<Transform>();
            foreach (var map in new[] { stage.sourceHumanMap, stage.targetHumanMap })
                foreach (var kind in Thighs)
                {
                    if (map == null || !map.TryGetValue(kind, out var leg) || leg == null) return null;
                    legs.Add(leg);
                    if (map == stage.sourceHumanMap) sourceThighs.Add(leg);
                }
            // Every renderer's bones in one match: the source's names are read once, not once per renderer.
            var staged = stage.stagingRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true).SelectMany(renderer => renderer.bones);
            foreach (var entry in HumanoidBoneMapper.MatchBonesByName(staged, stage.sourceRoot.transform, stage.sourceIsTarget ? stage.wornAssetCopy : null))
                if (entry.Value != null && sourceThighs.Contains(entry.Value)) legs.Add(entry.Key);
            var root = stage.targetRoot.transform;
            var previous = new Dictionary<Transform, Quaternion>();
            foreach (var leg in legs)
            {
                // A thigh nested under another turned one (a clothing armature merged into the avatar's) follows its parent.
                bool nested = false;
                for (var parent = leg.parent; parent != null && !nested; parent = parent.parent) nested = legs.Contains(parent);
                if (nested) continue;
                previous[leg] = leg.localRotation;
                float side = Vector3.Dot(leg.position - root.position, root.right) >= 0 ? 1 : -1;
                leg.rotation = Quaternion.AngleAxis(side * degrees, root.forward) * leg.rotation;
            }
            return previous;
        }

        private static void AddUsedBone(HashSet<Transform> used, Transform[] bones, int index, float weight)
        {
            if (weight > .001f && index >= 0 && index < bones.Length && bones[index] != null) used.Add(bones[index]);
        }

        // ------------------------------------------------------------------
        // Cloning
        // ------------------------------------------------------------------

        private static void BuildClones(ReFitRequest request, NormalizedStage stage, ReFitReport report)
        {
            stage.targetRoot = Clone(request.targetAvatar, stage.stagingRoot.transform);
            stage.sourceIsTarget = request.sourceAvatar == null || request.sourceAvatar == request.targetAvatar;
            stage.sourceRoot = stage.sourceIsTarget ? stage.targetRoot : Clone(request.sourceAvatar, stage.stagingRoot.transform);

            bool targetSpaceAsset = ShouldStageAssetAsTargetSpace(request, stage);

            // Asset: either part of the source avatar hierarchy, or a standalone hierarchy.
            var carrier = targetSpaceAsset ? null : (stage.sourceIsTarget ? request.targetAvatar : request.sourceAvatar);
            if (carrier != null && request.assetRenderer.transform.IsChildOf(carrier.transform))
            {
                stage.assetOnSourceAvatar = true;
                stage.realAssetObject = carrier;
                stage.assetRendererPath = ReFitUtility.IndexPath(request.assetRenderer.transform, carrier.transform);
                var t = ReFitUtility.ResolvePath(stage.sourceRoot.transform, stage.assetRendererPath);
                stage.assetRenderer = t != null ? t.GetComponent<SkinnedMeshRenderer>() : null;
                if (stage.assetRenderer == null)
                    report.Error("asset-clone-failed", "Could not locate the asset renderer inside the staged avatar clone.");
            }
            else
            {
                // The asset already lives in the target avatar's space when it is parented under the target and
                // the source is a distinct reference (e.g. "fit a blendshape on my avatar", or the MCB module).
                stage.assetInTargetSpace = targetSpaceAsset && request.targetAvatar != null &&
                                           request.assetRenderer.transform.IsChildOf(request.targetAvatar.transform);

                var realAssetRoot = FindAssetObjectRoot(request);
                stage.realAssetObject = realAssetRoot.gameObject;
                stage.assetRendererPath = ReFitUtility.IndexPath(request.assetRenderer.transform, realAssetRoot);
                var assetClone = Clone(realAssetRoot.gameObject, stage.stagingRoot.transform);
                stage.assetStageRoot = assetClone.transform;
                var t = ReFitUtility.ResolvePath(assetClone.transform, stage.assetRendererPath);
                stage.assetRenderer = t != null ? t.GetComponent<SkinnedMeshRenderer>() : null;
                if (stage.assetRenderer == null)
                    report.Error("asset-clone-failed", "Could not locate the asset renderer inside the staged asset clone.");
                else
                {
                    MarkTargetNestedAssetCopy(request, stage, realAssetRoot, report);
                    RebindExternalBones(request, stage, realAssetRoot, assetClone.transform, report);
                }
            }

            var sourceExcludedRoot = stage.sourceIsTarget ? stage.wornAssetCopy : null;
            stage.sourceBody = ResolveBodyRenderer(stage.sourceRoot, request.sourceBodyRenderer,
                stage.sourceIsTarget ? request.targetAvatar : request.sourceAvatar, stage.assetRenderer, report, "source", sourceExcludedRoot);
            stage.targetBody = stage.sourceIsTarget && request.targetBodyRenderer == null && request.sourceBodyRenderer == null
                ? stage.sourceBody
                : ResolveBodyRenderer(stage.targetRoot, request.targetBodyRenderer, request.targetAvatar, stage.assetRenderer, report, "target", stage.wornAssetCopy);
            if (stage.sourceIsTarget && stage.sourceBody == null) stage.sourceBody = stage.targetBody;
            if (stage.sourceIsTarget && stage.targetBody == null) stage.targetBody = stage.sourceBody;
        }

        private static bool ShouldStageAssetAsTargetSpace(ReFitRequest request, NormalizedStage stage)
        {
            if (request == null || stage == null || request.assetRenderer == null || request.targetAvatar == null)
                return false;
            if (!request.assetRenderer.transform.IsChildOf(request.targetAvatar.transform))
                return false;
            if (request.assetRenderer == request.sourceBodyRenderer || request.assetRenderer == request.targetBodyRenderer)
                return false;

            // Placed by hand over the body it is refitted onto: it only shares that avatar's space, not its skeleton.
            if (stage.sourceIsTarget)
                return request.mode == ReFitMode.Blendshape || HasOwnArmature(request);

            if (request.mode != ReFitMode.MeshAndBlendshape)
                return false;

            var settings = request.settings;
            if (settings != null && !settings.replaceArmature)
                return true;

            var metadata = request.assetRenderer.GetComponent<ReFitGeneratedAssetMetadata>();
            return metadata != null && metadata.data != null;
        }

        // Clothing under an avatar that brings all of its bones, none of them moving anything else of the avatar.
        private static bool HasOwnArmature(ReFitRequest request)
        {
            var (clothing, avatar) = (request.assetRenderer, request.targetAvatar);
            var root = FindAssetObjectRoot(clothing, null, avatar, request.targetBodyRenderer, request.sourceBodyRenderer);
            return ContainsAllBones(root, clothing) && !avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Any(other => !other.transform.IsChildOf(root) && other.bones.Any(bone => bone != null && bone.IsChildOf(root)));
        }

        /// <summary>
        /// A hidden, inert copy of <paramref name="original"/> under <paramref name="parent"/>. The copy is made under an
        /// inactive holder and its behaviours are disabled before it becomes active, so no OnEnable, Start or Update of
        /// an editor-executing script runs on it. Their Awake still runs once on activation (Unity calls it for disabled
        /// scripts too): the copy has to be active for its Animator to map the humanoid bones.
        /// </summary>
        internal static GameObject Clone(GameObject original, Transform parent)
        {
            var holder = new GameObject("__ReFit_Clone__") { hideFlags = HideFlags.HideAndDontSave };
            holder.SetActive(false);
            try
            {
                var clone = UnityEngine.Object.Instantiate(original, holder.transform, false);
                clone.name = original.name;
                clone.hideFlags = HideFlags.HideAndDontSave;
                // Put it where the original is, so clothing nested under an avatar away from the world origin stays
                // on that avatar (the holder sits at the origin, unscaled).
                var source = original.transform;
                clone.transform.SetPositionAndRotation(source.position, source.rotation);
                clone.transform.localScale = source.lossyScale;

                // Make the clone inert: nothing should animate or react while it is staged.
                foreach (var behaviour in clone.GetComponentsInChildren<Behaviour>(true))
                {
                    try { behaviour.enabled = false; }
                    catch { /* some behaviours refuse; harmless */ }
                }
                clone.SetActive(true);
                clone.transform.SetParent(parent, true);
                return clone;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(holder);
            }
        }

        /// <summary>
        /// Converts the renderer's current skinned pose into a temporary mesh rest pose.
        /// This is used for scene-authored accessory poses, e.g. a T-pose hoodie whose arm bones were rotated
        /// in the scene to match an A-pose avatar before running ReFit.
        /// </summary>
        public static bool BakeCurrentSkinPoseAsDefault(SkinnedMeshRenderer renderer, ReFitReport report = null) =>
            BakeCurrentSkinPoseAsDefault(renderer, out _, report);

        /// <param name="skinnedNormals">The normals the bones alone give, or null without authored ones: see <see cref="SurfaceTurns"/>.</param>
        internal static bool BakeCurrentSkinPoseAsDefault(SkinnedMeshRenderer renderer, out Vector3[] skinnedNormals, ReFitReport report)
        {
            skinnedNormals = null;
            if (renderer == null || renderer.sharedMesh == null)
            {
                return false;
            }

            var sourceMesh = renderer.sharedMesh;
            var bones = renderer.bones;
            var bindposes = sourceMesh.bindposes;
            var weights = sourceMesh.boneWeights;
            int vertexCount = sourceMesh.vertexCount;
            if (bones == null || bones.Length == 0 ||
                bindposes == null || bindposes.Length != bones.Length ||
                weights == null || weights.Length != vertexCount)
            {
                return false;
            }

            var meshLocalToRendererLocal = new Matrix4x4[bones.Length];
            var normalLocalToRendererLocal = new Matrix4x4[bones.Length];
            var rendererWorldToLocal = renderer.transform.worldToLocalMatrix;
            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i] == null)
                {
                    meshLocalToRendererLocal[i] = Matrix4x4.identity;
                    normalLocalToRendererLocal[i] = Matrix4x4.identity;
                    continue;
                }

                var m = rendererWorldToLocal * bones[i].localToWorldMatrix * bindposes[i];
                meshLocalToRendererLocal[i] = m;
                normalLocalToRendererLocal[i] = m.inverse.transpose;
            }

            var bakedMesh = UnityEngine.Object.Instantiate(sourceMesh);
            bakedMesh.name = sourceMesh.name.Replace("(Clone)", "") + "_ScenePoseDefault";

            var sourceVertices = sourceMesh.vertices;
            var bakedVertices = new Vector3[vertexCount];
            for (int i = 0; i < vertexCount; i++)
                bakedVertices[i] = SkinPoint(sourceVertices[i], weights[i], meshLocalToRendererLocal);
            bakedMesh.vertices = bakedVertices;
            var turns = SurfaceTurns(sourceMesh, sourceVertices, bakedVertices, weights, normalLocalToRendererLocal);

            var sourceNormals = sourceMesh.normals;
            if (sourceNormals != null && sourceNormals.Length == vertexCount)
            {
                skinnedNormals = new Vector3[vertexCount];
                var bakedNormals = new Vector3[vertexCount];
                for (int i = 0; i < vertexCount; i++)
                {
                    skinnedNormals[i] = SkinDirection(sourceNormals[i], weights[i], normalLocalToRendererLocal, true);
                    bakedNormals[i] = turns[i] * skinnedNormals[i];
                }
                bakedMesh.normals = bakedNormals;
            }
            else
            {
                bakedMesh.RecalculateNormals();
            }

            var sourceTangents = sourceMesh.tangents;
            if (sourceTangents != null && sourceTangents.Length == vertexCount)
            {
                var bakedTangents = new Vector4[vertexCount];
                for (int i = 0; i < vertexCount; i++)
                {
                    var tangent = new Vector3(sourceTangents[i].x, sourceTangents[i].y, sourceTangents[i].z);
                    tangent = turns[i] * SkinDirection(tangent, weights[i], meshLocalToRendererLocal, true);
                    bakedTangents[i] = new Vector4(tangent.x, tangent.y, tangent.z, sourceTangents[i].w);
                }
                bakedMesh.tangents = bakedTangents;
            }

            BakeBlendShapesIntoCurrentPose(sourceMesh, bakedMesh, weights, meshLocalToRendererLocal, normalLocalToRendererLocal);

            var currentBindposes = new Matrix4x4[bones.Length];
            var rendererLocalToWorld = renderer.transform.localToWorldMatrix;
            for (int i = 0; i < bones.Length; i++)
                currentBindposes[i] = bones[i] != null
                    ? bones[i].worldToLocalMatrix * rendererLocalToWorld
                    : Matrix4x4.identity;

            bakedMesh.bindposes = currentBindposes;
            bakedMesh.boneWeights = weights;
            bakedMesh.RecalculateBounds();
            renderer.sharedMesh = bakedMesh;
            report?.Info("asset-scene-pose-default",
                $"Baked the current scene pose of '{renderer.name}' into a temporary mesh rest pose.");
            return true;
        }

        // Bones brought to another body's joints move apart as well as turn, and the fabric between them slopes with that, which
        // skinned normals know nothing of: what turns each one from where skinning puts it to where the surface went, or the
        // fabric over a widened shoulder is lit as if it faced the way it did before.
        private static Quaternion[] SurfaceTurns(Mesh mesh, Vector3[] before, Vector3[] after, BoneWeight[] weights, Matrix4x4[] normalMatrices)
        {
            var groups = new Dictionary<Vector3, int>(before.Length);
            var groupOfVertex = new int[before.Length];
            for (int i = 0; i < before.Length; i++)
                if (!groups.TryGetValue(before[i], out groupOfVertex[i])) groups[before[i]] = groupOfVertex[i] = groups.Count;
            var triangles = MeshSnapshot.GetAllTriangles(mesh);
            var was = ReFitEngine.WeldedNormals(before, triangles, groupOfVertex, groups.Count);
            var now = ReFitEngine.WeldedNormals(after, triangles, groupOfVertex, groups.Count);
            return was.Select((normal, i) => Quaternion.FromToRotation(SkinDirection(normal, weights[i], normalMatrices, true), now[i])).ToArray();
        }

        private static void BakeBlendShapesIntoCurrentPose(
            Mesh sourceMesh,
            Mesh bakedMesh,
            BoneWeight[] weights,
            Matrix4x4[] meshLocalToRendererLocal,
            Matrix4x4[] normalLocalToRendererLocal)
        {
            int vertexCount = sourceMesh.vertexCount;
            int shapeCount = sourceMesh.blendShapeCount;
            if (shapeCount == 0)
            {
                return;
            }

            bakedMesh.ClearBlendShapes();
            var sourceDeltaVertices = new Vector3[vertexCount];
            var sourceDeltaNormals = new Vector3[vertexCount];
            var sourceDeltaTangents = new Vector3[vertexCount];
            var bakedDeltaVertices = new Vector3[vertexCount];
            var bakedDeltaNormals = new Vector3[vertexCount];
            var bakedDeltaTangents = new Vector3[vertexCount];

            for (int s = 0; s < shapeCount; s++)
            {
                string shapeName = sourceMesh.GetBlendShapeName(s);
                int frameCount = sourceMesh.GetBlendShapeFrameCount(s);
                for (int f = 0; f < frameCount; f++)
                {
                    System.Array.Clear(sourceDeltaVertices, 0, sourceDeltaVertices.Length);
                    System.Array.Clear(sourceDeltaNormals, 0, sourceDeltaNormals.Length);
                    System.Array.Clear(sourceDeltaTangents, 0, sourceDeltaTangents.Length);
                    sourceMesh.GetBlendShapeFrameVertices(s, f, sourceDeltaVertices, sourceDeltaNormals, sourceDeltaTangents);

                    for (int i = 0; i < vertexCount; i++)
                    {
                        bakedDeltaVertices[i] = SkinDirection(sourceDeltaVertices[i], weights[i], meshLocalToRendererLocal, false);
                        bakedDeltaNormals[i] = SkinDirection(sourceDeltaNormals[i], weights[i], normalLocalToRendererLocal, false);
                        bakedDeltaTangents[i] = SkinDirection(sourceDeltaTangents[i], weights[i], meshLocalToRendererLocal, false);
                    }

                    bakedMesh.AddBlendShapeFrame(
                        shapeName,
                        sourceMesh.GetBlendShapeFrameWeight(s, f),
                        bakedDeltaVertices,
                        bakedDeltaNormals,
                        bakedDeltaTangents);
                }
            }
        }

        private static Vector3 SkinPoint(Vector3 point, BoneWeight weight, Matrix4x4[] matrices)
        {
            Vector3 result = Vector3.zero;
            float total = 0f;
            AccumulatePoint(ref result, ref total, point, weight.boneIndex0, weight.weight0, matrices);
            AccumulatePoint(ref result, ref total, point, weight.boneIndex1, weight.weight1, matrices);
            AccumulatePoint(ref result, ref total, point, weight.boneIndex2, weight.weight2, matrices);
            AccumulatePoint(ref result, ref total, point, weight.boneIndex3, weight.weight3, matrices);
            if (total <= 1e-6f) return point;
            return Mathf.Abs(total - 1f) > 1e-4f ? result / total : result;
        }

        private static Vector3 SkinDirection(Vector3 direction, BoneWeight weight, Matrix4x4[] matrices, bool normalize)
        {
            // Most of a blendshape's deltas.
            if (direction.x == 0f && direction.y == 0f && direction.z == 0f) return Vector3.zero;
            Vector3 result = Vector3.zero;
            float total = 0f;
            AccumulateDirection(ref result, ref total, direction, weight.boneIndex0, weight.weight0, matrices);
            AccumulateDirection(ref result, ref total, direction, weight.boneIndex1, weight.weight1, matrices);
            AccumulateDirection(ref result, ref total, direction, weight.boneIndex2, weight.weight2, matrices);
            AccumulateDirection(ref result, ref total, direction, weight.boneIndex3, weight.weight3, matrices);
            if (total <= 1e-6f) result = direction;
            else if (Mathf.Abs(total - 1f) > 1e-4f) result /= total;
            return normalize && result.sqrMagnitude > 1e-12f ? result.normalized : result;
        }

        private static void AccumulatePoint(ref Vector3 result, ref float total, Vector3 point, int index, float weight, Matrix4x4[] matrices)
        {
            if (weight <= 0f || index < 0 || index >= matrices.Length) return;
            result += matrices[index].MultiplyPoint3x4(point) * weight;
            total += weight;
        }

        private static void AccumulateDirection(ref Vector3 result, ref float total, Vector3 direction, int index, float weight, Matrix4x4[] matrices)
        {
            if (weight <= 0f || index < 0 || index >= matrices.Length) return;
            result += matrices[index].MultiplyVector(direction) * weight;
            total += weight;
        }

        private static void MarkTargetNestedAssetCopy(ReFitRequest request, NormalizedStage stage,
            Transform realAssetRoot, ReFitReport report)
        {
            if (request?.targetAvatar == null || stage?.targetRoot == null || realAssetRoot == null)
                return;
            if (!realAssetRoot.IsChildOf(request.targetAvatar.transform))
                return;

            var path = ReFitUtility.IndexPath(realAssetRoot, request.targetAvatar.transform);
            var targetCopy = ReFitUtility.ResolvePath(stage.targetRoot.transform, path);
            if (targetCopy == null || targetCopy == stage.targetRoot.transform)
                return;

            stage.wornAssetCopy = targetCopy;
            report.Info("target-asset-copy-excluded",
                $"Keeping the clothing's copy '{realAssetRoot.name}' in the staged target for stable paths, but excluding it from target skeleton/body indexing.");
        }

        /// <summary>Smallest ancestor of the renderer containing the renderer, its bones and root bone (the "asset root").</summary>
        public static Transform FindCommonRoot(SkinnedMeshRenderer smr)
        {
            var t = smr.transform;
            while (t.parent != null && !ContainsAllBones(t, smr)) t = t.parent;
            return t;
        }

        /// <summary>
        /// Root of the asset object hierarchy, not necessarily the root containing its current skin bones.
        /// Re-fitted assets may already reference target-avatar bones, so using skin bones for root discovery can
        /// accidentally promote the asset root to the whole avatar. Never an object that also holds one of <paramref name="bodies"/>:
        /// clothing dropped inside the avatar's Body, or beside it in one folder, is still only the clothing.
        /// </summary>
        public static Transform FindAssetObjectRoot(SkinnedMeshRenderer smr, GameObject sourceAvatar, GameObject targetAvatar, params SkinnedMeshRenderer[] bodies)
        {
            if (smr == null) return null;
            var t = smr.transform;

            var sourceRoot = sourceAvatar != null ? sourceAvatar.transform : null;
            var targetRoot = targetAvatar != null ? targetAvatar.transform : null;
            var boundary = targetRoot != null && t.IsChildOf(targetRoot) ? targetRoot :
                sourceRoot != null && t.IsChildOf(sourceRoot) ? sourceRoot : null;

            if (boundary != null)
            {
                while (t.parent != null && t.parent != boundary && !bodies.Any(body => body != null && body.transform.IsChildOf(t.parent) && !body.transform.IsChildOf(t)))
                    t = t.parent;
                return t;
            }

            return FindCommonRoot(smr);
        }

        /// <summary>The object of the request's clothing, its avatars' bodies left out of it.</summary>
        public static Transform FindAssetObjectRoot(ReFitRequest request) =>
            FindAssetObjectRoot(request.assetRenderer, request.sourceAvatar, request.targetAvatar, request.targetBodyRenderer, request.sourceBodyRenderer);

        /// <summary>True when the renderer, its root bone and every skin bone are inside <paramref name="candidate"/>.</summary>
        public static bool ContainsAllBones(Transform candidate, SkinnedMeshRenderer smr)
        {
            if (!smr.transform.IsChildOf(candidate)) return false;
            if (smr.rootBone != null && !smr.rootBone.IsChildOf(candidate)) return false;
            var bones = smr.bones;
            if (bones != null)
            {
                foreach (var b in bones)
                    if (b != null && !b.IsChildOf(candidate)) return false;
            }
            return true;
        }

        private static void RebindExternalBones(ReFitRequest request, NormalizedStage stage, Transform realAssetRoot,
            Transform assetCloneRoot, ReFitReport report)
        {
            if (request?.assetRenderer == null || stage?.assetRenderer == null) return;
            var originalBones = request.assetRenderer.bones;
            if (originalBones == null || originalBones.Length == 0) return;

            var rebound = new Transform[originalBones.Length];
            int mapped = 0;
            for (int i = 0; i < originalBones.Length; i++)
            {
                rebound[i] = ResolveEquivalent(originalBones[i], request, stage, realAssetRoot, assetCloneRoot);
                if (rebound[i] != null) mapped++;
            }
            stage.assetRenderer.bones = rebound;
            stage.assetRenderer.rootBone = ResolveEquivalent(request.assetRenderer.rootBone, request, stage, realAssetRoot, assetCloneRoot);
            if (mapped > 0)
                report.Info("asset-bones-rebound", $"Resolved {mapped}/{originalBones.Length} staged asset bones onto cloned asset/avatar hierarchies.");
        }

        private static Transform ResolveEquivalent(Transform original, ReFitRequest request, NormalizedStage stage,
            Transform realAssetRoot, Transform assetCloneRoot)
        {
            if (original == null) return null;
            if (realAssetRoot != null && original.IsChildOf(realAssetRoot))
            {
                var path = ReFitUtility.IndexPath(original, realAssetRoot);
                return ReFitUtility.ResolvePath(assetCloneRoot, path);
            }
            if (request.targetAvatar != null && original.IsChildOf(request.targetAvatar.transform))
            {
                var path = ReFitUtility.IndexPath(original, request.targetAvatar.transform);
                return ReFitUtility.ResolvePath(stage.targetRoot.transform, path);
            }
            if (request.sourceAvatar != null && original.IsChildOf(request.sourceAvatar.transform))
            {
                var path = ReFitUtility.IndexPath(original, request.sourceAvatar.transform);
                return ReFitUtility.ResolvePath(stage.sourceRoot.transform, path);
            }
            // A bone of neither: a stand-in where it is, for the stage may be scaled.
            var standIn = new GameObject(original.name) { hideFlags = HideFlags.HideAndDontSave }.transform;
            standIn.SetPositionAndRotation(original.position, original.rotation);
            standIn.localScale = original.lossyScale;
            standIn.SetParent(stage.stagingRoot.transform, true);
            return standIn;
        }

        /// <summary>
        /// Picks an avatar's main body renderer: explicit override (resolved into the clone), else a renderer named
        /// "Body", else the skinned renderer with the most vertices (excluding the asset itself).
        /// </summary>
        private static SkinnedMeshRenderer ResolveBodyRenderer(GameObject cloneRoot, SkinnedMeshRenderer overrideRenderer,
            GameObject realRoot, SkinnedMeshRenderer stagedAsset, ReFitReport report, string label, Transform excludedRoot)
        {
            if (cloneRoot == null) return null;

            if (overrideRenderer != null && realRoot != null && overrideRenderer.transform.IsChildOf(realRoot.transform))
            {
                var path = ReFitUtility.IndexPath(overrideRenderer.transform, realRoot.transform);
                var t = ReFitUtility.ResolvePath(cloneRoot.transform, path);
                var smr = t != null ? t.GetComponent<SkinnedMeshRenderer>() : null;
                if (smr != null && !IsExcluded(smr.transform, excludedRoot)) return smr;
                report.Warn("body-override-failed", $"Could not resolve the {label} body override in the staged clone; auto-detecting instead.");
            }

            SkinnedMeshRenderer best = null;
            int bestVerts = -1;
            foreach (var smr in cloneRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr == stagedAsset || smr.sharedMesh == null) continue;
                if (IsExcluded(smr.transform, excludedRoot)) continue;
                if (string.Equals(smr.name, "Body", StringComparison.OrdinalIgnoreCase)) return smr;
                if (smr.sharedMesh.vertexCount > bestVerts) { bestVerts = smr.sharedMesh.vertexCount; best = smr; }
            }
            if (best == null)
                report.Error("no-body-renderer", $"No skinned body renderer found on the {label} avatar.");
            else
                report.Info("body-autodetect", $"Using '{best.name}' as the {label} body renderer.");
            return best;
        }

        private static bool IsExcluded(Transform transform, Transform excludedRoot)
        {
            return transform != null && excludedRoot != null && transform.IsChildOf(excludedRoot);
        }

        // ------------------------------------------------------------------
        // Scale & alignment
        // ------------------------------------------------------------------

        /// <summary>
        /// The size every body is fitted at: from hips to head and down a leg to the foot. A body without these bones may be a piece of
        /// one (a head, hands): it keeps its size unless it is taller than a person. The lengths of the fit (how far skin is looked for, the room kept over it, the reach of a push) are those of such
        /// a body, so avatars of any size are fitted alike.
        /// </summary>
        internal const float PersonLength = 1.5f, PersonHeight = 2.1f;

        private static void ScaleToPerson(NormalizedStage stage, ReFitReport report)
        {
            var map = stage.targetHumanMap;
            float length = MeasureTorso(map) + MeasureLeg(map), person = PersonLength;
            if (!(length > .01f))
            {
                length = Mathf.Max(PersonHeight, BakedWorldBounds(stage.targetBody)?.size.y ?? 0f);
                person = PersonHeight;
            }
            stage.size = report.size = person / length;
            stage.stagingRoot.transform.localScale = Vector3.one * stage.size;
            report.Info("fit-size", $"Fitted at x{stage.size:0.###} of the target's size, that of a person.");
        }

        private static void ScaleAndAlign(NormalizedStage stage, ReFitReport report)
        {
            if (LinedUpWithSource(stage))
            {
                report.Info("scale-lined-up", "The clothing is lined up with the source's skeleton as it stands: the source keeps its size and place.");
                return;
            }
            var sourceBounds = BakedWorldBounds(stage.sourceBody);
            var targetBounds = BakedWorldBounds(stage.targetBody);
            var measure = SelectScaleMeasure(stage, sourceBounds, targetBounds, report);

            if (measure.valid)
            {
                stage.appliedScale = measure.target / measure.source;
                if (Mathf.Abs(stage.appliedScale - 1f) > 1e-3f)
                {
                    stage.sourceRoot.transform.localScale *= stage.appliedScale;
                    // Only scale the asset with the source when the asset belongs to the source's space.
                    // A target-space asset (already fitting the target) keeps its own scale.
                    if (stage.assetStageRoot != null && !stage.assetInTargetSpace)
                        stage.assetStageRoot.localScale *= stage.appliedScale;
                    report.Info("scale-matched",
                        $"Scaled the source side by x{stage.appliedScale:0.###} to match the target size (measured from {measure.label}).");
                }
            }
            else
            {
                report.Warn("scale-unmeasured", "Could not measure either avatar; skipping scale matching.");
            }

            // 2) Alignment: align the source side by avatar root/pivot, not by body-surface center. The surface
            // center can be an intentional shape difference that the primary refit must preserve.
            var rootOffset = stage.targetRoot.transform.position - stage.sourceRoot.transform.position;
            if (rootOffset.sqrMagnitude > 1e-12f)
            {
                stage.sourceRoot.transform.position += rootOffset;
                if (stage.assetStageRoot != null && !stage.assetInTargetSpace)
                    stage.assetStageRoot.position += rootOffset;
            }
        }

        // The bones the clothing's mesh is weighted to stand on the source's bones of their name within this distance on average,
        // over at least this many bones: it was lined up with the source as the source stands. (Its other bones, a face rig
        // the outfit carries along, may follow the avatar's head.)
        private const float LinedUpDistance = .01f;
        private const int LinedUpBones = 4;

        /// <summary>
        /// Clothing in the target's space lined up with the source's skeleton as it stands (My Avatar puts clothing on the
        /// original base's armature over the avatar). Scaled to the target's size, measured by bounds that a custom base's ears
        /// and feathers enlarge, the source would no longer be where the clothing was lined up with it, and the fit would carry
        /// the difference onto the target: the FishingOutfit on the Ultirex rose 6 cm (the source scaled by 0.965).
        /// </summary>
        private static bool LinedUpWithSource(NormalizedStage stage)
        {
            var renderer = stage.assetRenderer;
            if (!stage.assetInTargetSpace || renderer == null || renderer.bones == null || renderer.sharedMesh == null) return false;
            var all = renderer.bones;
            var weighted = new bool[all.Length];
            foreach (var w in renderer.sharedMesh.boneWeights)
            {
                if (w.weight0 > 0f && w.boneIndex0 < weighted.Length) weighted[w.boneIndex0] = true;
                if (w.weight1 > 0f && w.boneIndex1 < weighted.Length) weighted[w.boneIndex1] = true;
                if (w.weight2 > 0f && w.boneIndex2 < weighted.Length) weighted[w.boneIndex2] = true;
                if (w.weight3 > 0f && w.boneIndex3 < weighted.Length) weighted[w.boneIndex3] = true;
            }
            var bones = new List<Transform>();
            for (int b = 0; b < all.Length; b++) if (all[b] != null && weighted[b]) bones.Add(all[b]);
            int count = 0;
            float total = 0f;
            foreach (var pair in HumanoidBoneMapper.MatchBonesByName(bones, stage.sourceRoot.transform))
            {
                if (pair.Value == null) continue;
                total += (pair.Key.position - pair.Value.position).magnitude;
                count++;
            }
            return count >= LinedUpBones && total / count <= LinedUpDistance;
        }

        private static ScaleMeasure SelectScaleMeasure(
            NormalizedStage stage,
            Bounds? sourceBounds,
            Bounds? targetBounds,
            ReFitReport report)
        {
            var bounds = MakeScaleMeasure(
                sourceBounds.HasValue ? sourceBounds.Value.size.y : -1f,
                targetBounds.HasValue ? targetBounds.Value.size.y : -1f,
                "body mesh bounds");
            var torso = MakeScaleMeasure(
                MeasureTorso(stage.sourceHumanMap),
                MeasureTorso(stage.targetHumanMap),
                "hips/head landmarks");
            var armspan = MakeScaleMeasure(
                MeasureArmspan(stage.sourceHumanMap),
                MeasureArmspan(stage.targetHumanMap),
                "hand-span landmarks");

            if (bounds.valid)
            {
                WarnAboutRejectedScaleOutlier(bounds, torso, report);
                WarnAboutRejectedScaleOutlier(bounds, armspan, report);
                return bounds;
            }

            if (torso.valid)
            {
                WarnAboutRejectedScaleOutlier(torso, armspan, report);
                return torso;
            }

            if (armspan.valid)
            {
                report.Warn("scale-armspan-authored-pose",
                    "Using hand-span scale as a last resort in the authored pose. " +
                    "This can be wrong when one rig is in A-pose and the other is in T-pose.");
                return armspan;
            }

            return new ScaleMeasure();
        }

        private static ScaleMeasure MakeScaleMeasure(float source, float target, string label)
        {
            return new ScaleMeasure
            {
                valid = source > 1e-5f && target > 1e-5f,
                source = source,
                target = target,
                label = label
            };
        }

        private static void WarnAboutRejectedScaleOutlier(ScaleMeasure selected, ScaleMeasure rejected, ReFitReport report)
        {
            if (!selected.valid || !rejected.valid) return;

            float selectedScale = selected.target / selected.source;
            float rejectedScale = rejected.target / rejected.source;
            float disagreement = Mathf.Abs((rejectedScale / Mathf.Max(selectedScale, 1e-5f)) - 1f);
            if (disagreement <= 0.15f) return;

            report.Info("scale-outlier-ignored",
                $"Ignoring {rejected.label} scale x{rejectedScale:0.###} because {selected.label} scale x{selectedScale:0.###} is the active surface reference.");
        }

        private static float MeasureTorso(Dictionary<HumanBodyBones, Transform> map)
        {
            if (TryGet(map, HumanBodyBones.Hips, out var hips) && TryGet(map, HumanBodyBones.Head, out var head))
                return Vector3.Distance(hips.position, head.position);
            return float.NaN;
        }

        private static float MeasureLeg(Dictionary<HumanBodyBones, Transform> map)
        {
            if (TryGet(map, HumanBodyBones.LeftUpperLeg, out var hip) && TryGet(map, HumanBodyBones.LeftLowerLeg, out var knee) && TryGet(map, HumanBodyBones.LeftFoot, out var foot))
                return Vector3.Distance(hip.position, knee.position) + Vector3.Distance(knee.position, foot.position);
            return float.NaN;
        }

        private static float MeasureArmspan(Dictionary<HumanBodyBones, Transform> map)
        {
            if (TryGet(map, HumanBodyBones.LeftHand, out var lh) && TryGet(map, HumanBodyBones.RightHand, out var rh))
                return Vector3.Distance(lh.position, rh.position);
            return -1f;
        }

        private struct ScaleMeasure
        {
            public bool valid;
            public float source;
            public float target;
            public string label;
        }

        /// <summary>World-space AABB of a skinned renderer in its current pose, baked deterministically.</summary>
        private static Bounds? BakedWorldBounds(SkinnedMeshRenderer smr)
        {
            if (smr == null || smr.sharedMesh == null) return null;
            // Positions only: the bounds read nothing else of a capture.
            var verts = MeshSnapshot.SkinnedPositions(smr, ZeroBlendShapeOverrides(smr));
            if (verts == null || verts.Length == 0) return null;

            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            for (int i = 0; i < verts.Length; i++)
            {
                min = Vector3.Min(min, verts[i]);
                max = Vector3.Max(max, verts[i]);
            }

            var b = new Bounds();
            b.SetMinMax(min, max);
            return b;
        }

        private static Dictionary<int, float> ZeroBlendShapeOverrides(SkinnedMeshRenderer smr)
        {
            var mesh = smr != null ? smr.sharedMesh : null;
            if (mesh == null || mesh.blendShapeCount == 0)
                return null;

            var overrides = new Dictionary<int, float>(mesh.blendShapeCount);
            for (int i = 0; i < mesh.blendShapeCount; i++)
                overrides[i] = 0f;
            return overrides;
        }

        private static bool TryGet(Dictionary<HumanBodyBones, Transform> map, HumanBodyBones b, out Transform t)
        {
            t = null;
            return map != null && map.TryGetValue(b, out t) && t != null;
        }

        // ------------------------------------------------------------------
        // Asset posing
        // ------------------------------------------------------------------

        private static void PoseAsset(NormalizedStage stage, ReFitReport report)
        {
            if (stage.assetOnSourceAvatar || stage.assetRenderer == null) return; // shares the source armature, already posed

            var assetTransforms = stage.assetStageRoot != null
                ? stage.assetStageRoot.GetComponentsInChildren<Transform>(true)
                : Array.Empty<Transform>();
            // The asset's own copy inside the staged target is not the source skeleton.
            stage.assetBoneToSource = HumanoidBoneMapper.MatchBonesByName(assetTransforms, stage.sourceRoot.transform,
                stage.sourceIsTarget ? stage.wornAssetCopy : null);

            if (stage.assetInTargetSpace)
            {
                // The asset already sits in the target's space; the source body has been scaled/aligned to that
                // same space, so they overlap. Keep the current transforms, but still build the source-bone map
                // above so region filtering and weight projection can classify the clothing vertices.
                report.Info("asset-target-space",
                    $"The asset already fits the target; binding it in place after matching {CountMappedSkinBones(stage)}/{CountSkinBones(stage)} skinned bone(s) to the source.");
                return;
            }

            var originalPositions = new Vector3[assetTransforms.Length];
            var originalRotations = new Quaternion[assetTransforms.Length];
            for (int i = 0; i < assetTransforms.Length; i++)
            {
                originalPositions[i] = assetTransforms[i].localPosition;
                originalRotations[i] = assetTransforms[i].localRotation;
            }
            var beforePose = MeshSnapshot.SkinnedPositions(stage.assetRenderer, ZeroBlendShapeOverrides(stage.assetRenderer));

            // Apply parent-first so children read already-updated parents.
            int applied = 0;
            foreach (var t in assetTransforms) // GetComponentsInChildren is depth-first, parents before children
            {
                if (t == stage.assetStageRoot) continue;
                if (stage.assetBoneToSource.TryGetValue(t, out var src) && src != null)
                {
                    t.position = src.position;
                    t.rotation = src.rotation;
                    applied++;
                }
            }

            // How much of the actual skinning skeleton did we match?
            var bones = stage.assetRenderer.bones;
            int boneCount = 0, boneMatched = 0;
            if (bones != null)
            {
                foreach (var b in bones)
                {
                    if (b == null) continue;
                    boneCount++;
                    if (stage.assetBoneToSource.TryGetValue(b, out var m) && m != null) boneMatched++;
                }
            }

            if (boneCount > 0 && boneMatched == 0)
            {
                report.Warn("armature-match-none",
                    "No asset bone matched the source avatar's skeleton by name. The asset is assumed to already overlap the source body in world space.");
            }
            else if (boneCount > 0 && boneMatched < boneCount / 2)
            {
                report.Warn("armature-match-weak",
                    $"Only {boneMatched}/{boneCount} asset bones matched the source skeleton by name. The fit may be unreliable.");
            }
            else if (applied > 0)
            {
                report.Info("armature-matched", $"Evaluated the source-joint pose ({boneMatched}/{boneCount} skinned bones matched).");
            }

            if (applied > 0)
            {
                stage.sourceSurface = MeshSnapshot.Capture(stage.sourceBody, false,
                    ReFitWornShapes.Overrides(stage.sourceBody, stage.wornBodyShapes), report);
                // The engine reads this body (and its hierarchy) again, as do the next refits from the same source.
                ReFitBodyCache.Attach(stage.sourceSurface);
                var sourceIndex = stage.sourceSurface.Index();
                var afterPose = MeshSnapshot.SkinnedPositions(stage.assetRenderer, ZeroBlendShapeOverrides(stage.assetRenderer));
                var before = MeasurePoseSurfaceDistance(beforePose, sourceIndex);
                var after = MeasurePoseSurfaceDistance(afterPose, sourceIndex);
                // Joint locations are not mesh correspondences. An inserted garment joint can make
                // snapping named joints fold an already fitted surface. Preserve the scene pose when
                // both average and upper-tail clearance get worse by more than numerical noise.
                if (after.x > before.x + 0.001f && after.y > before.y + 0.001f)
                {
                    for (int i = 0; i < assetTransforms.Length; i++)
                    {
                        assetTransforms[i].localPosition = originalPositions[i];
                        assetTransforms[i].localRotation = originalRotations[i];
                    }
                    applied = 0;
                    report.Info("source-pose-preserved", $"Kept the asset's scene pose: source-joint snapping worsened mean/P95 surface distance from {report.Metres(before.x):F4}/{report.Metres(before.y):F4}m to {report.Metres(after.x):F4}/{report.Metres(after.y):F4}m.");
                }
                else stage.assetReposed = MeanDistance(beforePose, afterPose) > ReposedBy;
            }
        }

        /// <summary>The average motion (metres) above which the source's pose moved the asset to another place.</summary>
        internal const float ReposedBy = .03f;

        private static float MeanDistance(Vector3[] a, Vector3[] b)
        {
            double sum = 0;
            for (int i = 0; i < a.Length; i++) sum += (a[i] - b[i]).magnitude;
            return a.Length > 0 ? (float)(sum / a.Length) : 0f;
        }

        private static int CountSkinBones(NormalizedStage stage)
        {
            int count = 0;
            var bones = stage?.assetRenderer != null ? stage.assetRenderer.bones : null;
            if (bones == null) return 0;
            foreach (var bone in bones)
                if (bone != null)
                    count++;
            return count;
        }

        private static Vector2 MeasurePoseSurfaceDistance(Vector3[] positions, MeshBvh source)
        {
            int count = Mathf.Min(positions.Length, 512);
            if (count == 0) return Vector2.zero;
            var distances = new float[count];
            double sum = 0;
            for (int i = 0; i < count; i++)
            {
                int vertex = (int)((long)i * positions.Length / count);
                distances[i] = source.ClosestPoint(positions[vertex], float.MaxValue).Distance;
                sum += distances[i];
            }
            Array.Sort(distances);
            return new Vector2((float)(sum / count), distances[Mathf.Min(count - 1, (int)(count * 0.95f))]);
        }

        private static int CountMappedSkinBones(NormalizedStage stage)
        {
            int count = 0;
            var bones = stage?.assetRenderer != null ? stage.assetRenderer.bones : null;
            if (bones == null || stage.assetBoneToSource == null) return 0;
            foreach (var bone in bones)
            {
                if (bone == null) continue;
                if (stage.assetBoneToSource.TryGetValue(bone, out var source) && source != null)
                    count++;
            }
            return count;
        }
    }
}
