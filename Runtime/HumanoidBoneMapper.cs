using System.Collections.Generic;
using Orbiters.Toolkit.Armature;
using UnityEngine;

namespace Orbiters.ReFit
{
    /// <summary>Coarse body region used to reject implausible surface bindings (left leg vs right leg, etc.).</summary>
    public enum BodyRegion
    {
        Unknown = -1,
        Torso = 0,
        Head = 1,
        LeftArm = 2,
        RightArm = 3,
        LeftLeg = 4,
        RightLeg = 5
    }

    /// <summary>
    /// Maps avatar skeletons: humanoid bones via the Animator definition (with the Toolkit's name-based inference as
    /// fallback), bone name matching between hierarchies, and classification of bones into coarse body regions.
    /// </summary>
    public static class HumanoidBoneMapper
    {
        /// <summary>Returns the humanoid bone map of an avatar (HumanBodyBones -> Transform). Uses the Animator when available, otherwise a name-based fallback.</summary>
        public static Dictionary<HumanBodyBones, Transform> GetHumanoidMap(GameObject avatarRoot, ReFitReport report,
            Transform excludedRoot = null)
        {
            var map = new Dictionary<HumanBodyBones, Transform>();
            if (avatarRoot == null) return map;

            var animator = FindHumanoidAnimator(avatarRoot, excludedRoot);
            if (animator != null)
            {
                for (var b = HumanBodyBones.Hips; b < HumanBodyBones.LastBone; b++)
                {
                    Transform t = null;
                    try { t = animator.GetBoneTransform(b); } catch { }
                    if (t != null && !IsExcluded(t, excludedRoot)) map[b] = t;
                }
                if (map.Count > 0) return map;
            }

            report?.Warn("no-humanoid-rig",
                $"'{avatarRoot.name}' has no humanoid Animator avatar. Falling back to bone-name matching; results may be less reliable.");
            return BuildHumanoidBoneIndex(avatarRoot.transform, null, excludedRoot);
        }

        /// <summary>Finds the humanoid Animator of an avatar root, if any (none under <paramref name="excludedRoot"/>).</summary>
        public static Animator FindHumanoidAnimator(GameObject avatarRoot, Transform excludedRoot = null)
        {
            if (avatarRoot == null) return null;
            foreach (var animator in avatarRoot.GetComponentsInChildren<Animator>(true))
            {
                if (animator.avatar != null && animator.avatar.isValid && animator.avatar.isHuman && !IsExcluded(animator.transform, excludedRoot))
                    return animator;
            }
            return null;
        }

        /// <summary>
        /// Builds a normalized-name (<see cref="BoneNames.Normalize"/>) -> Transform index of the skeleton transforms
        /// under <paramref name="root"/> (<see cref="SkeletonTransforms"/>). Of several bones of one name, the humanoid one stands
        /// for it, else the first.
        /// Equivalent humanoid names ("Left arm", "upper_arm.L") are resolved through <see cref="BuildHumanoidBoneIndex"/>.
        /// </summary>
        public static Dictionary<string, Transform> BuildNameIndex(Transform root, Transform excludedRoot = null)
        {
            var index = new Dictionary<string, Transform>();
            if (root == null) return index;
            var animator = FindHumanoidAnimator(root.gameObject, excludedRoot);
            for (var bone = HumanBodyBones.Hips; animator != null && bone < HumanBodyBones.LastBone; bone++) Add(animator.GetBoneTransform(bone));
            foreach (var t in SkeletonTransforms(root, excludedRoot)) Add(t);
            return index;

            void Add(Transform t)
            {
                if (t == null || IsExcluded(t, excludedRoot)) return;
                var key = BoneNames.Normalize(t.name);
                if (key.Length > 0 && !index.ContainsKey(key)) index[key] = t;
            }
        }

        /// <summary>Builds a humanoid-bone -> Transform index from <paramref name="seed"/> (Animator data) first, then from bone names (<see cref="BoneNames.TryInferHumanoid"/>, first in hierarchy order).</summary>
        public static Dictionary<HumanBodyBones, Transform> BuildHumanoidBoneIndex(Transform root,
            Dictionary<HumanBodyBones, Transform> seed = null, Transform excludedRoot = null)
        {
            var index = new Dictionary<HumanBodyBones, Transform>();
            if (seed != null)
            {
                foreach (var kv in seed)
                    if (kv.Value != null && !IsExcluded(kv.Value, excludedRoot) && !index.ContainsKey(kv.Key)) index[kv.Key] = kv.Value;
            }

            if (root == null) return index;
            foreach (var t in SkeletonTransforms(root, excludedRoot))
            {
                if (IsExcluded(t, excludedRoot)) continue;
                if (BoneNames.TryInferHumanoid(t.name, out var bone) && !index.ContainsKey(bone))
                    index[bone] = t;
            }
            return index;
        }

