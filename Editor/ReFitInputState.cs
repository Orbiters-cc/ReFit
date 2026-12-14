using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Orbiters.ReFit.Editor
{
    /// <summary>
    /// Optimistic concurrency check: never apply an asynchronous result over newer edits of what the fit read. Only what the
    /// computation reads is compared: each object's place in the hierarchy, name and local pose (within a hair), each
    /// skinned renderer's mesh, bones, root bone and blendshape weights, each mesh's content, and ReFit's own metadata.
    /// What the editor itself changes while a fit runs (renderer bounds, materials, flags, objects added beside the bones,
    /// a mesh marked dirty without a change, inspector hints) does not void a fit that took minutes.
    /// </summary>
    internal sealed class ReFitInputState
    {
        /// <summary>A pose difference under these is float noise (a constraint evaluated again, a value written back).</summary>
        internal const float PositionTolerance = 1e-5f;
        internal const float AngleTolerance = 0.01f;
        internal const float WeightTolerance = 1e-3f;

        /// <summary>A change found by <see cref="FirstChange"/>: a fixed word for reports, and the person's words.</summary>
        internal sealed class Change
        {
            /// <summary>Fixed vocabulary, no names: bone-pose, hierarchy, mesh, renderer-mesh, renderer-bones, shape-weight, removed, metadata.</summary>
            public string kind;
            /// <summary>For the person: what changed, the object named in single quotes (masked in reports).</summary>
            public string text;
        }

        private sealed class TransformState
        {
            public string role;
            public Transform parent;
            public string name;
            public Vector3 position, scale;
            public Quaternion rotation;
        }

        private sealed class RendererState
        {
            public string role;
            public Mesh mesh;
            public Transform rootBone;
            public Transform[] bones;
            public float[] weights;
        }

        private sealed class MeshState
        {
            public string role;
            public int dirtyCount;
            public ulong fingerprint;
        }

        private readonly Dictionary<Transform, TransformState> transforms = new Dictionary<Transform, TransformState>();
        private readonly Dictionary<SkinnedMeshRenderer, RendererState> renderers = new Dictionary<SkinnedMeshRenderer, RendererState>();
        private readonly Dictionary<Mesh, MeshState> meshes = new Dictionary<Mesh, MeshState>();
        private readonly Dictionary<ReFitGeneratedAssetMetadata, string> metadata = new Dictionary<ReFitGeneratedAssetMetadata, string>();

        public ReFitInputState(ReFitRequest request)
        {
            if (request == null) return;
            // The clothing's own renderer and mesh first. The rest of its scene root comes last: once worn (as after a fit)
            // that root is the avatar it should fit, whose body and bones are named as the avatar's.
            var asset = request.assetRenderer;
            if (asset != null)
            {
                Remember(asset.transform, "the clothing");
                Add(asset, "the clothing", false);
            }
            Capture(request.targetAvatar, "the avatar it should fit");
            Capture(request.sourceAvatar, "the avatar it was made for");
            if (asset != null)
            {
                Capture(asset.transform.root.gameObject, "the clothing");
                // Its bones, wherever they are (an armature outside its root), once the avatars took theirs.
                Add(asset, "the clothing", true);
            }
        }

        private void Capture(GameObject root, string role)
        {
            if (root == null) return;
            foreach (var transform in root.GetComponentsInChildren<Transform>(true))
                Remember(transform, role);
            foreach (var renderer in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                Add(renderer, role, true);
        }

        private void Add(SkinnedMeshRenderer renderer, string role, bool withBones)
        {
            if (renderer == null) return;
            if (!renderers.ContainsKey(renderer))
            {
                var mesh = renderer.sharedMesh;
                renderers.Add(renderer, new RendererState
                {
                    role = role,
                    mesh = mesh,
                    rootBone = renderer.rootBone,
                    bones = renderer.bones,
                    weights = Weights(renderer, mesh)
                });
                if (mesh != null && !meshes.ContainsKey(mesh))
                    meshes.Add(mesh, new MeshState { role = role, dirtyCount = EditorUtility.GetDirtyCount(mesh), fingerprint = Fingerprint(mesh) });
                var data = renderer.GetComponent<ReFitGeneratedAssetMetadata>();
                if (data != null && !metadata.ContainsKey(data)) metadata.Add(data, JsonUtility.ToJson(data.data));
            }
            if (withBones)
                foreach (var bone in renderer.bones)
                    for (var current = bone; current != null; current = current.parent) Remember(current, role);
        }

        private void Remember(Transform transform, string role)
        {
            if (transform == null || transforms.ContainsKey(transform)) return;
            transforms.Add(transform, new TransformState
            {
                role = role,
                parent = transform.parent,
                name = transform.name,
                position = transform.localPosition,
                rotation = transform.localRotation,
                scale = transform.localScale
            });
        }

        public bool Unchanged() => FirstChange() == null;

        /// <summary>The first input that really changed since the fit started, or null when none did.</summary>
        public Change FirstChange()
        {
            foreach (var entry in meshes)
            {
                var mesh = entry.Key;
                if (mesh == null) return Changed("removed", $"A mesh of {entry.Value.role} was deleted");
                // Marked dirty by any editor or tool, also without a change: only a different content counts.
                if (EditorUtility.GetDirtyCount(mesh) != entry.Value.dirtyCount && Fingerprint(mesh) != entry.Value.fingerprint)
                    return Changed("mesh", $"The mesh '{mesh.name}' of {entry.Value.role} was edited");
            }
            foreach (var entry in renderers)
            {
                var renderer = entry.Key;
                var was = entry.Value;
                if (renderer == null) return Changed("removed", $"A renderer of {was.role} was removed");
                if (renderer.sharedMesh != was.mesh)
                    return Changed("renderer-mesh", $"'{renderer.name}' of {was.role} got another mesh");
                if (renderer.rootBone != was.rootBone || !SameBones(renderer.bones, was.bones))
                    return Changed("renderer-bones", $"The bones of '{renderer.name}' of {was.role} changed");
                var weights = Weights(renderer, renderer.sharedMesh);
                for (int i = 0; i < weights.Length && i < was.weights.Length; i++)
                    if (Mathf.Abs(weights[i] - was.weights[i]) > WeightTolerance)
                        return Changed("shape-weight",
                            $"The blendshape '{renderer.sharedMesh.GetBlendShapeName(i)}' of '{renderer.name}' ({was.role}) was set from {was.weights[i]:0.#} to {weights[i]:0.#}");
            }
            foreach (var entry in transforms)
            {
                var transform = entry.Key;
                var was = entry.Value;
                if (transform == null) return Changed("removed", $"An object of {was.role} was deleted");
                if (transform.parent != was.parent)
                    return Changed("hierarchy", $"'{transform.name}' of {was.role} was moved to another parent");
                if (transform.name != was.name)
                    return Changed("hierarchy", $"'{was.name}' of {was.role} was renamed");
                if (!Near(transform.localPosition, was.position) || !Near(transform.localScale, was.scale) ||
                    Quaternion.Angle(transform.localRotation, was.rotation) > AngleTolerance)
                    return Changed("bone-pose", $"'{transform.name}' of {was.role} was moved, turned or scaled");
            }
            foreach (var entry in metadata)
            {
                if (entry.Key == null) return Changed("removed", "ReFit's record of an earlier fit was removed");
                if (JsonUtility.ToJson(entry.Key.data) != entry.Value)
                    return Changed("metadata", $"ReFit's record on '{entry.Key.name}' was changed");
            }
            return null;
        }

        private static Change Changed(string kind, string text) => new Change { kind = kind, text = text };

        private static bool Near(Vector3 a, Vector3 b) =>
            Near(a.x, b.x) && Near(a.y, b.y) && Near(a.z, b.z);

        private static bool Near(float a, float b) =>
            Mathf.Abs(a - b) <= PositionTolerance * (1f + Mathf.Max(Mathf.Abs(a), Mathf.Abs(b)));

        private static bool SameBones(Transform[] a, Transform[] b)
        {
            if (a == null || b == null) return a == b;
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        private static float[] Weights(SkinnedMeshRenderer renderer, Mesh mesh)
        {
            int count = mesh != null ? mesh.blendShapeCount : 0;
            var weights = new float[count];
            for (int i = 0; i < count; i++) weights[i] = renderer.GetBlendShapeWeight(i);
            return weights;
        }

        // What a fit reads of a mesh, hashed: vertices, indices, bind poses and the blendshapes' names and frames. Read only
        // when its dirty count moved, and once as the fit starts.
        internal static ulong Fingerprint(Mesh mesh)
        {
            if (mesh == null) return 0;
            ulong hash = 14695981039346656037UL;
            void Add(int value) { unchecked { hash = (hash ^ (uint)value) * 1099511628211UL; } }
            void AddFloat(float value) => Add(System.BitConverter.SingleToInt32Bits(value));
            void AddText(string value) { if (value == null) { Add(-1); return; } Add(value.Length); foreach (char c in value) Add(c); }
            Add(mesh.vertexCount);
            Add(mesh.subMeshCount);
            if (!mesh.isReadable) { Add(mesh.GetInstanceID()); return hash; }
            var vertices = new List<Vector3>(mesh.vertexCount);
            mesh.GetVertices(vertices);
            foreach (var v in vertices) { AddFloat(v.x); AddFloat(v.y); AddFloat(v.z); }
            var indices = new List<int>();
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                mesh.GetIndices(indices, s);
                Add(indices.Count);
                foreach (int index in indices) Add(index);
            }
            var bindposes = new List<Matrix4x4>();
            mesh.GetBindposes(bindposes);
            foreach (var m in bindposes)
                for (int i = 0; i < 16; i++) AddFloat(m[i]);
            Add(mesh.blendShapeCount);
            for (int s = 0; s < mesh.blendShapeCount; s++)
            {
                AddText(mesh.GetBlendShapeName(s));
                Add(mesh.GetBlendShapeFrameCount(s));
            }
            return hash;
        }
    }
}
