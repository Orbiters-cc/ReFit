using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Orbiters.ReFit
{
    // The fitted clothing over a wearer who bends.
    public partial class ReFitEngine
    {
        // The poses the fit is looked at in, degrees: thighs raised (forwards) and turned out, knees and elbows bent, upper arms
        // lowered and brought forwards; left, then right. All joints far bent and the back leant forwards, which folds the belly;
        // and legs apart with the arms forwards.
        private static readonly (bool deep, float lean, (float raise, float outwards, float knee, float elbow, float lower, float forwards) left, (float, float, float, float, float, float) right)[] WearerPoses =
        {
            (true, 20f, (75f, 25f, 100f, 120f, 0f, 0f), (75f, 25f, 100f, 120f, 0f, 0f)),
            (false, 0f, (0f, 35f, 0f, 0f, 0f, 80f), (0f, 35f, 0f, 0f, 0f, 80f)),
        };

        // The target in each of the poses: how its body's bones and, following them, the clothing's move.
        private static List<BendingCover.Bend> BendWearer(NormalizedStage stage, MeshSnapshot asset, MeshSnapshot targetBody, int[] assetBoneToNew, Transform[] standsFor, int newBoneCount)
        {
            var root = stage.targetRoot.transform;
            var map = stage.targetHumanMap;
            // The clothing's bones of its own move with the nearest above them that stands for one of the body's.
            var follows = new Transform[newBoneCount];
            for (int k = 0; k < standsFor.Length; k++)
            {
                if (assetBoneToNew[k] < 0 || follows[assetBoneToNew[k]] != null) continue;
                var bone = standsFor[k];
                for (var above = asset.bones[k]; bone == null && above != null; above = above.parent)
                {
                    int at = Array.IndexOf(asset.bones, above);
                    if (at >= 0) bone = standsFor[at];
                }
                follows[assetBoneToNew[k]] = bone;
            }

            var bends = new List<BendingCover.Bend>();
            foreach (var (deep, lean, left, right) in WearerPoses)
            {
                var turns = new Dictionary<Transform, Quaternion>();
                Limbs(true, left);
                Limbs(false, right);
                if (Bone(HumanBodyBones.Spine) is Transform spine) turns[spine] = Towards(root.up, root.forward, lean);
                if (turns.Count == 0) return bends;
                var moves = new Dictionary<Transform, Matrix4x4>();
                Matrix4x4 Move(Transform bone)
                {
                    if (bone == null) return Matrix4x4.identity;
                    if (moves.TryGetValue(bone, out var move)) return move;
                    move = Move(bone.parent);
                    if (turns.TryGetValue(bone, out var turn))
                        move *= Matrix4x4.Translate(bone.position) * Matrix4x4.Rotate(turn) * Matrix4x4.Translate(-bone.position);
                    return moves[bone] = move;
                }
                bends.Add(new BendingCover.Bend { deep = deep, body = Array.ConvertAll(targetBody.bones, Move), clothing = Array.ConvertAll(follows, Move) });

                void Limbs(bool isLeft, (float raise, float outwards, float knee, float elbow, float lower, float forwards) pose)
                {
                    var outside = isLeft ? -root.right : root.right;
                    var thigh = Bone(isLeft ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg);
                    var shin = Bone(isLeft ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg);
                    var arm = Bone(isLeft ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
                    var forearm = Bone(isLeft ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
                    var hand = Bone(isLeft ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
                    if (thigh != null) turns[thigh] = Towards(-root.up, outside, pose.outwards) * Towards(-root.up, root.forward, pose.raise);
                    if (shin != null)
                    {
                        // Back under the wearer, not splayed with the thigh: a crouch keeps the feet below the knees.
                        var turned = thigh != null ? turns[thigh] : Quaternion.identity;
                        turns[shin] = Quaternion.Inverse(turned) * Towards(-root.up, -root.forward, pose.knee) * turned;
                    }
                    if (arm != null && forearm != null)
                        turns[arm] = Towards(forearm.position - arm.position, root.forward, pose.forwards) * Towards(forearm.position - arm.position, -root.up, pose.lower);
                    if (forearm != null && hand != null) turns[forearm] = Towards(hand.position - forearm.position, root.forward, pose.elbow);
                }
            }
            return bends;

            Transform Bone(HumanBodyBones bone) => map.TryGetValue(bone, out var transform) ? transform : null;
            Quaternion Towards(Vector3 from, Vector3 to, float degrees)
            {
                var axis = Vector3.Cross(from, to);
                return degrees == 0f || axis.sqrMagnitude < 1e-12f ? Quaternion.identity : Quaternion.AngleAxis(degrees, axis);
            }
        }

        // Fitted clothing where the skin under it would show with the wearer bent: drawn in or raised there (see BendingCover).
        private static void CoverBending(State state, Vector3[] groupDeltas)
        {
            var wearer = state.wearer;
            var asset = state.asset;
            if (wearer == null || wearer.bends.Count == 0)
            {
                if (asset.rigid || state.targetBasis.rigid) return;
                NotBent(state, wearer != null ? "no arm or leg of the avatar was found."
                    : !state.settings.transferWeights ? "it keeps its own skin weights, as asked."
                    : state.assetBoneToNew == null ? "it hangs on the avatar's own bones and keeps its skin weights."
                    : "none of its bones stands for one of the avatar's.");
                return;
            }
            wearer.index = state.targetBvh;
            var made = asset.groupRep.Select(v => asset.worldVertices[v]).ToArray();
            var positions = made.Select((p, g) => p + groupDeltas[g]).ToArray();
            var cover = new BendingCover(state.clothFit.Fabric, WeightTransfer.GroupTriangles(asset), asset.groupAdjacency, wearer.body, wearer.index,
                WeightTransfer.LimbsOf(wearer, out var alone), alone, wearer.bends, state.cancellationToken);
            int moved = cover.Cover(positions, Weigh, out var weighed, out int bare, out int left);
            if (moved == 0)
            {
                state.Report.Info("bending-covered", bare == 0 ? "With the wearer's joints bent no skin showed under the clothing."
                    : $"With the wearer's joints bent the skin showed under the clothing at {bare} places; none of it could be covered.");
                return;
            }
            state.raised = new Vector3[groupDeltas.Length];
            for (int g = 0; g < groupDeltas.Length; g++)
            {
                groupDeltas[g] = positions[g] - made[g];
                state.raised[g] = positions[g] - weighed[g];
            }
            state.Report.Info("bending-covered", $"With the wearer's joints bent the skin showed under the clothing at {bare} places: {moved} points of it were " +
                $"drawn into the hollow of a joint or raised over the skin; {left} are left.");

            // The last weights it is looked at with are those it gets, if nothing else moves it.
            BoneWeight[] Weigh(Vector3[] at)
            {
                state.weightReport = new ReFitReport();
                state.weighedAs = at.Select((p, g) => p - made[g]).ToArray();
                state.newWeights = NewWeights(state, state.weighedAs, state.weightReport, out state.weightDebug);
                return Array.ConvertAll(asset.groupRep, v => state.newWeights[v]);
            }
        }

        private static void NotBent(State state, string reason) =>
            state.Report.Info("bending-not-covered", "The clothing was not looked at with the wearer's joints bent: " + reason);

        // The clothing's weights as it lies on the target (see WeightTransfer).
        private static BoneWeight[] NewWeights(State state, Vector3[] groupDeltas, ReFitReport report, out ReFitWeightTransferDebugInfo debug) =>
            WeightTransfer.Transfer(state.asset, groupDeltas, state.wearer, state.assetBoneToNew, NewBoneCount(state), state.settings.keepExtraBoneVertices, report,
                state.cancellationToken, out debug);

        private static int NewBoneCount(State state) => state.replace ? state.newBindposes.Length : state.asset.bones.Length;
    }
}