        /// <summary>Finds a target transform for a humanoid bone, falling back to closely related bones when absent.</summary>
        public static bool TryGetHumanoidEquivalent(Dictionary<HumanBodyBones, Transform> index,
            HumanBodyBones bone, out Transform transform)
        {
            transform = null;
            if (index == null || bone == HumanBodyBones.LastBone) return false;
            if (index.TryGetValue(bone, out transform) && transform != null) return true;

            foreach (var fallback in RelatedBones(bone))
                if (index.TryGetValue(fallback, out transform) && transform != null)
                    return true;

            transform = null;
            return false;
        }

        /// <summary>
        /// Matches the bones of <paramref name="bones"/> into the hierarchy below <paramref name="otherRoot"/> by normalized name.
        /// Unmatched bones map to null.
        /// </summary>
        public static Dictionary<Transform, Transform> MatchBonesByName(IEnumerable<Transform> bones, Transform otherRoot,
            Transform excludedRoot = null)
        {
            var index = BuildNameIndex(otherRoot, excludedRoot);
            var humanIndex = BuildHumanoidBoneIndex(otherRoot, null, excludedRoot);
            var result = new Dictionary<Transform, Transform>();
            foreach (var bone in bones)
            {
                if (bone == null || result.ContainsKey(bone)) continue;
                if (!index.TryGetValue(BoneNames.Normalize(bone.name), out var match) &&
                    BoneNames.TryInferHumanoid(bone.name, out var human) &&
                    TryGetHumanoidEquivalent(humanIndex, human, out var humanMatch))
                    match = humanMatch;
                result[bone] = match;
            }
            return result;
        }

        /// <summary>
        /// Classifies every transform under <paramref name="avatarRoot"/> into a <see cref="BodyRegion"/>:
        /// a bone inherits the region of its nearest humanoid ancestor.
        /// </summary>
        /// <param name="shouldersInTorso">The shoulders (clavicles) and what hangs from them belong to the torso, the arms start at
        /// the upper arms: where a sleeve begins.</param>
        public static Dictionary<Transform, BodyRegion> ClassifyBones(GameObject avatarRoot, Dictionary<HumanBodyBones, Transform> humanMap,
            bool shouldersInTorso = false)
        {
            var regions = new Dictionary<Transform, BodyRegion>();
            if (avatarRoot == null) return regions;

            var humanRegionOf = new Dictionary<Transform, BodyRegion>();
            foreach (var kv in humanMap)
            {
                if (kv.Value == null) continue;
                // First (most specific) human bone wins if several map to one transform.
                if (!humanRegionOf.ContainsKey(kv.Value))
                    humanRegionOf[kv.Value] = shouldersInTorso && (kv.Key == HumanBodyBones.LeftShoulder || kv.Key == HumanBodyBones.RightShoulder)
                        ? BodyRegion.Torso : RegionOf(kv.Key);
            }

            foreach (var t in avatarRoot.GetComponentsInChildren<Transform>(true))
            {
                var cur = t;
                var region = BodyRegion.Unknown;
                while (cur != null)
                {
                    if (humanRegionOf.TryGetValue(cur, out var r)) { region = r; break; }
                    if (cur == avatarRoot.transform) break;
                    cur = cur.parent;
                }
                regions[t] = region;
            }
            return regions;
        }

        /// <summary>Coarse region of a humanoid bone.</summary>
        public static BodyRegion RegionOf(HumanBodyBones bone)
        {
            var name = bone.ToString();
            bool left = name.StartsWith("Left");
            bool right = name.StartsWith("Right");
            if (name.Contains("Eye") || name == "Head" || name == "Jaw") return BodyRegion.Head;
            if (name.Contains("Shoulder") || name.Contains("Arm") || name.Contains("Hand") ||
                name.Contains("Thumb") || name.Contains("Index") || name.Contains("Middle") ||
                name.Contains("Ring") || name.Contains("Little"))
                return left ? BodyRegion.LeftArm : right ? BodyRegion.RightArm : BodyRegion.Torso;
            if (name.Contains("Leg") || name.Contains("Foot") || name.Contains("Toes"))
                return left ? BodyRegion.LeftLeg : right ? BodyRegion.RightLeg : BodyRegion.Torso;
            return BodyRegion.Torso; // Hips, Spine, Chest, UpperChest, Neck
        }

        /// <summary>
        /// Whether a surface binding between two regions is plausible. Unknown is left permissive so weakly
        /// classified assets can still bind, but classified limbs must stay on their own body region.
        /// </summary>
        public static bool RegionsCompatible(BodyRegion a, BodyRegion b)
        {
            if (a == BodyRegion.Unknown || b == BodyRegion.Unknown) return true;
            if (a == b) return true;
            return false;
        }

        // ReFit policy: where a humanoid bone the clothing has is missing on the target, the bone it may stand in for.
        private static IEnumerable<HumanBodyBones> RelatedBones(HumanBodyBones bone)
        {
            switch (bone)
            {
                case HumanBodyBones.UpperChest:
                    break;
                case HumanBodyBones.Chest:
                    yield return HumanBodyBones.UpperChest;
                    yield return HumanBodyBones.Spine;
                    break;
                case HumanBodyBones.Neck:
                    yield return HumanBodyBones.Head;
                    yield return HumanBodyBones.UpperChest;
                    yield return HumanBodyBones.Chest;
                    break;
                case HumanBodyBones.LeftShoulder:
                    yield return HumanBodyBones.LeftUpperArm;
                    yield return HumanBodyBones.UpperChest;
                    yield return HumanBodyBones.Chest;
                    break;
                case HumanBodyBones.RightShoulder:
                    yield return HumanBodyBones.RightUpperArm;
                    yield return HumanBodyBones.UpperChest;
                    yield return HumanBodyBones.Chest;
                    break;
                case HumanBodyBones.LeftToes:
                    yield return HumanBodyBones.LeftFoot;
                    break;
                case HumanBodyBones.RightToes:
                    yield return HumanBodyBones.RightFoot;
                    break;
            }
        }

        /// <summary>
        /// The transforms under <paramref name="root"/>, in hierarchy order, that belong to a skeleton: the bones and root
        /// bones of its skinned meshes, their ancestors, and everything under a bone (end bones, PhysBone chains, props).
        /// An object beside the armature is no bone whatever its name: a tail mesh object "Tail1" is not an outfit's tail
        /// bone "Tail1". Nor are the bones of clothing worn beside it on an armature of its own, which are named like the avatar's.
        /// Every transform when no skinned mesh there has bones.
        /// </summary>
        public static List<Transform> SkeletonTransforms(Transform root, Transform excludedRoot = null)
        {
            var all = root.GetComponentsInChildren<Transform>(true);
            var bones = new HashSet<Transform>();
            foreach (var skinned in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (IsExcluded(skinned.transform, excludedRoot)) continue;
                if (skinned.rootBone != null) bones.Add(skinned.rootBone);
                var list = skinned.bones;
                if (list == null) continue;
                foreach (var bone in list)
                    if (bone != null) bones.Add(bone);
            }
            if (bones.Count == 0) return new List<Transform>(all);
            var ancestors = new HashSet<Transform>();
            foreach (var bone in bones)
                for (var parent = bone.parent; parent != null && ancestors.Add(parent); parent = parent.parent) { }
            var skeleton = new List<Transform>();
            foreach (var t in all)
            {
                bool inSkeleton = ancestors.Contains(t);
                for (var at = t; at != null && !inSkeleton; at = at.parent) inSkeleton = bones.Contains(at);
                if (inSkeleton) skeleton.Add(t);
            }
            // The humanoid bones each object right under the root holds. The avatar's own armature is the one its Animator is on;
            // without one on the root (a worn garment may have its own), the one that holds the most of a skeleton.
            var held = new Dictionary<Transform, HashSet<HumanBodyBones>>();
            foreach (var t in skeleton)
            {
                if (IsExcluded(t, excludedRoot) || !BoneNames.TryInferHumanoid(t.name, out var bone)) continue;
                if (!held.TryGetValue(Branch(t), out var its)) held[Branch(t)] = its = new HashSet<HumanBodyBones>();
                its.Add(bone);
            }
            var animator = FindHumanoidAnimator(root.gameObject, excludedRoot);
            var hips = animator != null ? animator.GetBoneTransform(HumanBodyBones.Hips) : null;
            Transform own = null;
            if (hips != null && hips.IsChildOf(root) && animator.transform == root) own = Branch(hips);
            else
                foreach (var branch in held)
                    if (branch.Value.Contains(HumanBodyBones.Hips) && (own == null || branch.Value.Count > held[own].Count)) own = branch.Key;
            if (own == null) return skeleton;
            var worn = new HashSet<Transform>(held.Keys);
            worn.Remove(own);
            worn.Remove(root);
            return worn.Count == 0 ? skeleton : skeleton.FindAll(t => !worn.Contains(Branch(t)));

            // The object right under the root that a bone is in.
            Transform Branch(Transform t)
            {
                while (t != root && t.parent != root) t = t.parent;
                return t;
            }
        }

        private static bool IsExcluded(Transform transform, Transform excludedRoot)
        {
            return transform != null && excludedRoot != null && transform.IsChildOf(excludedRoot);
        }
    }
}
