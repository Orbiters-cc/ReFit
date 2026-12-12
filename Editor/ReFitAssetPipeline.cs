using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using Orbiters.Toolkit.Armature;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Orbiters.ReFit.Editor
{
    /// <summary>Final outcome of a re-fit, including saved asset paths and the scene renderer that received the result.</summary>
    public class ReFitResult
    {
        public bool success;
        public ReFitReport report = new ReFitReport();
        /// <summary>The generated mesh asset.</summary>
        public Mesh mesh;
        /// <summary>Project path of the saved mesh (.asset).</summary>
        public string meshAssetPath;
        /// <summary>Project path of the saved prefab, when one could be produced (armature not replaced).</summary>
        public string prefabAssetPath;
        /// <summary>The scene renderer now using the re-fitted mesh.</summary>
        public SkinnedMeshRenderer sceneRenderer;
        /// <summary>The mesh the renderer used before the re-fit (assign it back to revert).</summary>
        public Mesh originalMesh;
        /// <summary>The renderer state captured before the re-fit was applied, including skinning and local pose.</summary>
        public ReFitRendererState originalRendererState;
        /// <summary>Name of the generated primary refit blendshape.</summary>
        public string primaryShapeName;
        /// <summary>Names of the generated transferred blendshapes.</summary>
        public string[] secondaryShapeNames;
        /// <summary>Source target-body blendshape names aligned with <see cref="secondaryShapeNames"/>.</summary>
        public string[] secondarySourceShapeNames;
        /// <summary>Gravity blendshape names added after the optional preview is confirmed.</summary>
        public string[] gravityShapeNames;
        /// <summary>Default scene/prefab weight used when the optional gravity blendshapes were applied.</summary>
        public float gravityDefaultWeight;

        public string[] GeneratedShapeNames()
        {
            var names = new List<string>();
            if (!string.IsNullOrEmpty(primaryShapeName))
                names.Add(primaryShapeName);
            if (secondaryShapeNames != null)
            {
                for (int i = 0; i < secondaryShapeNames.Length; i++)
                    if (!string.IsNullOrEmpty(secondaryShapeNames[i]) && !names.Contains(secondaryShapeNames[i]))
                        names.Add(secondaryShapeNames[i]);
            }
            return names.ToArray();
        }
    }

    /// <summary>Undoable scene-renderer state captured before applying a ReFit result.</summary>
    public class ReFitRendererState
    {
        private readonly List<TransformState> transformStates = new List<TransformState>();
        private Mesh mesh;
        private Transform snapshotRoot;
        private Transform snapshotRootParent;
        private int snapshotRootSiblingIndex;
        private Vector3 snapshotRootLocalPosition;
        private Quaternion snapshotRootLocalRotation;
        private Vector3 snapshotRootLocalScale;
        private Transform[] bones;
        private string[] bonePaths;
        private Transform rootBone;
        private string rootBonePath;
        private bool updateWhenOffscreen;
        private Bounds localBounds;
        private string[] blendShapeNames;
        private float[] blendShapeWeights;
        private bool hadGeneratedMetadata;
        private ReFitGeneratedAssetMetadataData generatedMetadata;
        // Armature replacement journal, for Restore: the rig ReFit built, the references it rebound and the
        // objects it removed (kept as inactive copies in a preview scene for this editor session).
        private readonly List<GameObject> createdObjects = new List<GameObject>();
        private readonly HashSet<int> createdTransformIds = new HashSet<int>();
        private readonly List<PropertyState> propertyStates = new List<PropertyState>();
        private readonly List<RemovedObject> removedObjects = new List<RemovedObject>();
        // Objects of a prefab instance the replacement hid instead of removing (Restore shows them again).
        private readonly List<(GameObject gameObject, string path)> hiddenObjects = new List<(GameObject, string)>();
        private static Scene backupScene;
        private static Transform backupRoot;

        private class PropertyState
        {
            public Component target;
            public int targetOwnerId;
            public int targetIndex;
            public string propertyPath;
            public object value;
            public int referenceId;
            public string referencePath;
        }

        private class RemovedObject
        {
            public GameObject copy;
            public Transform parent;
            public string parentPath;
            public int siblingIndex;
            public string name;
            public int[] transformIds;
        }

        private class TransformState
        {
            public Transform transform;
            public string path;
            public Transform parent;
            public string parentPath;
            public int siblingIndex;
            public Vector3 localPosition;
            public Quaternion localRotation;
            public Vector3 localScale;
        }

        public static ReFitRendererState Capture(SkinnedMeshRenderer renderer)
        {
            if (renderer == null) return null;

            var state = new ReFitRendererState
            {
                mesh = renderer.sharedMesh,
                snapshotRoot = renderer.transform.root,
                bones = renderer.bones != null ? (Transform[])renderer.bones.Clone() : null,
                rootBone = renderer.rootBone,
                updateWhenOffscreen = renderer.updateWhenOffscreen,
                localBounds = renderer.localBounds
            };
            if (state.snapshotRoot != null)
            {
                state.snapshotRootParent = state.snapshotRoot.parent;
                state.snapshotRootSiblingIndex = state.snapshotRoot.GetSiblingIndex();
                state.snapshotRootLocalPosition = state.snapshotRoot.localPosition;
                state.snapshotRootLocalRotation = state.snapshotRoot.localRotation;
                state.snapshotRootLocalScale = state.snapshotRoot.localScale;
            }

            state.rootBonePath = GetPath(state.snapshotRoot, renderer.rootBone);
            if (state.bones != null)
            {
                state.bonePaths = new string[state.bones.Length];
                for (int i = 0; i < state.bones.Length; i++)
                    state.bonePaths[i] = GetPath(state.snapshotRoot, state.bones[i]);
            }

            CaptureBlendShapes(renderer, state);
            CaptureGeneratedMetadata(renderer, state);

            var capturedPaths = new HashSet<string>();
            CaptureTransformAndAncestors(state.snapshotRoot, renderer.transform, state.transformStates, capturedPaths);
            CaptureTransformAndAncestors(state.snapshotRoot, renderer.rootBone, state.transformStates, capturedPaths);
            if (state.bones != null)
            {
                foreach (var bone in state.bones)
                    CaptureTransformAndAncestors(state.snapshotRoot, bone, state.transformStates, capturedPaths);
            }

            return state;
        }

        public bool Restore(SkinnedMeshRenderer renderer, string undoName)
        {
            if (renderer == null) return false;

            var root = snapshotRoot != null ? snapshotRoot : renderer.transform.root;
            var statesByPath = BuildStateMap(transformStates);
            // Original instance id -> restored copy of an object the armature replacement removed.
            var restored = new Dictionary<int, Transform>();
            RemoveCreatedObjects(undoName);
            RestoreSnapshotRoot(undoName);
            RestoreRemovedObjects(root, statesByPath, restored, undoName);
            foreach (var hidden in hiddenObjects)
            {
                var shown = hidden.gameObject != null ? hidden.gameObject.transform : (hidden.path != null && root != null ? root.Find(hidden.path) : null);
                if (shown == null || shown.gameObject.activeSelf) continue;
                Undo.RecordObject(shown.gameObject, undoName);
                shown.gameObject.SetActive(true);
            }
            for (int i = 0; i < transformStates.Count; i++)
            {
                var state = transformStates[i];
                var transform = Resolve(state.transform, state.path, root, statesByPath, restored, undoName);
                if (transform == null) continue;

                var expectedParent = Resolve(state.parent, state.parentPath, root, statesByPath, restored, undoName);
                if (expectedParent != null && transform.parent != expectedParent)
                    Undo.SetTransformParent(transform, expectedParent, undoName);

                Undo.RecordObject(transform, undoName);
                transform.localPosition = state.localPosition;
                transform.localRotation = state.localRotation;
                transform.localScale = state.localScale;
                if (state.siblingIndex >= 0 && transform.parent != null &&
                    state.siblingIndex < transform.parent.childCount)
                    transform.SetSiblingIndex(state.siblingIndex);
                EditorUtility.SetDirty(transform);
            }

            // Resolved before the renderer is recorded: resolving may restore objects (undo operations of their own),
            // and the renderer's changes after those would not be recorded.
            Transform[] restoredBones = null;
            if (bonePaths != null)
            {
                restoredBones = new Transform[bonePaths.Length];
                for (int i = 0; i < restoredBones.Length; i++)
                {
                    restoredBones[i] = Resolve(bones != null && i < bones.Length ? bones[i] : null, bonePaths[i],
                        root, statesByPath, restored, undoName);
                }
            }
            var restoredRootBone = Resolve(rootBone, rootBonePath, root, statesByPath, restored, undoName);

            Undo.RecordObject(renderer, undoName);
            renderer.sharedMesh = mesh;
            if (restoredBones != null) renderer.bones = restoredBones;
            renderer.rootBone = restoredRootBone;
            renderer.updateWhenOffscreen = updateWhenOffscreen;
            renderer.localBounds = localBounds;
            RestoreBlendShapeWeights(renderer);
            RestoreGeneratedMetadata(renderer, undoName);
            EditorUtility.SetDirty(renderer);
            PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
            RestoreProperties(root, restored);
            return true;
        }

        /// <summary>Records an object the armature replacement created (the rebuilt rig) so Restore removes it.</summary>
        internal void RecordCreated(GameObject created)
        {
            if (created != null) createdObjects.Add(created);
        }

        /// <summary>Marks the end of the transaction: objects added under the rig after this are not ReFit's.</summary>
        internal void SealCreated()
        {
            foreach (var created in createdObjects)
                if (created != null)
                    foreach (var t in created.GetComponentsInChildren<Transform>(true))
                        createdTransformIds.Add(t.GetInstanceID());
        }

        /// <summary>Records a serialized value about to be changed on a component outside the rebuilt rig.</summary>
        internal void RecordProperty(SerializedProperty property)
        {
            var target = property.serializedObject.targetObject as Component;
            if (target == null) return;
            var value = property.boxedValue;
            var reference = value is GameObject go ? go.transform : value as Transform;
            propertyStates.Add(new PropertyState
            {
                target = target,
                targetOwnerId = target.transform.GetInstanceID(),
                targetIndex = System.Array.IndexOf(target.GetComponents<Component>(), target),
                propertyPath = property.propertyPath,
                value = value,
                referenceId = reference != null ? reference.GetInstanceID() : 0,
                referencePath = GetPath(snapshotRoot, reference)
            });
        }

        /// <summary>Records a transform about to be moved out of a container that will be removed.</summary>
        internal void RecordMoved(Transform moved)
        {
            if (moved == null) return;
            foreach (var state in transformStates)
                if (state.transform == moved) return;
            transformStates.Add(new TransformState
            {
                transform = moved,
                path = GetPath(snapshotRoot, moved),
                parent = moved.parent,
                parentPath = GetPath(snapshotRoot, moved.parent),
                siblingIndex = moved.GetSiblingIndex(),
                localPosition = moved.localPosition,
                localRotation = moved.localRotation,
                localScale = moved.localScale
            });
        }

        /// <summary>Keeps an inactive copy of an object about to be destroyed, components included, so Restore can bring it back.</summary>
        internal void RecordRemoved(GameObject removed)
        {
            if (removed == null) return;
            var transforms = removed.GetComponentsInChildren<Transform>(true);
            var ids = new int[transforms.Length];
            for (int i = 0; i < ids.Length; i++) ids[i] = transforms[i].GetInstanceID();
            var parent = removed.transform.parent;
            removedObjects.Add(new RemovedObject
            {
                copy = Object.Instantiate(removed, BackupRoot(), false),
                parent = parent,
                parentPath = GetPath(snapshotRoot, parent),
                siblingIndex = removed.transform.GetSiblingIndex(),
                name = removed.name,
                transformIds = ids
            });
        }

        /// <summary>Records an object of a prefab instance about to be hidden instead of removed.</summary>
        internal void RecordHidden(GameObject hidden)
        {
            if (hidden != null) hiddenObjects.Add((hidden, GetPath(snapshotRoot, hidden.transform)));
        }

        /// <summary>Drops the removed-object copies of a transaction that was rolled back.</summary>
        internal void DiscardRemoved()
        {
            foreach (var removed in removedObjects)
                if (removed.copy != null) Object.DestroyImmediate(removed.copy);
            removedObjects.Clear();
        }

        private static Transform BackupRoot()
        {
            if (backupRoot != null) return backupRoot;
            backupScene = EditorSceneManager.NewPreviewScene();
            var root = new GameObject("ReFit reset backups");
            root.SetActive(false);
            SceneManager.MoveGameObjectToScene(root, backupScene);
            backupRoot = root.transform;
            AssemblyReloadEvents.beforeAssemblyReload += CloseBackupScene;
            return backupRoot;
        }

        private static void CloseBackupScene()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= CloseBackupScene;
            if (backupScene.IsValid()) EditorSceneManager.ClosePreviewScene(backupScene);
            backupRoot = null;
        }

        private void RemoveCreatedObjects(string undoName)
        {
            foreach (var created in createdObjects)
            {
                if (created == null) continue;
                // Anything parented under the rig since the refit is moved out instead of deleted.
                foreach (var t in created.GetComponentsInChildren<Transform>(true))
                    if (createdTransformIds.Count > 0 && !createdTransformIds.Contains(t.GetInstanceID()) &&
                        createdTransformIds.Contains(t.parent.GetInstanceID()))
                        Undo.SetTransformParent(t, created.transform.parent, undoName);
                Undo.DestroyObjectImmediate(created);
            }
        }

        private void RestoreRemovedObjects(Transform root, Dictionary<string, TransformState> statesByPath,
            Dictionary<int, Transform> restored, string undoName)
        {
            for (int i = removedObjects.Count - 1; i >= 0; i--)
            {
                var removed = removedObjects[i];
                if (removed.copy == null) continue;
                var parent = Resolve(removed.parent, removed.parentPath, root, statesByPath, restored, undoName);
                if (parent == null) continue;

                var instance = Object.Instantiate(removed.copy, parent, false);
                instance.name = removed.name;
                Undo.RegisterCreatedObjectUndo(instance, undoName);
                if (removed.siblingIndex < parent.childCount) instance.transform.SetSiblingIndex(removed.siblingIndex);
                var transforms = instance.GetComponentsInChildren<Transform>(true);
                for (int t = 0; t < transforms.Length && t < removed.transformIds.Length; t++)
                    restored[removed.transformIds[t]] = transforms[t];
            }
        }

        private void RestoreProperties(Transform root, Dictionary<int, Transform> restored)
        {
            for (int i = propertyStates.Count - 1; i >= 0; i--)
            {
                var state = propertyStates[i];
                var target = state.target != null ? state.target : RestoredComponent(state, restored);
                if (target == null) continue;

                var value = state.value;
                if (state.referenceId != 0 && !(value is Object alive && alive != null))
                {
                    var transform = restored.TryGetValue(state.referenceId, out var copy) ? copy
                        : state.referencePath == null ? null
                        : state.referencePath.Length == 0 ? root : root.Find(state.referencePath);
                    if (transform == null) continue;
                    value = value is GameObject ? transform.gameObject : (Object)transform;
                }

                var serialized = new SerializedObject(target);
                var property = serialized.FindProperty(state.propertyPath);
                if (property == null) continue;
                property.boxedValue = value;
                serialized.ApplyModifiedProperties();
                PrefabUtility.RecordPrefabInstancePropertyModifications(target);
            }
        }

        private static Component RestoredComponent(PropertyState state, Dictionary<int, Transform> restored)
        {
            if (!restored.TryGetValue(state.targetOwnerId, out var owner)) return null;
            var components = owner.GetComponents<Component>();
            return state.targetIndex >= 0 && state.targetIndex < components.Length ? components[state.targetIndex] : null;
        }

        /// <summary>The live original, else its restored copy, else the transform at its captured path (created when missing).</summary>
        private static Transform Resolve(Transform original, string path, Transform root,
            Dictionary<string, TransformState> statesByPath, Dictionary<int, Transform> restored, string undoName)
        {
            if (original != null) return original;
            if (!ReferenceEquals(original, null) && restored.TryGetValue(original.GetInstanceID(), out var copy)) return copy;
            return ResolveOrCreateTransform(root, path, statesByPath, undoName);
        }

        private void RestoreSnapshotRoot(string undoName)
        {
            if (snapshotRoot == null) return;

            if (snapshotRoot.parent != snapshotRootParent)
                Undo.SetTransformParent(snapshotRoot, snapshotRootParent, undoName);

            Undo.RecordObject(snapshotRoot, undoName);
            snapshotRoot.localPosition = snapshotRootLocalPosition;
            snapshotRoot.localRotation = snapshotRootLocalRotation;
            snapshotRoot.localScale = snapshotRootLocalScale;
            if (snapshotRootSiblingIndex >= 0 && snapshotRoot.parent != null &&
                snapshotRootSiblingIndex < snapshotRoot.parent.childCount)
                snapshotRoot.SetSiblingIndex(snapshotRootSiblingIndex);
            EditorUtility.SetDirty(snapshotRoot);
        }

        private static void CaptureBlendShapes(SkinnedMeshRenderer renderer, ReFitRendererState state)
        {
            var sourceMesh = renderer.sharedMesh;
            if (sourceMesh == null || sourceMesh.blendShapeCount == 0)
            {
                state.blendShapeNames = new string[0];
                state.blendShapeWeights = new float[0];
                return;
            }

            state.blendShapeNames = new string[sourceMesh.blendShapeCount];
            state.blendShapeWeights = new float[sourceMesh.blendShapeCount];
            for (int i = 0; i < sourceMesh.blendShapeCount; i++)
            {
                state.blendShapeNames[i] = sourceMesh.GetBlendShapeName(i);
                state.blendShapeWeights[i] = renderer.GetBlendShapeWeight(i);
            }
        }

        private static void CaptureGeneratedMetadata(SkinnedMeshRenderer renderer, ReFitRendererState state)
        {
            var metadata = renderer.GetComponent<ReFitGeneratedAssetMetadata>();
            state.hadGeneratedMetadata = metadata != null;
            state.generatedMetadata = metadata != null && metadata.data != null ? metadata.data.Clone() : null;
        }

        private void RestoreBlendShapeWeights(SkinnedMeshRenderer renderer)
        {
            var targetMesh = renderer.sharedMesh;
            if (targetMesh == null || blendShapeNames == null || blendShapeWeights == null) return;

            for (int i = 0; i < targetMesh.blendShapeCount; i++)
                renderer.SetBlendShapeWeight(i, 0f);

            int count = Mathf.Min(blendShapeNames.Length, blendShapeWeights.Length);
            for (int i = 0; i < count; i++)
            {
                if (string.IsNullOrEmpty(blendShapeNames[i])) continue;
                int index = targetMesh.GetBlendShapeIndex(blendShapeNames[i]);
                if (index >= 0) renderer.SetBlendShapeWeight(index, blendShapeWeights[i]);
            }
        }

        private void RestoreGeneratedMetadata(SkinnedMeshRenderer renderer, string undoName)
        {
            var metadata = renderer.GetComponent<ReFitGeneratedAssetMetadata>();
            if (!hadGeneratedMetadata)
            {
                if (metadata != null) Undo.DestroyObjectImmediate(metadata);
                return;
            }

            if (metadata == null)
            {
                metadata = Undo.AddComponent<ReFitGeneratedAssetMetadata>(renderer.gameObject);
            }
            else
            {
                Undo.RecordObject(metadata, undoName);
            }

            metadata.data = generatedMetadata != null ? generatedMetadata.Clone() : null;
            EditorUtility.SetDirty(metadata);
        }

        private static void CaptureTransformAndAncestors(Transform root, Transform transform,
            List<TransformState> states, HashSet<string> capturedPaths)
        {
            if (root == null || transform == null || !transform.IsChildOf(root)) return;

            var chain = new List<Transform>();
            var current = transform;
            while (current != null && current != root)
            {
                chain.Add(current);
                current = current.parent;
            }

            for (int i = chain.Count - 1; i >= 0; i--)
            {
                var t = chain[i];
                string path = GetPath(root, t);
                if (string.IsNullOrEmpty(path) || !capturedPaths.Add(path)) continue;
                states.Add(new TransformState
                {
                    transform = t,
                    path = path,
                    parent = t.parent,
                    parentPath = GetPath(root, t.parent),
                    siblingIndex = t.GetSiblingIndex(),
                    localPosition = t.localPosition,
                    localRotation = t.localRotation,
                    localScale = t.localScale
                });
            }
        }

        private static Dictionary<string, TransformState> BuildStateMap(List<TransformState> states)
        {
            var map = new Dictionary<string, TransformState>();
            if (states == null) return map;
            for (int i = 0; i < states.Count; i++)
            {
                var state = states[i];
                if (state == null || string.IsNullOrEmpty(state.path) || map.ContainsKey(state.path)) continue;
                map.Add(state.path, state);
            }
            return map;
        }

        private static Transform ResolveOrCreateTransform(Transform root, string path,
            Dictionary<string, TransformState> statesByPath, string undoName)
        {
            if (root == null || path == null) return null;
            if (path.Length == 0) return root;

            var existing = root.Find(path);
            if (existing != null) return existing;

            var parts = path.Split('/');
            var parent = root;
            string currentPath = string.Empty;
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                currentPath = currentPath.Length == 0 ? part : currentPath + "/" + part;
                var child = parent.Find(part);
                if (child == null)
                {
                    var go = new GameObject(part);
                    Undo.RegisterCreatedObjectUndo(go, undoName);
                    child = go.transform;
                    Undo.SetTransformParent(child, parent, undoName);
                }

                if (statesByPath != null && statesByPath.TryGetValue(currentPath, out var state))
                {
                    var expectedParent = state.parent != null
                        ? state.parent
                        : ResolveOrCreateTransform(root, state.parentPath, statesByPath, undoName);
                    if (expectedParent != null && child.parent != expectedParent)
                        Undo.SetTransformParent(child, expectedParent, undoName);

                    Undo.RecordObject(child, undoName);
                    child.localPosition = state.localPosition;
                    child.localRotation = state.localRotation;
                    child.localScale = state.localScale;
                    if (state.siblingIndex >= 0 && child.parent != null &&
                        state.siblingIndex < child.parent.childCount)
                        child.SetSiblingIndex(state.siblingIndex);
                    EditorUtility.SetDirty(child);
                }

                parent = child;
            }

            return parent;
        }

#if REFIT_VRCHAT_AVATARS
        /// <summary>
        /// This state as the original of an Orbiters Toolkit refit record, with paths under <paramref name="avatarRoot"/>
        /// (captured paths are under the scene root). Restoring it from the record does not rebuild a replaced armature;
        /// <see cref="Restore"/> does.
        /// </summary>
        internal Orbiters.Toolkit.VRChat.RefitRendererState ToRecordState(Transform avatarRoot)
        {
            string PathOf(Transform transform, string capturedPath)
            {
                if (transform != null && avatarRoot != null && transform.IsChildOf(avatarRoot)) return GetPath(avatarRoot, transform);
                if (capturedPath == null || avatarRoot == null || snapshotRoot == null) return null;
                if (snapshotRoot == avatarRoot) return capturedPath;
                string prefix = GetPath(snapshotRoot, avatarRoot);
                if (prefix == null) return null;
                if (capturedPath == prefix) return string.Empty;
                return capturedPath.StartsWith(prefix + "/", System.StringComparison.Ordinal) ? capturedPath.Substring(prefix.Length + 1) : null;
            }

            var state = new Orbiters.Toolkit.VRChat.RefitRendererState
            {
                mesh = mesh, rootBoneCaptured = true, rootBone = rootBone, rootBonePath = PathOf(rootBone, rootBonePath),
                rendererCaptured = true, updateWhenOffscreen = updateWhenOffscreen, localBounds = localBounds
            };
            int boneCount = System.Math.Max(bones?.Length ?? 0, bonePaths?.Length ?? 0);
            for (int i = 0; i < boneCount; i++)
            {
                var bone = bones != null && i < bones.Length ? bones[i] : null;
                state.bones.Add(bone);
                state.bonePaths.Add(PathOf(bone, bonePaths != null && i < bonePaths.Length ? bonePaths[i] : null));
            }
            if (blendShapeNames != null) state.blendShapeNames.AddRange(blendShapeNames);
            if (blendShapeWeights != null) state.blendShapeWeights.AddRange(blendShapeWeights);
            foreach (var transformState in transformStates)
            {
                if (transformState == null) continue;
                state.transforms.Add(new Orbiters.Toolkit.VRChat.RefitTransformState
                {
                    transform = transformState.transform,
                    path = PathOf(transformState.transform, transformState.path),
                    localPosition = transformState.localPosition,
                    localRotation = transformState.localRotation,
                    localScale = transformState.localScale
                });
            }
            // The objects of a prefab the run hid instead of removing (an old armature): any tool's restore shows them again,
            // where they are.
            foreach (var hidden in hiddenObjects)
            {
                var transform = hidden.gameObject != null ? hidden.gameObject.transform : null;
                string path = PathOf(transform, hidden.path);
                if (transform == null || path == null) continue;
                var shown = state.transforms.FirstOrDefault(t => t.transform == transform);
                if (shown == null)
                {
                    shown = new Orbiters.Toolkit.VRChat.RefitTransformState
                    {
                        transform = transform, path = path,
                        localPosition = transform.localPosition, localRotation = transform.localRotation, localScale = transform.localScale
                    };
                    state.transforms.Add(shown);
                }
                shown.activeCaptured = true;
                shown.active = true;
            }
            // Same-named objects (two accessories called "Jacket") stay apart once the record keeps only paths.
            Orbiters.Toolkit.Editor.VRChat.Refit.RefitRecords.CaptureSiblingOrdinals(avatarRoot, state);
            return state;
        }
#endif

        private static string GetPath(Transform root, Transform transform)
        {
            if (root == null || transform == null || !transform.IsChildOf(root)) return null;
            if (root == transform) return string.Empty;

            var parts = new Stack<string>();
            var current = transform;
            while (current != null && current != root)
            {
                parts.Push(current.name);
                current = current.parent;
            }

            return current == root ? string.Join("/", parts.ToArray()) : null;
        }
    }

    /// <summary>
    /// Turns a <see cref="ReFitComputation"/> into saved assets and scene changes: saves the mesh,
    /// applies it to (or instantiates) the asset, rebinds the armature to the target avatar and saves a prefab
    /// when possible. All scene changes are undoable.
    /// </summary>
    public static class ReFitAssetPipeline
    {
        /// <summary>Root folder for generated assets.</summary>
        public const string OutputRoot = "Assets/ReFit";

        /// <summary>State of the scene application in progress; armature replacement journals its changes into it for Reset.</summary>
        private static ReFitRendererState resetJournal;

        /// <summary>Saves the mesh under <see cref="OutputRoot"/>/<paramref name="subfolder"/> and returns its path.</summary>
        public static string SaveMesh(Mesh mesh, string subfolder, ReFitReport report)
        {
            var folder = EnsureFolder(string.IsNullOrEmpty(subfolder) ? OutputRoot : $"{OutputRoot}/{Sanitize(subfolder)}");
            var path = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{Sanitize(mesh.name)}.asset");
            try
            {
                AssetDatabase.CreateAsset(mesh, path);
                AssetDatabase.SaveAssetIfDirty(mesh);
                if (AssetDatabase.GetAssetPath(mesh) != path)
                    throw new System.InvalidOperationException("Unity did not persist the generated mesh.");
            }
            catch
            {
                AssetDatabase.DeleteAsset(path);
                throw;
            }
            report?.Info("mesh-saved", $"Saved the re-fitted mesh to '{path}'.");
            return path;
        }

        /// <summary>
        /// Applies the computation to the scene: resolves (or instantiates) the real target avatar and asset,
        /// swaps the mesh, performs the armature replacement and enables the generated blendshapes.
        /// </summary>
        public static SkinnedMeshRenderer ApplyToScene(ReFitRequest request, ReFitComputation comp, ReFitReport report,
            ReFitDebugSession debug = null)
        {
            return ApplyToScene(request, comp, report, out _, debug);
        }

        /// <summary>
        /// Applies the computation to the scene and returns the renderer state captured immediately before mutation.
        /// </summary>
        public static SkinnedMeshRenderer ApplyToScene(ReFitRequest request, ReFitComputation comp, ReFitReport report,
            out ReFitRendererState originalState, ReFitDebugSession debug = null)
        {
            originalState = null;
            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("ReFit");
            bool committed = false;
            try
            {
                // --- real target instance ------------------------------------------------------
                GameObject targetInstance = request.targetAvatar;
                if (EditorUtility.IsPersistent(targetInstance))
                {
                    targetInstance = (GameObject)PrefabUtility.InstantiatePrefab(request.targetAvatar);
                    if (targetInstance == null)
                    {
                        report.Error("target-instantiate-failed", "Could not instantiate the target avatar prefab into the scene.");
                        return null;
                    }
                    Undo.RegisterCreatedObjectUndo(targetInstance, "ReFit target avatar");
                    report.Info("target-instantiated", $"Added '{targetInstance.name}' to the scene (the target avatar was a project file).");
                }

                // --- real asset instance -------------------------------------------------------
                var renderer = ResolveAssetInstance(request, comp, targetInstance, report, out var assetInstanceRoot);
                if (renderer == null) return null;

                // The whole renderer now: RecordObject would keep only the changes made before the next undo operation
                // (the rebuilt armature's), and a rollback once left the bones pointing into the deleted rig.
                Undo.RegisterCompleteObjectUndo(renderer, "ReFit");
                comp.appliedOriginalMesh = renderer.sharedMesh;
                originalState = ReFitRendererState.Capture(renderer);
                resetJournal = originalState;
                CaptureGeneratedMeshPreviewWithOriginalSkinning(debug, renderer, comp);
                renderer.sharedMesh = comp.mesh;
                if (!comp.armatureReplaced)
                    debug?.Capture("02_generated_mesh_assigned", renderer, comp.projectionDebug);

                // --- armature replacement ------------------------------------------------------
                bool armatureApplied = false;
                if (comp.armatureReplaced)
                {
                    armatureApplied = ApplyBonePlan(request, comp, targetInstance, assetInstanceRoot, renderer, report);
                    if (!armatureApplied)
                        report.Error("bone-apply-incomplete", "The armature replacement failed; scene changes will be rolled back.");
                    else if (!renderer.transform.IsChildOf(targetInstance.transform))
                    {
                        // The mesh now follows the target's bones; keep the object tidy under the target avatar.
                        var container = renderer.transform;
                        while (container.parent != null &&
                               !container.parent.IsChildOf(targetInstance.transform) && container.parent != targetInstance.transform &&
                               container.parent.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length == 1)
                            container = container.parent;
                        if (CanMoveWithoutUnpacking(container))
                            Undo.SetTransformParent(container, targetInstance.transform, "ReFit parent asset");
                        else
                            report.Warn("asset-left-in-prefab", $"Left '{container.name}' where it is, outside the avatar: moving it would unpack its prefab. " +
                                                                "It follows the avatar's bones, but it is uploaded only once it is under the avatar.");
                    }
                }
                ApplyGeneratedMetadata(renderer, comp.generatedMetadata);
                debug?.Capture(armatureApplied ? "03_armature_replaced" :
                    (comp.armatureReplaced ? "03_armature_replace_failed" : "03_armature_kept"), renderer);

                // --- enable the generated shapes -------------------------------------------------
                SetGeneratedBlendShapeWeights(renderer, comp, 0f, false);
                if (!string.IsNullOrEmpty(comp.primaryShapeName))
                {
                    CaptureGeneratedDeltaOverride(debug, renderer, comp, "04_primary_raw_blendshape_enabled",
                        comp.debugPrimaryRawLocalDeltas, null, true, false);

                    int idx = comp.mesh.GetBlendShapeIndex(comp.primaryShapeName);
                    if (idx >= 0) renderer.SetBlendShapeWeight(idx, 100f);
                    debug?.Capture(idx >= 0 ? "05_primary_clearance_corrected" : "05_primary_blendshape_missing",
                        renderer, null, comp.primaryIslandPropagationDebug);
                }
                if (comp.secondaryShapeNames != null)
                {
                    CaptureGeneratedDeltaOverride(debug, renderer, comp, "06_transferred_raw_blendshapes_enabled",
                        null, comp.debugSecondaryRawLocalDeltas, true, true);

                    bool hadSecondaryShape = false;
                    for (int s = 0; s < comp.secondaryShapeNames.Length; s++)
                    {
                        int idx = comp.mesh.GetBlendShapeIndex(comp.secondaryShapeNames[s]);
                        if (idx < 0) continue;
                        hadSecondaryShape = true;
                        float weight = comp.secondaryMirrorWeights != null && s < comp.secondaryMirrorWeights.Length
                            ? comp.secondaryMirrorWeights[s]
                            : 100f;
                        renderer.SetBlendShapeWeight(idx, weight);
                    }
                    if (hadSecondaryShape)
                        debug?.Capture("07_transferred_clearance_corrected", renderer, null,
                            comp.transferredIslandPropagationDebug);
                }
                debug?.Capture("08_final_result", renderer, comp.projectionDebug,
                    comp.transferredIslandPropagationDebug ?? comp.primaryIslandPropagationDebug);

                Undo.FlushUndoRecordObjects();
                if (report.HasErrors) return null;
                var generated = renderer.GetComponent<ReFitGeneratedAssetMetadata>();
                if (generated != null && generated.data != null)
                {
                    Undo.RecordObject(generated, "ReFit provenance");
                    generated.data.assetIdentity = ReFitCacheIdentity.Renderer(renderer, true);
                }
#if REFIT_VRCHAT_AVATARS
                if (request.settings != null && request.settings.keepRigidPiecesOnBody)
                    KeepRigidPiecesOnBody(assetInstanceRoot != null ? assetInstanceRoot.gameObject : renderer.gameObject, request.targetBodyRenderer, report);
#endif
                Undo.CollapseUndoOperations(undoGroup);
                originalState?.SealCreated();
                committed = true;
                return renderer;
            }
            finally
            {
                resetJournal = null;
                if (!committed)
                {
                    Undo.FlushUndoRecordObjects();
                    Undo.RevertAllDownToGroup(undoGroup);
                    originalState?.DiscardRemoved();
                    originalState = null;
                }
            }
        }

#if REFIT_VRCHAT_AVATARS
        // Rigid pieces cannot be refitted: with Toolkit's Follow Body Blendshapes they move with the skin under them at build.
        private static void KeepRigidPiecesOnBody(GameObject root, SkinnedMeshRenderer body, ReFitReport report)
        {
            if (root == null) return;
            bool rigid = root.GetComponentsInChildren<Renderer>(true).Any(r => r is MeshRenderer ||
                (r is SkinnedMeshRenderer skinned && skinned.bones.Where(b => b != null).Distinct().Count() <= 2));
            if (!rigid) return;
            var follow = root.GetComponent<Orbiters.Toolkit.VRChat.OrbitersSurfaceFollow>();
            if (follow == null) follow = Undo.AddComponent<Orbiters.Toolkit.VRChat.OrbitersSurfaceFollow>(root);
            else Undo.RecordObject(follow, "ReFit");
            follow.scope = Orbiters.Toolkit.VRChat.OrbitersSurfaceFollow.Scope.ThisObject;
            if (body != null) follow.body = body;
            report.Info("rigid-pieces-follow", "Rigid pieces of '" + root.name + "' will follow the body's blendshapes when the avatar is built (beta).");
        }
#endif

        private static void ApplyGeneratedMetadata(SkinnedMeshRenderer renderer, ReFitGeneratedAssetMetadataData data)
        {
            if (renderer == null || data == null)
                return;

            var metadata = renderer.GetComponent<ReFitGeneratedAssetMetadata>();
            if (metadata == null)
            {
                metadata = Undo.AddComponent<ReFitGeneratedAssetMetadata>(renderer.gameObject);
            }
            else
            {
                Undo.RecordObject(metadata, "ReFit metadata");
            }

            metadata.data = data.Clone();
            EditorUtility.SetDirty(metadata);
        }

        private static void CaptureGeneratedDeltaOverride(
            ReFitDebugSession debug,
            SkinnedMeshRenderer renderer,
            ReFitComputation comp,
            string label,
            Vector3[] primaryOverride,
            Vector3[][] secondaryOverrides,
            bool primaryEnabled,
            bool secondariesEnabled)
        {
            if (debug == null || renderer == null || comp == null || comp.mesh == null)
                return;
            if (primaryOverride == null && (secondaryOverrides == null || secondaryOverrides.Length == 0))
                return;

            var originalMesh = renderer.sharedMesh;
            var previewMesh = BuildGeneratedDeltaOverrideMesh(comp, primaryOverride, secondaryOverrides);
            if (previewMesh == null)
                return;

            try
            {
                renderer.sharedMesh = previewMesh;
                SetGeneratedBlendShapeWeights(renderer, comp, primaryEnabled ? 100f : 0f, secondariesEnabled);
                debug.Capture(label, renderer, comp.projectionDebug);
            }
            finally
            {
                renderer.sharedMesh = originalMesh;
                SetGeneratedBlendShapeWeights(renderer, comp, originalMesh == comp.mesh && primaryEnabled ? 100f : 0f, false);
                Object.DestroyImmediate(previewMesh);
            }
        }

        private static Mesh BuildGeneratedDeltaOverrideMesh(
            ReFitComputation comp,
            Vector3[] primaryOverride,
            Vector3[][] secondaryOverrides)
        {
            var source = comp != null ? comp.mesh : null;
            if (source == null)
                return null;

            var mesh = Object.Instantiate(source);
            mesh.name = source.name.Replace("(Clone)", "") + "_DebugDeltaOverride";
            mesh.hideFlags = HideFlags.HideAndDontSave;
            mesh.ClearBlendShapes();

            int vertexCount = source.vertexCount;
            var deltaVertices = new Vector3[vertexCount];
            var deltaNormals = new Vector3[vertexCount];
            var deltaTangents = new Vector3[vertexCount];

            for (int s = 0; s < source.blendShapeCount; s++)
            {
                string shapeName = source.GetBlendShapeName(s);
                var overrideDeltas = OverrideForShape(comp, shapeName, primaryOverride, secondaryOverrides);
                int frames = source.GetBlendShapeFrameCount(s);
                if (overrideDeltas != null && overrideDeltas.Length == vertexCount)
                {
                    // Raw fields are the full (last) frame of the generated shape.
                    mesh.AddBlendShapeFrame(shapeName, source.GetBlendShapeFrameWeight(s, frames - 1), overrideDeltas, null, null);
                    continue;
                }

                for (int f = 0; f < frames; f++)
                {
                    source.GetBlendShapeFrameVertices(s, f, deltaVertices, deltaNormals, deltaTangents);
                    mesh.AddBlendShapeFrame(shapeName, source.GetBlendShapeFrameWeight(s, f),
                        deltaVertices, deltaNormals, deltaTangents);
                }
            }

            return mesh;
        }

        private static Vector3[] OverrideForShape(
            ReFitComputation comp,
            string shapeName,
            Vector3[] primaryOverride,
            Vector3[][] secondaryOverrides)
        {
            if (!string.IsNullOrEmpty(comp.primaryShapeName) && shapeName == comp.primaryShapeName)
                return primaryOverride;

            if (comp.secondaryShapeNames == null || secondaryOverrides == null)
                return null;

            int count = Mathf.Min(comp.secondaryShapeNames.Length, secondaryOverrides.Length);
            for (int i = 0; i < count; i++)
                if (shapeName == comp.secondaryShapeNames[i])
                    return secondaryOverrides[i];

            return null;
        }

        private static void SetGeneratedBlendShapeWeights(
            SkinnedMeshRenderer renderer,
            ReFitComputation comp,
            float primaryWeight,
            bool secondariesEnabled)
        {
            if (renderer == null || renderer.sharedMesh == null || comp == null)
                return;

            SetBlendShapeWeight(renderer, comp.primaryShapeName, primaryWeight);
            if (comp.secondaryShapeNames == null)
                return;

            for (int s = 0; s < comp.secondaryShapeNames.Length; s++)
            {
                float weight = secondariesEnabled && comp.secondaryMirrorWeights != null && s < comp.secondaryMirrorWeights.Length
                    ? comp.secondaryMirrorWeights[s]
                    : 0f;
                SetBlendShapeWeight(renderer, comp.secondaryShapeNames[s], weight);
            }
        }

        private static void SetBlendShapeWeight(SkinnedMeshRenderer renderer, string shapeName, float weight)
        {
            if (renderer == null || renderer.sharedMesh == null || string.IsNullOrEmpty(shapeName))
                return;

            int index = renderer.sharedMesh.GetBlendShapeIndex(shapeName);
            if (index >= 0)
                renderer.SetBlendShapeWeight(index, weight);
        }

        private static void CaptureGeneratedMeshPreviewWithOriginalSkinning(ReFitDebugSession debug,
            SkinnedMeshRenderer renderer, ReFitComputation comp)
        {
            if (debug == null || renderer == null || comp == null || comp.mesh == null)
                return;
            if (!comp.armatureReplaced)
                return;

            var originalMesh = renderer.sharedMesh;
            if (originalMesh == null || originalMesh.vertexCount != comp.mesh.vertexCount)
                return;

            var previewMesh = Object.Instantiate(comp.mesh);
            previewMesh.name = comp.mesh.name.Replace("(Clone)", "") + "_OriginalSkinningPreview";
            previewMesh.hideFlags = HideFlags.HideAndDontSave;
            previewMesh.bindposes = originalMesh.bindposes;
            previewMesh.boneWeights = originalMesh.boneWeights;
            previewMesh.RecalculateBounds();

            try
            {
                renderer.sharedMesh = previewMesh;
                debug.Capture("02_generated_mesh_original_skinning", renderer, comp.projectionDebug);
            }
            finally
            {
                renderer.sharedMesh = originalMesh;
                Object.DestroyImmediate(previewMesh);
            }
        }

        /// <summary>
        /// Saves the asset hierarchy as a prefab (variant when it came from a prefab). Only meaningful when the
        /// armature was NOT replaced — a replaced armature references the target avatar's scene bones, which a
        /// standalone prefab cannot capture. Returns the path or null.
        /// </summary>
        public static string TrySavePrefab(ReFitRequest request, ReFitComputation comp, SkinnedMeshRenderer sceneRenderer,
            string subfolder, ReFitReport report)
        {
            if (comp.armatureReplaced || sceneRenderer == null) return null;
            try
            {
                // The asset's own object, never the avatar it is skinned to (a target prefab file was instantiated as a scene root).
                var target = request?.targetAvatar;
                if (target != null && EditorUtility.IsPersistent(target))
                {
                    var sceneRoot = sceneRenderer.transform.root.gameObject;
                    target = PrefabUtility.GetCorrespondingObjectFromSource(sceneRoot) == request.targetAvatar ? sceneRoot : null;
                }
                var root = PoseNormalizer.FindAssetObjectRoot(sceneRenderer, request?.sourceAvatar, target);
                if (root == null || IsAvatarRoot(root, request, target) || !PoseNormalizer.ContainsAllBones(root, sceneRenderer))
                {
                    report.Info("prefab-skipped",
                        $"No standalone prefab was saved: '{sceneRenderer.name}' is skinned to bones outside its own object. The scene object and mesh asset are the deliverables.");
                    return null;
                }
                if (root.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length > 8) return null; // probably a whole avatar; don't prefab that
                var folder = EnsureFolder(string.IsNullOrEmpty(subfolder) ? OutputRoot : $"{OutputRoot}/{Sanitize(subfolder)}");
                var path = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{Sanitize(root.name)}_ReFit.prefab");
                var prefab = PrefabUtility.SaveAsPrefabAsset(root.gameObject, path, out bool ok);
                if (!ok || prefab == null) return null;
                report.Info("prefab-saved", $"Saved a re-fitted prefab to '{path}'.");
                return path;
            }
            catch (System.Exception e)
            {
                report.Info("prefab-skipped", $"No standalone prefab was saved ({e.Message}). The scene object and mesh asset are the deliverables.");
                return null;
            }
        }

        /// <summary>
        /// Repairs stale duplicate transform-only armature branches left on a scene asset before a new ReFit run.
        /// This is intentionally conservative: branches used by the renderer or another renderer are not deleted.
        /// </summary>
        public static void ValidateSceneAssetArmature(ReFitRequest request, ReFitReport report)
        {
            var renderer = request?.assetRenderer;
            if (renderer == null || EditorUtility.IsPersistent(renderer)) return;
            var root = PoseNormalizer.FindAssetObjectRoot(renderer, request.sourceAvatar, request.targetAvatar);
            if (root != null && !IsAvatarRoot(root, request, request.targetAvatar))
                ValidateExistingInputArmature(root, renderer, report);
        }

        /// <summary>Explicit repair operation. Execute/ExecuteCoroutine only validate input before computing.</summary>
        public static void RepairSceneAssetArmature(ReFitRequest request, ReFitReport report)
        {
            var renderer = request != null ? request.assetRenderer : null;
            if (renderer == null || EditorUtility.IsPersistent(renderer)) return;

            var assetRoot = PoseNormalizer.FindAssetObjectRoot(renderer, request.sourceAvatar, request.targetAvatar);
            if (assetRoot == null || IsAvatarRoot(assetRoot, request, request.targetAvatar)) return;

            RemoveTransientDebugObjects(assetRoot, report);
            int removedDuplicateBranches = RemoveDuplicateSiblingBranches(assetRoot, renderer, report);
            int removedUnusedArmatures = RemoveUnusedArmatureContainers(assetRoot, null, renderer, null, report);
            int removed = removedDuplicateBranches + removedUnusedArmatures;
            if (removed > 0)
                report.Info("stale-armature-repaired",
                    $"Removed {removed} stale local armature branch(es) from '{HierarchyPath(assetRoot)}' before running ReFit.");

            RepairExistingSceneArmatureLinkState(request, assetRoot, renderer, report);
            ValidateExistingInputArmature(assetRoot, renderer, report);
        }

        private static void RepairExistingSceneArmatureLinkState(ReFitRequest request, Transform assetRoot,
            SkinnedMeshRenderer renderer, ReFitReport report)
        {
            if (request == null || assetRoot == null || renderer == null || renderer.rootBone == null ||
                request.targetAvatar == null)
                return;

            var rootBone = renderer.rootBone;
            if (!rootBone.IsChildOf(assetRoot))
                return;

            NormalizeTargetEquivalentBoneNames(renderer, renderer.bones, request.targetAvatar,
                assetRoot, rootBone, report);

            var repairedVrcfuryLinks = RepairVrcfuryArmatureLinks(new List<Transform> { assetRoot },
                assetRoot, renderer, new Dictionary<Transform, Transform>(), rootBone, report);
            if (repairedVrcfuryLinks > 0)
                report.Info("scene-vrcfury-armature-link-repaired",
                    $"Repaired {repairedVrcfuryLinks} existing scene VRCFury Armature Link component(s) before running ReFit.");
        }

        // ------------------------------------------------------------------
        // Asset instance resolution
        // ------------------------------------------------------------------

        private static SkinnedMeshRenderer ResolveAssetInstance(ReFitRequest request, ReFitComputation comp,
            GameObject targetInstance, ReFitReport report, out Transform assetInstanceRoot)
        {
            assetInstanceRoot = null;

            var carrier = request.sourceAvatar == null || request.sourceAvatar == request.targetAvatar
                ? request.targetAvatar
                : request.sourceAvatar;
            bool onAvatar = carrier != null && request.assetRenderer.transform.IsChildOf(carrier.transform);

            if (onAvatar)
            {
                if (carrier == request.targetAvatar && targetInstance != request.targetAvatar)
                {
                    // Target was a prefab we just instantiated; the asset lives inside it.
                    var t = ReFitUtility.ResolvePath(targetInstance.transform, comp.assetRendererPath);
                    var found = t != null ? t.GetComponent<SkinnedMeshRenderer>() : null;
                    if (found == null) { report.Error("asset-resolve-failed", "Could not locate the asset inside the instantiated target avatar."); return null; }
                    assetInstanceRoot = targetInstance.transform;
                    return found;
                }
                if (EditorUtility.IsPersistent(request.assetRenderer))
                {
                    report.Error("asset-in-prefab-source",
                        "The asset lives inside a source avatar prefab file. Drop that avatar into the scene first, then run ReFit on the scene instance.");
                    return null;
                }
                assetInstanceRoot = carrier.transform;
                return request.assetRenderer;
            }

            // Standalone asset hierarchy
            var realRoot = PoseNormalizer.FindAssetObjectRoot(request.assetRenderer, request.sourceAvatar, request.targetAvatar);
            if (EditorUtility.IsPersistent(request.assetRenderer))
            {
                var instance = PrefabUtility.InstantiatePrefab(realRoot.gameObject) as GameObject;
                if (instance == null) instance = Object.Instantiate(realRoot.gameObject);
                instance.name = realRoot.name;
                Undo.RegisterCreatedObjectUndo(instance, "ReFit asset");
                var t = ReFitUtility.ResolvePath(instance.transform, comp.assetRendererPath);
                var found = t != null ? t.GetComponent<SkinnedMeshRenderer>() : null;
                if (found == null) { report.Error("asset-resolve-failed", "Could not locate the renderer inside the instantiated asset."); return null; }
                assetInstanceRoot = instance.transform;
                return found;
            }

            assetInstanceRoot = realRoot;
            return request.assetRenderer;
        }

        // ------------------------------------------------------------------
        // Bone plan application
        // ------------------------------------------------------------------

        private static bool ApplyBonePlan(ReFitRequest request, ReFitComputation comp, GameObject targetInstance,
            Transform assetInstanceRoot, SkinnedMeshRenderer renderer, ReFitReport report)
        {
            var oldBones = renderer.bones;
            var oldRootBone = renderer.rootBone;

            // Resolve the source transforms first. The renderer will not bind to these transforms directly:
            // they are used as blueprints for a fresh clothing-owned armature.
            var sourceBones = ResolveBoneBlueprints(request, comp, targetInstance, assetInstanceRoot, report, out var missing);
            if (missing > 0)
            {
                report.Error("bones-missing",
                    $"{missing}/{sourceBones.Length} bone blueprint(s) could not be resolved; armature replacement was aborted instead of creating null skin bones.");
                return false;
            }

            // The rebuilt armature is added to the clothing: a prefab instance accepts added objects and stays packed.
            var newArmatureRoot = CreateMaterializedArmature(assetInstanceRoot);
            resetJournal?.RecordCreated(newArmatureRoot.gameObject);
            var bones = MaterializeBonePlan(comp, sourceBones, targetInstance, assetInstanceRoot, newArmatureRoot, report);

            // Assign the new skinning.
            renderer.bones = bones;
            if (comp.rootBoneIndex >= 0 && comp.rootBoneIndex < bones.Length && bones[comp.rootBoneIndex] != null)
                renderer.rootBone = bones[comp.rootBoneIndex];
            else
            {
                foreach (var bone in bones)
                {
                    if (bone == null) continue;
                    renderer.rootBone = bone;
                    break;
                }
            }
            // Mesh space changed (staged-pose bindposes): the authored local bounds are no longer reliable.
            renderer.updateWhenOffscreen = true;
            CreateLeafTailHelpers(comp, bones, report);
            NormalizeTargetEquivalentBoneNames(renderer, bones, targetInstance, assetInstanceRoot, newArmatureRoot, report);
            RefreshMeshBindposes(renderer, bones, report);
            ValidateMaterializedArmature(sourceBones, bones, renderer, report);
            RebindArmatureComponentReferences(request, targetInstance, assetInstanceRoot,
                renderer, oldBones, oldRootBone, bones, newArmatureRoot, comp, report);
            RemoveTransientDebugObjects(assetInstanceRoot, report);
            RemoveReplacedAssetArmature(request, targetInstance, assetInstanceRoot, renderer, oldBones, oldRootBone, bones, newArmatureRoot, report);
            RemoveUnusedArmatureContainers(assetInstanceRoot, newArmatureRoot, renderer, bones, report);
            newArmatureRoot.name = UniqueChildName(assetInstanceRoot, "Armature", newArmatureRoot);
            ValidateFinalArmatureHierarchy(assetInstanceRoot, renderer, newArmatureRoot, bones, report);
            report.Info("armature-rebuilt", $"Built a new clothing armature with {bones.Length - missing}/{bones.Length} resolved bone(s).");
            return missing == 0;
        }

        private static void CreateLeafTailHelpers(ReFitComputation comp, Transform[] bones, ReFitReport report)
        {
            if (comp?.leafTailHints == null || bones == null) return;

            int created = 0;
            foreach (var hint in comp.leafTailHints)
            {
                if (hint == null || hint.boneIndex < 0 || hint.boneIndex >= bones.Length) continue;
                var parent = bones[hint.boneIndex];
                if (parent == null || hint.localPosition.sqrMagnitude < 1e-8f) continue;
                var existing = parent.Find(hint.name);
                if (existing != null)
                    Undo.DestroyObjectImmediate(existing.gameObject);

                var helper = new GameObject(string.IsNullOrEmpty(hint.name) ? "__ReFitLeafTail" : hint.name).transform;
                Undo.RegisterCreatedObjectUndo(helper.gameObject, "ReFit leaf tail helper");
                helper.SetParent(parent, false);
                helper.localPosition = hint.localPosition;
                helper.localRotation = Quaternion.identity;
                helper.localScale = Vector3.one;
                created++;
            }

            if (created > 0)
                report.Info("leaf-tail-helpers-created",
                    $"Created {created} non-deforming leaf-tail helper(s) under rebuilt clothing bones.");
        }

        private static void NormalizeTargetEquivalentBoneNames(SkinnedMeshRenderer renderer, Transform[] bones,
            GameObject targetInstance, Transform assetInstanceRoot, Transform newArmatureRoot, ReFitReport report)
        {
            if (renderer == null || targetInstance == null || newArmatureRoot == null)
                return;

            var targetHumanIndex = HumanoidBoneMapper.BuildHumanoidBoneIndex(targetInstance.transform, null, assetInstanceRoot);
            if (targetHumanIndex == null || targetHumanIndex.Count == 0)
                return;

            var rendererBones = new HashSet<Transform>();
            if (bones != null)
            {
                foreach (var bone in bones)
                    if (bone != null)
                        rendererBones.Add(bone);
            }

            var candidates = new List<TargetEquivalentBone>();
            var candidatesByHuman = new Dictionary<HumanBodyBones, List<TargetEquivalentBone>>();
            var candidateByTarget = new Dictionary<Transform, TargetEquivalentBone>();
            var armatureTransforms = newArmatureRoot.GetComponentsInChildren<Transform>(true);

            foreach (var bone in armatureTransforms)
            {
                if (bone == null || bone == newArmatureRoot)
                    continue;
                if (!BoneNames.TryInferHumanoid(bone.name, out var humanBone))
                    continue;
                if (!targetHumanIndex.TryGetValue(humanBone, out var targetBone) || targetBone == null)
                    continue;

                var candidate = new TargetEquivalentBone(bone, targetBone);
                candidates.Add(candidate);
                if (!candidatesByHuman.TryGetValue(humanBone, out var group))
                {
                    group = new List<TargetEquivalentBone>();
                    candidatesByHuman[humanBone] = group;
                }
                group.Add(candidate);
            }

            foreach (var group in candidatesByHuman.Values)
            {
                TargetEquivalentBone? selected = null;
                foreach (var rendererCandidate in group)
                {
                    if (!rendererBones.Contains(rendererCandidate.bone))
                        continue;
                    if (selected.HasValue)
                    {
                        selected = null;
                        break;
                    }
                    selected = rendererCandidate;
                }

                if (!selected.HasValue && group.Count == 1)
                    selected = group[0];
                if (!selected.HasValue)
                    continue;

                var candidate = selected.Value;
                if (!candidateByTarget.ContainsKey(candidate.target))
                    candidateByTarget[candidate.target] = candidate;
            }

            int renamed = 0;
            int reparented = 0;
            foreach (var candidate in candidates)
            {
                if (!candidateByTarget.TryGetValue(candidate.target, out var unique) || unique.bone != candidate.bone)
                    continue;

                if (!string.Equals(candidate.bone.name, candidate.target.name, System.StringComparison.Ordinal))
                {
                    Undo.RecordObject(candidate.bone.gameObject, "ReFit normalize target bone name");
                    candidate.bone.name = candidate.target.name;
                    renamed++;
                }

                var parent = FindMaterializedTargetAncestor(candidate.target.parent, candidateByTarget);
                if (parent != null && candidate.bone.parent != parent)
                {
                    var bone = candidate.bone;
                    Vector3 position = bone.position, lossyScale = bone.lossyScale;
                    var rotation = bone.rotation;
                    // A bone of the scene: moved with Undo (a plain SetParent is not undone).
                    Undo.SetTransformParent(bone, parent, "ReFit normalize target bone parent");
                    Undo.RecordObject(bone, "ReFit normalize target bone parent");
                    bone.SetPositionAndRotation(position, rotation);
                    bone.localScale = DivideScale(lossyScale, parent.lossyScale);
                    reparented++;
                }
            }

            if (renamed > 0 || reparented > 0)
                report.Info("armature-target-equivalent-bones-normalized",
                    $"Normalized {renamed} target-equivalent bone name(s) and {reparented} parent link(s) for exact armature-link traversal.");
        }

        private static Transform FindMaterializedTargetAncestor(Transform target,
            Dictionary<Transform, TargetEquivalentBone> candidateByTarget)
        {
            var current = target;
            while (current != null)
            {
                if (candidateByTarget != null &&
                    candidateByTarget.TryGetValue(current, out var candidate) &&
                    candidate.bone != null)
                    return candidate.bone;
                current = current.parent;
            }
            return null;
        }

        private static Transform[] ResolveBoneBlueprints(ReFitRequest request, ReFitComputation comp,
            GameObject targetInstance, Transform assetInstanceRoot, ReFitReport report, out int missing)
        {
            missing = 0;
            var sources = new Transform[comp.bones != null ? comp.bones.Length : 0];
            var missingDetails = new List<string>();
            for (int i = 0; i < sources.Length; i++)
            {
                var boneRef = comp.bones[i];
                if (boneRef == null)
                {
                    missing++;
                    if (missingDetails.Count < 16)
                        missingDetails.Add($"{i}: <null bone ref>");
                    continue;
                }

                switch (boneRef.origin)
                {
                    case ReFitBoneOrigin.Target:
                        sources[i] = targetInstance != null ? ReFitUtility.ResolvePath(targetInstance.transform, boneRef.path) : null;
                        break;
                    case ReFitBoneOrigin.Asset:
                        sources[i] = ReFitUtility.ResolvePath(assetInstanceRoot, boneRef.path);
                        break;
                    case ReFitBoneOrigin.SourceAvatar:
                        sources[i] = request?.sourceAvatar != null ? ReFitUtility.ResolvePath(request.sourceAvatar.transform, boneRef.path) : null;
                        break;
                }
                if (sources[i] == null)
                {
                    missing++;
                    if (missingDetails.Count < 16)
                    {
                        var name = string.IsNullOrEmpty(boneRef.name) ? "<unnamed>" : boneRef.name;
                        missingDetails.Add($"{i}: name='{name}', origin={boneRef.origin}, path={FormatPath(boneRef.path)}");
                    }
                }
            }
            if (missingDetails.Count > 0)
            {
                var suffix = missing > missingDetails.Count ? $" (+{missing - missingDetails.Count} more)" : string.Empty;
                report.Warn("bones-missing-detail", "Missing bone blueprint refs: " + string.Join("; ", missingDetails.ToArray()) + suffix + ".");
            }
            return sources;
        }

        private static string FormatPath(int[] path)
        {
            return path == null || path.Length == 0 ? "<root>" : string.Join("/", path);
        }

        private static Transform CreateMaterializedArmature(Transform assetInstanceRoot)
        {
            var root = new GameObject("__ReFit_NewArmature").transform;
            Undo.RegisterCreatedObjectUndo(root.gameObject, "ReFit rebuilt armature");
            root.SetParent(assetInstanceRoot, false);
            root.localPosition = Vector3.zero;
            root.localRotation = Quaternion.identity;
            root.localScale = Vector3.one;
            return root;
        }

        private static Transform[] MaterializeBonePlan(ReFitComputation comp, Transform[] sourceBones,
            GameObject targetInstance, Transform assetInstanceRoot, Transform newArmatureRoot, ReFitReport report)
        {
            var bones = new Transform[sourceBones != null ? sourceBones.Length : 0];
            var sourceToNew = new Dictionary<Transform, Transform>();
            var placements = new MaterializedBonePlacement[bones.Length];

            for (int i = 0; i < bones.Length; i++)
            {
                var source = sourceBones[i];
                if (source == null) continue;
                var proxy = new GameObject(source.name).transform;
                proxy.SetParent(newArmatureRoot, false);
                bones[i] = proxy;
                if (!sourceToNew.ContainsKey(source)) sourceToNew[source] = proxy;
            }

            BuildMaterializedSemanticLookup(sourceToNew, out var materializedByName, out var materializedByHumanBone);
            var placementParents = BuildPlacementParentMap(comp, sourceBones, sourceToNew, targetInstance, report);
            for (int i = 0; i < bones.Length; i++)
            {
                var source = sourceBones[i];
                var proxy = bones[i];
                if (source == null || proxy == null) continue;

                var parent = FindMaterializedParent(source, sourceToNew);
                if (parent == null && placementParents.TryGetValue(i, out var placedParent))
                    parent = placedParent;
                if (parent == null)
                    parent = FindEquivalentMaterializedParent(source, materializedByName, materializedByHumanBone);
                if (parent == null)
                    parent = newArmatureRoot;

                SetWorldTransform(proxy, newArmatureRoot, source.position, source.rotation, source.lossyScale);
                placements[i] = new MaterializedBonePlacement(proxy, parent, source.lossyScale);
            }

            var order = new List<int>();
            for (int i = 0; i < placements.Length; i++)
                if (placements[i].proxy != null)
                    order.Add(i);
            order.Sort((a, b) => DesiredParentDepth(placements[a].parent, newArmatureRoot)
                .CompareTo(DesiredParentDepth(placements[b].parent, newArmatureRoot)));

            foreach (var i in order)
            {
                var placement = placements[i];
                ReparentPreservingWorld(placement.proxy, placement.parent, placement.lossyScale);
            }

            return bones;
        }

        private static void BuildMaterializedSemanticLookup(Dictionary<Transform, Transform> sourceToNew,
            out Dictionary<string, Transform> materializedByName,
            out Dictionary<HumanBodyBones, Transform> materializedByHumanBone)
        {
            materializedByName = new Dictionary<string, Transform>();
            materializedByHumanBone = new Dictionary<HumanBodyBones, Transform>();
            if (sourceToNew == null) return;

            foreach (var kv in sourceToNew)
            {
                var source = kv.Key;
                var proxy = kv.Value;
                if (source == null || proxy == null) continue;

                AddUnique(materializedByName, BoneNames.Normalize(source.name), proxy);
                if (BoneNames.TryInferHumanoid(source.name, out var humanBone))
                    AddUnique(materializedByHumanBone, humanBone, proxy);
            }
        }

        private static void AddUnique<TKey>(Dictionary<TKey, Transform> map, TKey key, Transform value)
        {
            if (map == null || value == null) return;
            if (map.TryGetValue(key, out var existing))
            {
                if (existing != value)
                    map[key] = null;
                return;
            }
            map[key] = value;
        }

        private static Dictionary<int, Transform> BuildPlacementParentMap(ReFitComputation comp, Transform[] sourceBones,
            Dictionary<Transform, Transform> sourceToNew, GameObject targetInstance, ReFitReport report)
        {
            var result = new Dictionary<int, Transform>();
            if (comp.keptPlacements == null || targetInstance == null) return result;

            foreach (var placement in comp.keptPlacements)
            {
                var targetParent = ReFitUtility.ResolvePath(targetInstance.transform, placement.targetParentPath);
                if (targetParent == null)
                {
                    report.Warn("kept-parent-missing", "Could not resolve the target parent of a preserved clothing bone.");
                    continue;
                }
                if (TryFindMaterializedAncestor(targetParent, sourceToNew, out var proxyParent))
                    result[placement.boneIndex] = proxyParent;
            }
            return result;
        }

        private static bool TryFindMaterializedAncestor(Transform source, Dictionary<Transform, Transform> sourceToNew,
            out Transform proxy)
        {
            while (source != null)
            {
                if (sourceToNew.TryGetValue(source, out proxy))
                    return true;
                source = source.parent;
            }
            proxy = null;
            return false;
        }

        private static Transform FindEquivalentMaterializedParent(Transform source,
            Dictionary<string, Transform> materializedByName,
            Dictionary<HumanBodyBones, Transform> materializedByHumanBone)
        {
            var parent = source != null ? source.parent : null;
            while (parent != null)
            {
                if (BoneNames.TryInferHumanoid(parent.name, out var humanBone) &&
                    materializedByHumanBone != null &&
                    materializedByHumanBone.TryGetValue(humanBone, out var humanParent) &&
                    humanParent != null)
                    return humanParent;

                if (materializedByName != null &&
                    materializedByName.TryGetValue(BoneNames.Normalize(parent.name), out var namedParent) &&
                    namedParent != null)
                    return namedParent;

                parent = parent.parent;
            }
            return null;
        }

        private static Transform FindMaterializedParent(Transform source, Dictionary<Transform, Transform> sourceToNew)
        {
            var parent = source != null ? source.parent : null;
            while (parent != null)
            {
                if (sourceToNew.TryGetValue(parent, out var proxyParent))
                    return proxyParent;
                parent = parent.parent;
            }
            return null;
        }

        private static void SetWorldTransform(Transform t, Transform parent, Vector3 position,
            Quaternion rotation, Vector3 lossyScale)
        {
            t.SetParent(parent, true);
            t.position = position;
            t.rotation = rotation;
            t.localScale = DivideScale(lossyScale, t.parent != null ? t.parent.lossyScale : Vector3.one);
        }

        private static void ReparentPreservingWorld(Transform t, Transform parent, Vector3 lossyScale)
        {
            var position = t.position;
            var rotation = t.rotation;
            t.SetParent(parent, true);
            t.position = position;
            t.rotation = rotation;
            t.localScale = DivideScale(lossyScale, t.parent != null ? t.parent.lossyScale : Vector3.one);
        }

        private static int DesiredParentDepth(Transform parent, Transform stopAt)
        {
            int depth = 0;
            var current = parent;
            while (current != null && current != stopAt)
            {
                depth++;
                current = current.parent;
            }
            return depth;
        }

        private static void RefreshMeshBindposes(SkinnedMeshRenderer renderer, Transform[] bones, ReFitReport report)
        {
            var mesh = renderer != null ? renderer.sharedMesh : null;
            if (mesh == null || bones == null || bones.Length == 0) return;

            var bindposes = new Matrix4x4[bones.Length];
            var rendererLocalToWorld = renderer.transform.localToWorldMatrix;
            for (int i = 0; i < bones.Length; i++)
                bindposes[i] = bones[i] != null
                    ? bones[i].worldToLocalMatrix * rendererLocalToWorld
                    : Matrix4x4.identity;

            mesh.bindposes = bindposes;
            EditorUtility.SetDirty(mesh);
            report.Info("armature-bindposes-refreshed",
                $"Rebuilt {bindposes.Length} bindpose(s) from the final materialized clothing armature.");
        }

        private static void ValidateMaterializedArmature(Transform[] sourceBones, Transform[] bones,
            SkinnedMeshRenderer renderer, ReFitReport report)
        {
            if (sourceBones == null || bones == null || report == null) return;

            float maxPositionDrift = 0f;
            float maxRotationDrift = 0f;
            int worstPosition = -1;
            int worstRotation = -1;
            for (int i = 0; i < bones.Length && i < sourceBones.Length; i++)
            {
                var source = sourceBones[i];
                var bone = bones[i];
                if (source == null || bone == null) continue;
                var positionDrift = Vector3.Distance(source.position, bone.position);
                if (positionDrift > maxPositionDrift)
                {
                    maxPositionDrift = positionDrift;
                    worstPosition = i;
                }

                var rotationDrift = Quaternion.Angle(source.rotation, bone.rotation);
                if (rotationDrift > maxRotationDrift)
                {
                    maxRotationDrift = rotationDrift;
                    worstRotation = i;
                }
            }

            var mesh = renderer != null ? renderer.sharedMesh : null;
            float maxBindposeDrift = 0f;
            int worstBindpose = -1;
            if (renderer != null && mesh != null && mesh.bindposes != null && mesh.bindposes.Length == bones.Length)
            {
                var rendererLocalToWorld = renderer.transform.localToWorldMatrix;
                var bindposes = mesh.bindposes;
                for (int i = 0; i < bones.Length; i++)
                {
                    if (bones[i] == null) continue;
                    var expected = bones[i].worldToLocalMatrix * rendererLocalToWorld;
                    var drift = MatrixMaxAbsDelta(bindposes[i], expected);
                    if (drift > maxBindposeDrift)
                    {
                        maxBindposeDrift = drift;
                        worstBindpose = i;
                    }
                }
            }

            float maxLengthRatio = 0f;
            float maxLength = 0f;
            int worstLength = -1;
            var boneToIndex = new Dictionary<Transform, int>();
            for (int i = 0; i < bones.Length; i++)
                if (bones[i] != null && !boneToIndex.ContainsKey(bones[i]))
                    boneToIndex[bones[i]] = i;

            for (int i = 0; i < bones.Length && i < sourceBones.Length; i++)
            {
                var bone = bones[i];
                var source = sourceBones[i];
                if (bone == null || source == null || bone.parent == null) continue;
                if (!boneToIndex.TryGetValue(bone.parent, out var parentIndex)) continue;
                if (parentIndex < 0 || parentIndex >= sourceBones.Length || sourceBones[parentIndex] == null) continue;

                var actual = Vector3.Distance(bone.position, bone.parent.position);
                var expected = Vector3.Distance(source.position, sourceBones[parentIndex].position);
                var ratio = expected > 1e-5f ? actual / expected : actual;
                if (actual > maxLength)
                    maxLength = actual;
                if (ratio > maxLengthRatio)
                {
                    maxLengthRatio = ratio;
                    worstLength = i;
                }
            }

            report.Info("armature-validation",
                $"Materialized armature validation: maxPositionDrift={maxPositionDrift * 1000f:0.###}mm" +
                $" ({BoneLabel(bones, worstPosition)}), maxRotationDrift={maxRotationDrift:0.###}deg" +
                $" ({BoneLabel(bones, worstRotation)}), maxBindposeDrift={maxBindposeDrift:0.######}" +
                $" ({BoneLabel(bones, worstBindpose)}), maxBoneLength={maxLength:0.###}m" +
                $" ({BoneLabel(bones, worstLength)}), maxLengthRatio={maxLengthRatio:0.###}.");

            if (maxPositionDrift > 0.01f || maxRotationDrift > 1f)
                report.Error("armature-placement-invalid",
                    $"The rebuilt armature does not match its source blueprint. Worst position drift: {maxPositionDrift * 1000f:0.###}mm at {BoneLabel(bones, worstPosition)}; " +
                    $"worst rotation drift: {maxRotationDrift:0.###}deg at {BoneLabel(bones, worstRotation)}.");

            if (maxBindposeDrift > 0.0001f)
                report.Error("armature-bindpose-invalid",
                    $"The rebuilt armature bindposes do not match the final bone transforms. Worst matrix drift: {maxBindposeDrift:0.######} at {BoneLabel(bones, worstBindpose)}.");

            if (maxLengthRatio > 4f && maxLength > 0.1f)
                report.Warn("armature-length-suspicious",
                    $"A rebuilt bone span is much longer than its blueprint. Worst ratio: {maxLengthRatio:0.###} at {BoneLabel(bones, worstLength)}.");
        }

        private static void RebindArmatureComponentReferences(ReFitRequest request, GameObject targetInstance,
            Transform assetInstanceRoot, SkinnedMeshRenderer renderer, Transform[] oldBones, Transform oldRootBone, Transform[] newBones,
            Transform newArmatureRoot, ReFitComputation comp, ReFitReport report)
        {
            if (assetInstanceRoot == null || comp == null || !comp.armatureReplaced || newBones == null)
                return;

            var transformMap = BuildOldToNewBoneMap(oldBones, oldRootBone, newBones, comp);

            var roots = new List<Transform>();
            AddUniqueRoot(roots, assetInstanceRoot);
            if (targetInstance != null)
                AddUniqueRoot(roots, targetInstance.transform);

            var scanned = new HashSet<Component>();
            var stats = new ComponentReferenceRebindStats();
            var unresolved = new List<string>();
            int sharedPhysBones = 0;
            if (transformMap.Count > 0)
            {
                var staleArmatureRoots = CollectMappedOldArmatureRoots(transformMap, assetInstanceRoot);
                foreach (var root in roots)
                {
                    if (root == null) continue;
                    var components = root.GetComponentsInChildren<Component>(true);
                    foreach (var component in components)
                    {
                        if (component == null || component is Transform || !scanned.Add(component)) continue;
                        if (IsInsideAnyRoot(component.transform, staleArmatureRoots)) continue;
                        if (IsVrcfuryArmatureLinkComponent(component)) continue;
                        // The outfit's other parts keep their bones: their meshes are bound to them (bindposes), and moved onto
                        // the rebuilt bones they would bend wherever the two skeletons differ.
                        if (component is SkinnedMeshRenderer other && other != renderer) continue;
                        // A PhysBone of a chain the outfit's other parts are skinned to keeps moving it, and the rebuilt chain
                        // gets one of its own on the rebuilt armature (gone with it on a reset), as an Armature Link does:
                        // moved, the other parts' chain would stop moving.
                        if (newArmatureRoot != null && SimulatesSharedChain(component, transformMap, renderer, assetInstanceRoot))
                        {
                            var own = CopyComponentTo(component, newArmatureRoot.gameObject);
                            if (own != null)
                            {
                                scanned.Add(own);
                                RebindComponentReferences(own, transformMap, newArmatureRoot, report, ref stats, unresolved);
                                sharedPhysBones++;
                                continue;
                            }
                        }
                        RebindComponentReferences(component, transformMap, newArmatureRoot, report, ref stats, unresolved);
                    }
                }
            }

            var repairedVrcfuryLinks = RepairVrcfuryArmatureLinks(roots, assetInstanceRoot, renderer,
                transformMap, newArmatureRoot, report);

            if (stats.propertiesRebound > 0 || stats.helperTransformsCreated > 0)
                report.Info("component-bone-references-rebound",
                    $"Rebound {stats.propertiesRebound} serialized bone reference(s) across {stats.componentsChanged}/{stats.componentsScanned} component(s)" +
                    (stats.helperTransformsCreated > 0 ? $", creating {stats.helperTransformsCreated} helper transform(s)." : "."));

            if (repairedVrcfuryLinks > 0)
                report.Info("vrcfury-armature-link-repaired",
                    $"Repaired {repairedVrcfuryLinks} VRCFury Armature Link component(s) to use the rebuilt clothing armature.");

            if (sharedPhysBones > 0)
                report.Info("physbone-shared-chain-kept",
                    $"Kept {sharedPhysBones} PhysBone(s) on the chains the outfit's other parts are skinned to, and gave the rebuilt armature a copy of each.");

            if (unresolved.Count > 0)
            {
                var suffix = stats.unresolvedReferences > unresolved.Count ? $" (+{stats.unresolvedReferences - unresolved.Count} more)" : string.Empty;
                report.Warn("component-bone-references-unresolved",
                    "Some serialized old-armature references could not be rebound: " + string.Join("; ", unresolved.ToArray()) + suffix + ".");
            }
        }

        private static Dictionary<Transform, Transform> BuildOldToNewBoneMap(Transform[] oldBones,
            Transform oldRootBone, Transform[] newBones, ReFitComputation comp)
        {
            var map = new Dictionary<Transform, Transform>();
            var remap = comp.assetBoneToNewBoneIndices;
            if (oldBones != null && remap != null)
            {
                int count = Mathf.Min(oldBones.Length, remap.Length);
                for (int i = 0; i < count; i++)
                {
                    var oldBone = oldBones[i];
                    int newIndex = remap[i];
                    if (oldBone == null || newIndex < 0 || newIndex >= newBones.Length || newBones[newIndex] == null)
                        continue;
                    map[oldBone] = newBones[newIndex];
                }
            }

            if (oldRootBone != null && !map.ContainsKey(oldRootBone) &&
                comp.rootBoneIndex >= 0 && comp.rootBoneIndex < newBones.Length && newBones[comp.rootBoneIndex] != null)
                map[oldRootBone] = newBones[comp.rootBoneIndex];

            return map;
        }

        private static int RepairVrcfuryArmatureLinks(List<Transform> roots, Transform assetInstanceRoot,
            SkinnedMeshRenderer renderer, Dictionary<Transform, Transform> transformMap,
            Transform newArmatureRoot, ReFitReport report)
        {
            if (roots == null || assetInstanceRoot == null || newArmatureRoot == null)
                return 0;

            int repaired = 0;
            var scanned = new HashSet<Component>();
            foreach (var root in roots)
            {
                if (root == null) continue;
                var components = root.GetComponentsInChildren<Component>(true);
                foreach (var component in components)
                {
                    if (component == null || !scanned.Add(component)) continue;
                    if (!TryGetVrcfuryArmatureLinkContent(component, out var serialized, out var content))
                        continue;

                    var propBone = content.FindPropertyRelative("propBone");
                    if (propBone == null || propBone.propertyType != SerializedPropertyType.ObjectReference)
                        continue;

                    var currentObject = propBone.objectReferenceValue as GameObject;
                    var current = currentObject != null ? currentObject.transform : null;
                    if (!ShouldRepairVrcfuryArmatureLink(component, current, assetInstanceRoot, newArmatureRoot, transformMap))
                        continue;
                    // A link merging another part's armature (one an earlier refit rebuilt) is that part's.
                    if (current != null && transformMap != null && transformMap.Count > 0 &&
                        !transformMap.Keys.Any(old => old != null && old.IsChildOf(current)) && !current.IsChildOf(newArmatureRoot))
                        continue;

                    var replacement = ResolveVrcfuryLinkFrom(current, renderer, transformMap, newArmatureRoot);
                    if (replacement == null)
                    {
                        report?.Warn("vrcfury-armature-link-unresolved",
                            $"Could not find a rebuilt Link From bone for VRCFury Armature Link at '{HierarchyPath(component.transform)}'.");
                        continue;
                    }

                    // Other parts of the outfit are still skinned to the armature this link merges: it stays theirs, and the
                    // rebuilt armature gets a link of its own (VRCFury merges every linked armature).
                    if (current != null && current != replacement.transform && newArmatureRoot != null &&
                        OtherRenderersUse(current, renderer, assetInstanceRoot))
                    {
                        var own = CopyComponentTo(component, newArmatureRoot.gameObject);
                        if (own != null && TryGetVrcfuryArmatureLinkContent(own, out var ownSerialized, out var ownContent))
                        {
                            ownContent.FindPropertyRelative("propBone").objectReferenceValue = replacement.gameObject;
                            ConfigureRebuiltLink(ownContent);
                            ownSerialized.ApplyModifiedPropertiesWithoutUndo();
                            report?.Info("vrcfury-armature-link-added",
                                $"Gave the rebuilt armature its own VRCFury Armature Link: '{HierarchyPath(component.transform)}' still links the armature the outfit's other parts use.");
                            repaired++;
                        }
                        continue;
                    }

                    Undo.RecordObject(component, "ReFit repair VRCFury Armature Link");
                    bool changed = false;
                    if (currentObject != replacement.gameObject)
                    {
                        resetJournal?.RecordProperty(propBone);
                        propBone.objectReferenceValue = replacement.gameObject;
                        changed = true;
                    }

                    changed |= ConfigureRebuiltLink(content);
                    if (!changed) continue;

                    serialized.ApplyModifiedProperties();
                    EditorUtility.SetDirty(component);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(component);
                    repaired++;
                }
            }
            return repaired;
        }

        private const string PhysBoneType = "VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBone";

        // A PhysBone whose chain (its root transform, rebuilt for the refitted mesh) another part of the outfit is skinned to.
        private static bool SimulatesSharedChain(Component component, Dictionary<Transform, Transform> transformMap,
            SkinnedMeshRenderer refitted, Transform outfitRoot)
        {
            if (component == null || component.GetType().FullName != PhysBoneType) return false;
            var root = new SerializedObject(component).FindProperty("rootTransform");
            var chain = root != null && root.propertyType == SerializedPropertyType.ObjectReference ? root.objectReferenceValue as Transform : null;
            return chain != null && transformMap.ContainsKey(chain) && OtherRenderersUse(chain, refitted, outfitRoot);
        }

        // A renderer of the outfit other than the refitted one is skinned to bones under (or at) the linked bone.
        private static bool OtherRenderersUse(Transform linked, SkinnedMeshRenderer refitted, Transform outfitRoot)
        {
            if (linked == null || outfitRoot == null) return false;
            foreach (var other in outfitRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (other == refitted || IsTransientDebugObject(other.transform)) continue;
                if (other.rootBone != null && other.rootBone.IsChildOf(linked)) return true;
                foreach (var bone in other.bones)
                    if (bone != null && bone.IsChildOf(linked)) return true;
            }
            return false;
        }

        // An undoable copy of a component added to another object (the copy belongs to that object's lifetime). Copied
        // directly, not through the component clipboard: the component the user copied stays there to paste.
        private static Component CopyComponentTo(Component component, GameObject target)
        {
            if (component == null || target == null) return null;
            var copy = Undo.AddComponent(target, component.GetType());
            if (copy == null) return null;
            EditorUtility.CopySerialized(component, copy);
            return copy;
        }

        // The link settings for an armature ReFit rebuilt in the target pose: VRCFury merges it as it is, without aligning it.
        private static bool ConfigureRebuiltLink(SerializedProperty content)
        {
            bool changed = SetBool(content, "recursive", true);
            // ReFit has already rebuilt the clothing armature into the target pose.
            // VRCFury should merge/rewrite skins from that pose, not pre-align the
            // clothing bones and preserve the aligned deformation.
            changed |= SetBool(content, "alignPosition", false);
            changed |= SetBool(content, "alignRotation", false);
            changed |= SetBool(content, "alignScale", false);
            changed |= SetBool(content, "autoScaleFactor", false);
            changed |= SetBool(content, "scalingFactorPowersOf10Only", false);
            changed |= SetFloat(content, "skinRewriteScalingFactor", 1f);
            changed |= SetInt(content, "version", 7);
            return changed;
        }

        private static bool IsVrcfuryArmatureLinkComponent(Component component)
        {
            if (component == null || component.GetType().FullName != "VF.Model.VRCFury")
                return false;

            try
            {
                var serialized = new SerializedObject(component);
                var content = serialized.FindProperty("content");
                return IsArmatureLinkContent(content);
            }
            catch
            {
                return false;
            }
        }

        private static bool TryGetVrcfuryArmatureLinkContent(Component component,
            out SerializedObject serialized, out SerializedProperty content)
        {
            serialized = null;
            content = null;
            if (component == null || component.GetType().FullName != "VF.Model.VRCFury")
                return false;

            try
            {
                serialized = new SerializedObject(component);
                content = serialized.FindProperty("content");
                return IsArmatureLinkContent(content);
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"[ReFit] Could not inspect VRCFury component at '{HierarchyPath(component.transform)}': {ex.Message}");
                return false;
            }
        }

        private static bool IsArmatureLinkContent(SerializedProperty content)
        {
            return content != null &&
                   content.propertyType == SerializedPropertyType.ManagedReference &&
                   !string.IsNullOrEmpty(content.managedReferenceFullTypename) &&
                   content.managedReferenceFullTypename.Contains("VF.Model.Feature.ArmatureLink");
        }

        private static bool ShouldRepairVrcfuryArmatureLink(Component component, Transform current,
            Transform assetInstanceRoot, Transform newArmatureRoot, Dictionary<Transform, Transform> transformMap)
        {
            if (component == null || assetInstanceRoot == null || newArmatureRoot == null)
                return false;

            if (component.transform == assetInstanceRoot)
                return true;
            if (current == null)
                return component.transform.IsChildOf(assetInstanceRoot);
            if (current.IsChildOf(newArmatureRoot))
                return true;
            if (transformMap != null && IsInsideMappedOldArmature(current, transformMap))
                return true;
            return current.IsChildOf(assetInstanceRoot);
        }

        private static Transform ResolveVrcfuryLinkFrom(Transform current, SkinnedMeshRenderer renderer,
            Dictionary<Transform, Transform> transformMap, Transform newArmatureRoot)
        {
            if (current != null)
            {
                if (newArmatureRoot != null && current.IsChildOf(newArmatureRoot))
                    return current;
                if (transformMap != null && transformMap.TryGetValue(current, out var mapped) && mapped != null)
                    return mapped;
            }

            if (renderer != null && renderer.rootBone != null &&
                (newArmatureRoot == null || renderer.rootBone.IsChildOf(newArmatureRoot)))
                return renderer.rootBone;

            if (newArmatureRoot == null)
                return null;

            var hips = newArmatureRoot.Find("Hips");
            if (hips != null) return hips;
            return newArmatureRoot.childCount > 0 ? newArmatureRoot.GetChild(0) : newArmatureRoot;
        }

        private static bool SetBool(SerializedProperty parent, string name, bool value)
        {
            var prop = parent?.FindPropertyRelative(name);
            if (prop == null || prop.propertyType != SerializedPropertyType.Boolean || prop.boolValue == value)
                return false;
            resetJournal?.RecordProperty(prop);
            prop.boolValue = value;
            return true;
        }

        private static bool SetFloat(SerializedProperty parent, string name, float value)
        {
            var prop = parent?.FindPropertyRelative(name);
            if (prop == null || prop.propertyType != SerializedPropertyType.Float ||
                Mathf.Approximately(prop.floatValue, value))
                return false;
            resetJournal?.RecordProperty(prop);
            prop.floatValue = value;
            return true;
        }

        private static bool SetInt(SerializedProperty parent, string name, int value)
        {
            var prop = parent?.FindPropertyRelative(name);
            if (prop == null || prop.propertyType != SerializedPropertyType.Integer || prop.intValue == value)
                return false;
            resetJournal?.RecordProperty(prop);
            prop.intValue = value;
            return true;
        }

        private static void RebindComponentReferences(Component component, Dictionary<Transform, Transform> transformMap,
            Transform newArmatureRoot, ReFitReport report, ref ComponentReferenceRebindStats stats, List<string> unresolved)
        {
            stats.componentsScanned++;
            SerializedObject serialized;
            try
            {
                serialized = new SerializedObject(component);
            }
            catch (System.Exception ex)
            {
                report?.Warn("component-reference-scan-failed",
                    $"Could not inspect serialized references on '{component.GetType().Name}' at '{HierarchyPath(component.transform)}': {ex.Message}");
                return;
            }

            bool changed = false;
            bool undoRecorded = false;
            var iterator = serialized.GetIterator();
            bool enterChildren = true;
            while (iterator.Next(enterChildren))
            {
                enterChildren = true;
                if (iterator.propertyType != SerializedPropertyType.ObjectReference)
                    continue;
                if (ShouldSkipObjectReferenceProperty(iterator.propertyPath))
                    continue;

                var value = iterator.objectReferenceValue;
                if (!TryGetReferencedTransform(value, out var oldTransform, out var referenceWasGameObject))
                    continue;

                if (!TryResolveReplacementTransform(oldTransform, transformMap, newArmatureRoot,
                        ref stats, out var replacement))
                {
                    if (IsInsideMappedOldArmature(oldTransform, transformMap))
                    {
                        stats.unresolvedReferences++;
                        if (unresolved.Count < 12)
                            unresolved.Add($"{component.GetType().Name}.{iterator.propertyPath} -> {HierarchyPath(oldTransform)}");
                    }
                    continue;
                }

                var replacementObject = referenceWasGameObject
                    ? (Object)replacement.gameObject
                    : replacement;
                if (replacementObject == null || iterator.objectReferenceValue == replacementObject)
                    continue;

                if (!undoRecorded)
                {
                    Undo.RecordObject(component, "ReFit rebind component bone references");
                    undoRecorded = true;
                }
                resetJournal?.RecordProperty(iterator);
                iterator.objectReferenceValue = replacementObject;
                stats.propertiesRebound++;
                changed = true;
            }

            if (!changed) return;

            serialized.ApplyModifiedProperties();
            EditorUtility.SetDirty(component);
            PrefabUtility.RecordPrefabInstancePropertyModifications(component);
            stats.componentsChanged++;
        }

        private static bool TryGetReferencedTransform(Object value, out Transform transform, out bool isGameObject)
        {
            if (value is Transform t)
            {
                transform = t;
                isGameObject = false;
                return true;
            }
            if (value is GameObject go)
            {
                transform = go.transform;
                isGameObject = true;
                return transform != null;
            }

            transform = null;
            isGameObject = false;
            return false;
        }

        private static bool TryResolveReplacementTransform(Transform oldTransform,
            Dictionary<Transform, Transform> transformMap, Transform newArmatureRoot,
            ref ComponentReferenceRebindStats stats, out Transform replacement)
        {
            replacement = null;
            if (oldTransform == null || transformMap == null)
                return false;

            if (transformMap.TryGetValue(oldTransform, out replacement) && replacement != null)
                return true;

            var chain = new List<Transform>();
            var current = oldTransform;
            while (current != null)
            {
                if (transformMap.TryGetValue(current, out var mappedAncestor) && mappedAncestor != null)
                {
                    replacement = mappedAncestor;
                    for (int i = chain.Count - 1; i >= 0; i--)
                        replacement = MaterializeReferencedHelper(chain[i], replacement, transformMap, newArmatureRoot, ref stats);
                    return replacement != null;
                }

                chain.Add(current);
                current = current.parent;
            }

            return false;
        }

        private static Transform MaterializeReferencedHelper(Transform oldTransform, Transform parent,
            Dictionary<Transform, Transform> transformMap, Transform newArmatureRoot,
            ref ComponentReferenceRebindStats stats)
        {
            if (oldTransform == null || parent == null)
                return null;
            if (transformMap.TryGetValue(oldTransform, out var existingMapped) && existingMapped != null)
                return existingMapped;

            var existing = FindExistingEquivalentChild(parent, oldTransform);
            if (existing != null)
            {
                transformMap[oldTransform] = existing;
                return existing;
            }

            var helper = new GameObject(UniqueChildName(parent, oldTransform.name, null)).transform;
            Undo.RegisterCreatedObjectUndo(helper.gameObject, "ReFit component bone reference helper");
            helper.SetParent(parent, false);
            helper.localPosition = oldTransform.localPosition;
            helper.localRotation = oldTransform.localRotation;
            helper.localScale = oldTransform.localScale;
            if (newArmatureRoot != null)
                helper.gameObject.hideFlags = newArmatureRoot.gameObject.hideFlags;
            transformMap[oldTransform] = helper;
            stats.helperTransformsCreated++;
            return helper;
        }

        private static List<Transform> CollectMappedOldArmatureRoots(Dictionary<Transform, Transform> transformMap,
            Transform assetInstanceRoot)
        {
            var roots = new List<Transform>();
            if (transformMap == null || assetInstanceRoot == null) return roots;

            foreach (var oldTransform in transformMap.Keys)
            {
                if (oldTransform == null || !oldTransform.IsChildOf(assetInstanceRoot))
                    continue;

                var root = oldTransform;
                while (root.parent != null && root.parent != assetInstanceRoot &&
                       root.parent.IsChildOf(assetInstanceRoot) &&
                       (HasOnlyTransform(root.parent) || IsArmatureContainerTransform(root.parent)))
                    root = root.parent;

                bool hasAncestor = false;
                for (int i = roots.Count - 1; i >= 0; i--)
                {
                    if (root.IsChildOf(roots[i])) { hasAncestor = true; break; }
                    if (roots[i].IsChildOf(root)) roots.RemoveAt(i);
                }
                if (!hasAncestor) roots.Add(root);
            }

            return roots;
        }

        private static bool IsInsideAnyRoot(Transform transform, List<Transform> roots)
        {
            if (transform == null || roots == null) return false;
            for (int i = 0; i < roots.Count; i++)
            {
                var root = roots[i];
                if (root != null && transform.IsChildOf(root))
                    return true;
            }
            return false;
        }

        private static bool ShouldSkipObjectReferenceProperty(string propertyPath)
        {
            if (string.IsNullOrEmpty(propertyPath)) return false;
            return propertyPath == "m_GameObject" ||
                   propertyPath == "m_Script" ||
                   propertyPath == "m_CorrespondingSourceObject" ||
                   propertyPath == "m_PrefabInstance" ||
                   propertyPath == "m_PrefabAsset" ||
                   propertyPath == "m_PrefabParentObject" ||
                   propertyPath == "m_PrefabInternal" ||
                   propertyPath.EndsWith(".m_GameObject", System.StringComparison.Ordinal) ||
                   propertyPath.EndsWith(".m_Script", System.StringComparison.Ordinal) ||
                   propertyPath.EndsWith(".m_CorrespondingSourceObject", System.StringComparison.Ordinal) ||
                   propertyPath.EndsWith(".m_PrefabInstance", System.StringComparison.Ordinal) ||
                   propertyPath.EndsWith(".m_PrefabAsset", System.StringComparison.Ordinal) ||
                   propertyPath.EndsWith(".m_PrefabParentObject", System.StringComparison.Ordinal) ||
                   propertyPath.EndsWith(".m_PrefabInternal", System.StringComparison.Ordinal);
        }

        private static Transform FindExistingEquivalentChild(Transform parent, Transform oldTransform)
        {
            if (parent == null || oldTransform == null) return null;
            for (int i = 0; i < parent.childCount; i++)
            {
                var child = parent.GetChild(i);
                if (child.name != oldTransform.name) continue;
                if (Vector3.Distance(child.localPosition, oldTransform.localPosition) > 0.0001f) continue;
                if (Quaternion.Angle(child.localRotation, oldTransform.localRotation) > 0.01f) continue;
                if (Vector3.Distance(child.localScale, oldTransform.localScale) > 0.0001f) continue;
                return child;
            }
            return null;
        }

        private static bool IsInsideMappedOldArmature(Transform transform, Dictionary<Transform, Transform> transformMap)
        {
            var current = transform;
            while (current != null)
            {
                if (transformMap.ContainsKey(current))
                    return true;
                current = current.parent;
            }
            return false;
        }

        private static void AddUniqueRoot(List<Transform> roots, Transform root)
        {
            if (root == null || roots.Contains(root)) return;
            roots.Add(root);
        }

        private struct ComponentReferenceRebindStats
        {
            public int componentsScanned;
            public int componentsChanged;
            public int propertiesRebound;
            public int helperTransformsCreated;
            public int unresolvedReferences;
        }

        private static float MatrixMaxAbsDelta(Matrix4x4 a, Matrix4x4 b)
        {
            float max = 0f;
            for (int i = 0; i < 16; i++)
                max = Mathf.Max(max, Mathf.Abs(a[i] - b[i]));
            return max;
        }

        private static string BoneLabel(Transform[] bones, int index)
        {
            if (index < 0 || bones == null || index >= bones.Length || bones[index] == null)
                return "n/a";
            return $"{index}:{HierarchyPath(bones[index])}";
        }

        private static string HierarchyPath(Transform t)
        {
            if (t == null) return "null";
            var parts = new Stack<string>();
            var current = t;
            while (current != null)
            {
                parts.Push(current.name);
                current = current.parent;
            }
            return string.Join("/", parts.ToArray());
        }

        private readonly struct MaterializedBonePlacement
        {
            public readonly Transform proxy;
            public readonly Transform parent;
            public readonly Vector3 lossyScale;

            public MaterializedBonePlacement(Transform proxy, Transform parent, Vector3 lossyScale)
            {
                this.proxy = proxy;
                this.parent = parent;
                this.lossyScale = lossyScale;
            }
        }

        private readonly struct TargetEquivalentBone
        {
            public readonly Transform bone;
            public readonly Transform target;

            public TargetEquivalentBone(Transform bone, Transform target)
            {
                this.bone = bone;
                this.target = target;
            }
        }

        private static void RemoveReplacedAssetArmature(ReFitRequest request, GameObject targetInstance,
            Transform assetInstanceRoot, SkinnedMeshRenderer renderer, Transform[] oldBones, Transform oldRootBone,
            Transform[] newBones, Transform newArmatureRoot, ReFitReport report)
        {
            if (assetInstanceRoot == null || renderer == null) return;
            if (IsAvatarRoot(assetInstanceRoot, request, targetInstance)) return;

            var protectedPath = new HashSet<Transform>();
            var protectedSelf = new HashSet<Transform>();
            ProtectTransform(protectedPath, protectedSelf, newArmatureRoot, assetInstanceRoot);
            ProtectTransform(protectedPath, protectedSelf, renderer.transform, assetInstanceRoot);
            if (newBones != null)
                foreach (var bone in newBones)
                    if (bone != null && bone.IsChildOf(assetInstanceRoot))
                        ProtectTransform(protectedPath, protectedSelf, bone, assetInstanceRoot);
            foreach (var usedRenderer in assetInstanceRoot.GetComponentsInChildren<Renderer>(true))
                ProtectTransform(protectedPath, protectedSelf, usedRenderer.transform, assetInstanceRoot);
            foreach (var usedRenderer in assetInstanceRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (usedRenderer == renderer) continue;
                ProtectTransform(protectedPath, protectedSelf, usedRenderer.rootBone, assetInstanceRoot);
                var usedBones = usedRenderer.bones;
                if (usedBones == null) continue;
                foreach (var bone in usedBones)
                    ProtectTransform(protectedPath, protectedSelf, bone, assetInstanceRoot);
            }

            var candidates = new HashSet<Transform>();
            AddOldAssetBone(candidates, oldRootBone, assetInstanceRoot);
            if (oldBones != null)
                foreach (var bone in oldBones)
                    AddOldAssetBone(candidates, bone, assetInstanceRoot);
            AddUnusedLocalArmatureCandidates(candidates, assetInstanceRoot, protectedSelf);
            if (candidates.Count == 0) return;

            foreach (var keep in protectedSelf)
                candidates.Remove(keep);
            if (candidates.Count == 0) return;

            var roots = new List<Transform>();
            foreach (var candidate in candidates)
            {
                if (candidate == null || !candidate.IsChildOf(assetInstanceRoot) || protectedSelf.Contains(candidate))
                    continue;

                var root = PromoteDeletionRoot(candidate, assetInstanceRoot, protectedPath, protectedSelf);
                if (root == null || protectedSelf.Contains(root) || HasProtectedDescendant(root, protectedPath))
                    continue;

                bool hasAncestor = false;
                for (int i = roots.Count - 1; i >= 0; i--)
                {
                    if (root.IsChildOf(roots[i])) { hasAncestor = true; break; }
                    if (roots[i].IsChildOf(root)) roots.RemoveAt(i);
                }
                if (!hasAncestor) roots.Add(root);
            }

            int removed = 0;
            foreach (var root in roots)
            {
                if (root == null) continue;
                if (RemoveOrHide(root.gameObject, report)) removed++;
            }

            removed += CollapseUnusedArmatureContainers(candidates, assetInstanceRoot, protectedSelf, report);

            if (removed > 0)
                report.Info("old-armature-removed", $"Removed {removed} stale asset armature root(s) after replacing the renderer bones.");
        }

        private static int RemoveDuplicateSiblingBranches(Transform assetRoot, SkinnedMeshRenderer renderer, ReFitReport report)
        {
            if (assetRoot == null || renderer == null) return 0;

            var rendererBones = BuildRendererBoneSet(renderer);
            var otherRendererBones = BuildOtherRendererBoneSet(assetRoot, renderer);
            int removed = 0;

            foreach (var parent in assetRoot.GetComponentsInChildren<Transform>(true))
            {
                var groups = new Dictionary<string, List<Transform>>();
                for (int i = 0; i < parent.childCount; i++)
                {
                    var child = parent.GetChild(i);
                    var key = SemanticDuplicateKey(child);
                    if (string.IsNullOrEmpty(key)) continue;
                    if (!groups.TryGetValue(key, out var group))
                    {
                        group = new List<Transform>();
                        groups[key] = group;
                    }
                    group.Add(child);
                }

                foreach (var entry in groups)
                {
                    var group = entry.Value;
                    if (group.Count < 2) continue;

                    var keep = ChooseDuplicateBranchToKeep(group, renderer.rootBone, rendererBones, otherRendererBones);
                    foreach (var branch in group)
                    {
                        if (branch == keep) continue;
                        bool usedByRenderer = ContainsAny(branch, rendererBones);
                        bool usedByOtherRenderer = ContainsAny(branch, otherRendererBones);
                        if (usedByRenderer || usedByOtherRenderer)
                        {
                            report.Error("duplicate-armature-branch-used",
                                $"Duplicate '{entry.Key}' branches under '{HierarchyPath(parent)}' are still referenced by skinning; " +
                                $"kept '{HierarchyPath(keep)}' but cannot safely remove '{HierarchyPath(branch)}'.");
                            continue;
                        }

                        if (!CanDeleteTransformTree(branch))
                        {
                            report.Error("duplicate-armature-branch-has-renderer",
                                $"Duplicate branch '{HierarchyPath(branch)}' contains renderable content and is not referenced by skinning. " +
                                "ReFit will not delete renderers as part of armature cleanup.");
                            continue;
                        }

                        if (RemoveOrHide(branch.gameObject, report)) removed++;
                    }
                }
            }

            return removed;
        }

        private static int RemoveUnusedArmatureContainers(Transform assetRoot, Transform keepArmatureRoot,
            SkinnedMeshRenderer renderer, Transform[] rendererBones, ReFitReport report)
        {
            if (assetRoot == null || renderer == null) return 0;

            int removed = 0;
            for (int guard = 0; guard < 6; guard++)
            {
                var protectedTransforms = new HashSet<Transform>();
                ProtectTransform(protectedTransforms, keepArmatureRoot);
                ProtectTransform(protectedTransforms, renderer.transform);

                if (rendererBones != null)
                {
                    foreach (var bone in rendererBones)
                        ProtectTransform(protectedTransforms, bone);
                }
                else
                {
                    ProtectTransform(protectedTransforms, renderer.rootBone);
                    var currentBones = renderer.bones;
                    if (currentBones != null)
                        foreach (var bone in currentBones)
                            ProtectTransform(protectedTransforms, bone);
                }

                foreach (var usedRenderer in assetRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (usedRenderer == renderer) continue;
                    ProtectTransform(protectedTransforms, usedRenderer.transform);
                    ProtectTransform(protectedTransforms, usedRenderer.rootBone);
                    var usedBones = usedRenderer.bones;
                    if (usedBones == null) continue;
                    foreach (var bone in usedBones)
                        ProtectTransform(protectedTransforms, bone);
                }

                var roots = new List<Transform>();
                for (int i = 0; i < assetRoot.childCount; i++)
                {
                    var child = assetRoot.GetChild(i);
                    if (child == keepArmatureRoot || IsHiddenPrefabPart(child) || IsProtectedOrContainsProtected(child, protectedTransforms))
                        continue;
                    if (!IsArmatureContainerTransform(child) && !ContainsHumanoidBoneName(child))
                        continue;
                    if (IsTreeUsedBySkinning(child, assetRoot, renderer, rendererBones))
                        continue;
                    if (!CanDeleteTransformTree(child))
                    {
                        report.Warn("unused-armature-has-renderer",
                            $"Unused armature-like object '{HierarchyPath(child)}' contains renderable content and was left in place.");
                        continue;
                    }
                    roots.Add(child);
                }

                if (roots.Count == 0) break;
                foreach (var root in roots)
                {
                    if (root == null) continue;
                    if (RemoveOrHide(root.gameObject, report)) removed++;
                }
            }
            if (removed > 0)
                report.Info("unused-armature-containers-removed",
                    $"Removed {removed} unused local armature container(s) from '{HierarchyPath(assetRoot)}'.");
            return removed;
        }

        private static int RemoveTransientDebugObjects(Transform assetRoot, ReFitReport report)
        {
            if (assetRoot == null) return 0;

            var roots = new List<Transform>();
            foreach (var transform in assetRoot.GetComponentsInChildren<Transform>(true))
            {
                if (transform == assetRoot || !IsTransientDebugObject(transform)) continue;
                bool hasAncestor = false;
                for (int i = roots.Count - 1; i >= 0; i--)
                {
                    if (transform.IsChildOf(roots[i])) { hasAncestor = true; break; }
                    if (roots[i].IsChildOf(transform)) roots.RemoveAt(i);
                }
                if (!hasAncestor) roots.Add(transform);
            }

            int removed = 0;
            foreach (var root in roots)
            {
                if (root == null) continue;
                Undo.DestroyObjectImmediate(root.gameObject);
                removed++;
            }

            if (removed > 0)
                report.Info("transient-debug-objects-removed",
                    $"Removed {removed} transient debug object(s) from '{HierarchyPath(assetRoot)}' before armature cleanup.");
            return removed;
        }

        private static void ValidateExistingInputArmature(Transform assetRoot, SkinnedMeshRenderer renderer, ReFitReport report)
        {
            var duplicates = CollectDuplicateSemanticSiblings(assetRoot);
            if (duplicates.Count > 0)
                report.Error("input-armature-duplicates",
                    $"The input asset still has duplicate humanoid armature branches after preflight repair: {string.Join("; ", duplicates.ToArray())}.");
        }

        private static void ValidateFinalArmatureHierarchy(Transform assetRoot, SkinnedMeshRenderer renderer,
            Transform armatureRoot, Transform[] bones, ReFitReport report)
        {
            if (assetRoot == null || renderer == null || armatureRoot == null || report == null) return;

            RemoveTransientDebugObjects(assetRoot, report);
            RemoveUnusedArmatureContainers(assetRoot, armatureRoot, renderer, bones, report);

            if (renderer.rootBone == null)
            {
                report.Error("armature-root-missing", "The rebuilt renderer has no root bone.");
                return;
            }

            if (!renderer.rootBone.IsChildOf(armatureRoot))
                report.Error("armature-root-outside-rebuilt",
                    $"Renderer root bone '{HierarchyPath(renderer.rootBone)}' is not inside rebuilt armature '{HierarchyPath(armatureRoot)}'.");

            int outsideBones = 0;
            if (bones != null)
            {
                foreach (var bone in bones)
                    if (bone != null && !bone.IsChildOf(armatureRoot))
                        outsideBones++;
            }
            if (outsideBones > 0)
                report.Error("armature-bones-outside-rebuilt",
                    $"{outsideBones} renderer bone(s) are outside rebuilt armature '{HierarchyPath(armatureRoot)}'.");

            var skinnedBranches = new HashSet<Transform>();
            if (bones != null)
            {
                foreach (var bone in bones)
                {
                    var branch = DirectChildUnder(bone, armatureRoot);
                    if (branch != null) skinnedBranches.Add(branch);
                }
            }
            var rootBranch = DirectChildUnder(renderer.rootBone, armatureRoot);
            if (rootBranch != null) skinnedBranches.Add(rootBranch);

            if (skinnedBranches.Count != 1)
                report.Error("armature-multiple-root-branches", MultipleRootBranchesMessage(HierarchyPath(armatureRoot), skinnedBranches.Count, BranchList(skinnedBranches)));

            var duplicateFinalBranches = CollectDuplicateSemanticSiblings(armatureRoot);
            if (duplicateFinalBranches.Count > 0)
                report.Error("armature-duplicate-branches",
                    $"Rebuilt armature has duplicate humanoid sibling branches: {string.Join("; ", duplicateFinalBranches.ToArray())}.");

            var extraContainers = new List<string>();
            for (int i = 0; i < assetRoot.childCount; i++)
            {
                var child = assetRoot.GetChild(i);
                if (child == armatureRoot || IsHiddenPrefabPart(child)) continue;
                if (IsArmatureContainerTransform(child) || ContainsHumanoidBoneName(child))
                {
                    if (!IsTreeUsedBySkinning(child, assetRoot, renderer, bones) && CanDeleteTransformTree(child))
                    {
                        var removedPath = HierarchyPath(child);
                        RemoveOrHide(child.gameObject, report);
                        report.Info("final-unused-armature-removed",
                            $"Removed unused armature-like object '{removedPath}' during final hierarchy validation.");
                        continue;
                    }
                    // The armature the outfit's other parts are skinned to (and its link merges): theirs, not a stale copy.
                    if (OtherRenderersUse(child, renderer, assetRoot) && !bones.Any(b => b != null && b.IsChildOf(child)))
                    {
                        report.Info("armature-shared-kept",
                            $"Kept '{HierarchyPath(child)}': the outfit's other parts are skinned to it.");
                        continue;
                    }
                    extraContainers.Add(HierarchyPath(child));
                }
            }
            if (extraContainers.Count > 0)
                report.Error("armature-parallel-containers",
                    $"Asset root still has parallel armature-like object(s) after replacement: {string.Join("; ", extraContainers.ToArray())}.");

            report.Info("armature-hierarchy-validation",
                $"Final hierarchy validation: armature='{HierarchyPath(armatureRoot)}', rootBone='{HierarchyPath(renderer.rootBone)}', " +
                $"skinnedRootBranches={skinnedBranches.Count}, duplicateSiblingBranches={duplicateFinalBranches.Count}, parallelArmatures={extraContainers.Count}.");
        }

        private static HashSet<Transform> BuildRendererBoneSet(SkinnedMeshRenderer renderer)
        {
            var result = new HashSet<Transform>();
            if (renderer == null) return result;
            if (renderer.rootBone != null) result.Add(renderer.rootBone);
            var bones = renderer.bones;
            if (bones == null) return result;
            foreach (var bone in bones)
                if (bone != null) result.Add(bone);
            return result;
        }

        private static HashSet<Transform> BuildOtherRendererBoneSet(Transform assetRoot, SkinnedMeshRenderer renderer)
        {
            var result = new HashSet<Transform>();
            if (assetRoot == null) return result;
            foreach (var other in assetRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (other == null || other == renderer) continue;
                if (other.rootBone != null) result.Add(other.rootBone);
                var bones = other.bones;
                if (bones == null) continue;
                foreach (var bone in bones)
                    if (bone != null) result.Add(bone);
            }
            return result;
        }

        private static string SemanticDuplicateKey(Transform transform)
        {
            if (transform == null) return null;
            var key = BoneNames.Normalize(transform.name);
            if (string.IsNullOrEmpty(key)) return null;
            if (IsArmatureContainerTransform(transform)) return key;
            return BoneNames.TryInferHumanoid(transform.name, out _) ? key : null;
        }

        private static Transform ChooseDuplicateBranchToKeep(List<Transform> branches, Transform rootBone,
            HashSet<Transform> rendererBones, HashSet<Transform> otherRendererBones)
        {
            Transform best = null;
            int bestScore = int.MinValue;
            foreach (var branch in branches)
            {
                if (branch == null) continue;
                int score = 0;
                if (rootBone != null && rootBone.IsChildOf(branch)) score += 100000;
                score += CountContained(branch, rendererBones) * 100;
                score += CountContained(branch, otherRendererBones) * 10;
                score -= branch.GetSiblingIndex();
                if (best == null || score > bestScore)
                {
                    best = branch;
                    bestScore = score;
                }
            }
            return best;
        }

        private static int CountContained(Transform root, HashSet<Transform> transforms)
        {
            if (root == null || transforms == null) return 0;
            int count = 0;
            foreach (var transform in transforms)
                if (transform != null && transform.IsChildOf(root))
                    count++;
            return count;
        }

        private static bool ContainsAny(Transform root, HashSet<Transform> transforms)
        {
            return CountContained(root, transforms) > 0;
        }

        private static bool IsTreeUsedBySkinning(Transform root, Transform assetRoot,
            SkinnedMeshRenderer primaryRenderer, Transform[] primaryBones)
        {
            if (root == null) return false;
            if (RendererUsesTree(primaryRenderer, primaryBones, root)) return true;

            if (assetRoot == null) return false;
            foreach (var renderer in assetRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (renderer == null || renderer == primaryRenderer) continue;
                if (RendererUsesTree(renderer, renderer.bones, root)) return true;
            }
            return false;
        }

        private static bool RendererUsesTree(SkinnedMeshRenderer renderer, Transform[] bones, Transform root)
        {
            if (renderer == null || root == null) return false;
            if (renderer.transform != null && renderer.transform.IsChildOf(root)) return true;
            if (renderer.rootBone != null && renderer.rootBone.IsChildOf(root)) return true;

            var activeBones = bones ?? renderer.bones;
            if (activeBones == null) return false;
            foreach (var bone in activeBones)
                if (bone != null && bone.IsChildOf(root))
                    return true;
            return false;
        }

        private static bool CanDeleteTransformTree(Transform root)
        {
            if (root == null) return false;
            foreach (var transform in root.GetComponentsInChildren<Transform>(true))
            {
                var components = transform.GetComponents<Component>();
                foreach (var component in components)
                    if (component is Renderer || component is MeshFilter)
                        return false;
            }
            return true;
        }

        private static void ProtectTransform(HashSet<Transform> protectedTransforms, Transform transform)
        {
            if (protectedTransforms == null || transform == null) return;
            protectedTransforms.Add(transform);
        }

        private static bool IsProtectedOrContainsProtected(Transform root, HashSet<Transform> protectedTransforms)
        {
            if (root == null || protectedTransforms == null) return false;
            foreach (var transform in protectedTransforms)
                if (transform != null && transform.IsChildOf(root))
                    return true;
            return false;
        }

        private static bool IsArmatureContainerTransform(Transform transform) =>
            transform != null && BoneNames.IsArmatureContainer(transform.name);

        private static bool IsTransientDebugObject(Transform transform)
        {
            if (transform == null) return false;
            return transform.name.StartsWith("__XRayGizmos_", System.StringComparison.Ordinal);
        }

        private static List<string> CollectDuplicateSemanticSiblings(Transform root)
        {
            var result = new List<string>();
            if (root == null) return result;
            foreach (var parent in root.GetComponentsInChildren<Transform>(true))
            {
                if (InsideHiddenPrefabPart(parent, root)) continue;
                var counts = new Dictionary<string, int>();
                for (int i = 0; i < parent.childCount; i++)
                {
                    var child = parent.GetChild(i);
                    if (IsHiddenPrefabPart(child)) continue;
                    var key = SemanticDuplicateKey(child);
                    if (string.IsNullOrEmpty(key)) continue;
                    counts.TryGetValue(key, out var count);
                    counts[key] = count + 1;
                }

                foreach (var entry in counts)
                    if (entry.Value > 1)
                        result.Add($"{HierarchyPath(parent)} has {entry.Value} '{entry.Key}' children");
            }
            return result;
        }

        private static Transform DirectChildUnder(Transform transform, Transform ancestor)
        {
            if (transform == null || ancestor == null || !transform.IsChildOf(ancestor)) return null;
            var current = transform;
            while (current.parent != null && current.parent != ancestor)
                current = current.parent;
            return current.parent == ancestor ? current : null;
        }

        /// <summary>
        /// The clothing's skinned bones hang from more than one bone at the top of its rebuilt armature (or from none): what
        /// was found, and what to change before fitting again.
        /// </summary>
        internal static string MultipleRootBranchesMessage(string armature, int count, string branches) =>
            count == 0
                ? $"The clothing's mesh follows no bone of its armature '{armature}', so ReFit can't tell which body bones to fit it to. " +
                  "Check that the clothing is skinned to its own armature (its Skinned Mesh Renderer's Root Bone and bones), then fit again."
                : $"The clothing's mesh follows {count} separate bone trees at the top of its armature '{armature}' ({branches}), and ReFit fits " +
                  "clothing whose bones all hang from one, the hips. Usually the clothing is made for another base: choose that base under " +
                  "Made for if it is listed, or in the clothing's armature put the extra tree under its Hips bone, then fit again.";

        private static string BranchList(HashSet<Transform> branches)
        {
            if (branches == null || branches.Count == 0) return "none";
            var parts = new List<string>();
            foreach (var branch in branches)
                if (branch != null) parts.Add(HierarchyPath(branch));
            return string.Join(", ", parts.ToArray());
        }

        private static bool IsAvatarRoot(Transform root, ReFitRequest request, GameObject targetInstance)
        {
            if (root == null) return true;
            if (targetInstance != null && root == targetInstance.transform) return true;
            if (request?.targetAvatar != null && root == request.targetAvatar.transform) return true;
            if (request?.sourceAvatar != null && root == request.sourceAvatar.transform) return true;
            return false;
        }

        private static void AddOldAssetBone(HashSet<Transform> candidates, Transform bone, Transform assetRoot)
        {
            if (bone == null || assetRoot == null || !bone.IsChildOf(assetRoot)) return;
            candidates.Add(bone);
        }

        private static void AddUnusedLocalArmatureCandidates(HashSet<Transform> candidates, Transform assetRoot,
            HashSet<Transform> protectedSelf)
        {
            if (assetRoot == null) return;
            foreach (var t in assetRoot.GetComponentsInChildren<Transform>(true))
            {
                if (t == assetRoot || protectedSelf.Contains(t)) continue;
                if (LooksLikeArmatureTransform(t) || ContainsHumanoidBoneName(t))
                    candidates.Add(t);
            }
        }

        private static void ProtectTransform(HashSet<Transform> protectedPath, HashSet<Transform> protectedSelf,
            Transform t, Transform stopAt)
        {
            if (t == null || stopAt == null || !t.IsChildOf(stopAt)) return;
            protectedSelf.Add(t);
            ProtectPath(protectedPath, t, stopAt);
        }

        private static void ProtectPath(HashSet<Transform> protectedPath, Transform t, Transform stopAt)
        {
            while (t != null)
            {
                protectedPath.Add(t);
                if (t == stopAt) break;
                t = t.parent;
            }
        }

        private static Transform PromoteDeletionRoot(Transform candidate, Transform assetRoot,
            HashSet<Transform> protectedPath, HashSet<Transform> protectedSelf)
        {
            var root = candidate;
            while (root.parent != null && root.parent != assetRoot && root.parent.IsChildOf(assetRoot) &&
                   !protectedSelf.Contains(root.parent) && !HasProtectedDescendant(root.parent, protectedPath) &&
                   HasOnlyTransform(root.parent))
            {
                root = root.parent;
            }
            return root;
        }

        private static int CollapseUnusedArmatureContainers(HashSet<Transform> candidates, Transform assetRoot,
            HashSet<Transform> protectedSelf, ReFitReport report)
        {
            if (candidates == null || candidates.Count == 0 || assetRoot == null) return 0;

            var ordered = new List<Transform>(candidates);
            ordered.Sort((a, b) => Depth(b).CompareTo(Depth(a)));

            int removed = 0;
            foreach (var candidate in ordered)
            {
                if (candidate == null || candidate == assetRoot || !candidate.IsChildOf(assetRoot)) continue;
                if (protectedSelf.Contains(candidate) || !HasOnlyTransform(candidate)) continue;
                if (!LooksLikeArmatureTransform(candidate) && !ContainsHumanoidBoneName(candidate)) continue;
                var parent = candidate.parent;
                if (parent == null) continue;
                // Collapsing moves children out of the container: a prefab's own container stays (hidden when unused).
                if (!CanMoveWithoutUnpacking(candidate) || PrefabUtility.IsPartOfPrefabInstance(candidate)) continue;

                for (int i = candidate.childCount - 1; i >= 0; i--)
                {
                    var child = candidate.GetChild(i);
                    var position = child.position;
                    var rotation = child.rotation;
                    var scale = child.lossyScale;
                    resetJournal?.RecordMoved(child);
                    Undo.SetTransformParent(child, parent, "ReFit remove stale armature");
                    child.position = position;
                    child.rotation = rotation;
                    child.localScale = DivideScale(scale, child.parent != null ? child.parent.lossyScale : Vector3.one);
                }

                resetJournal?.RecordRemoved(candidate.gameObject);
                Undo.DestroyObjectImmediate(candidate.gameObject);
                removed++;
            }
            return removed;
        }

        private static int Depth(Transform transform)
        {
            int depth = 0;
            while (transform != null)
            {
                depth++;
                transform = transform.parent;
            }
            return depth;
        }

        private static Vector3 DivideScale(Vector3 value, Vector3 by)
        {
            return new Vector3(
                Mathf.Abs(by.x) > 1e-6f ? value.x / by.x : value.x,
                Mathf.Abs(by.y) > 1e-6f ? value.y / by.y : value.y,
                Mathf.Abs(by.z) > 1e-6f ? value.z / by.z : value.z);
        }

        private static string UniqueChildName(Transform parent, string desired, Transform self)
        {
            if (parent == null) return desired;
            bool available = true;
            for (int i = 0; i < parent.childCount; i++)
            {
                var child = parent.GetChild(i);
                if (child == self) continue;
                if (child.name == desired) { available = false; break; }
            }
            if (available) return desired;

            int suffix = 1;
            while (true)
            {
                var candidate = $"{desired} {suffix}";
                available = true;
                for (int i = 0; i < parent.childCount; i++)
                {
                    var child = parent.GetChild(i);
                    if (child == self) continue;
                    if (child.name == candidate) { available = false; break; }
                }
                if (available) return candidate;
                suffix++;
            }
        }

        private static bool LooksLikeArmatureTransform(Transform t) =>
            t != null && (BoneNames.IsArmatureContainer(t.name) || BoneNames.TryInferHumanoid(t.name, out _));

        private static bool ContainsHumanoidBoneName(Transform root)
        {
            if (root == null) return false;
            foreach (var child in root.GetComponentsInChildren<Transform>(true))
                if (child != root && BoneNames.TryInferHumanoid(child.name, out _))
                    return true;
            return false;
        }

        private static bool HasProtectedDescendant(Transform root, HashSet<Transform> protectedSet)
        {
            foreach (var protectedTransform in protectedSet)
                if (protectedTransform != null && protectedTransform != root && protectedTransform.IsChildOf(root))
                    return true;
            return false;
        }

        private static bool HasOnlyTransform(Transform t)
        {
            var components = t.GetComponents<Component>();
            foreach (var component in components)
                if (component != null && !(component is Transform))
                    return false;
            return true;
        }

        /// <summary>
        /// Removes a stale object of the clothing, or hides it when it belongs to a prefab instance. Unity keeps a prefab
        /// instance's own objects; unpacking the prefab to delete them would cut the outfit from its prefab (updates, the
        /// VRCFury and Modular Avatar setup its creator made). A hidden unused bone does nothing. False when there was nothing
        /// to do (hidden already).
        /// </summary>
        private static bool RemoveOrHide(GameObject gameObject, ReFitReport report)
        {
            if (gameObject == null) return false;
            if (PrefabUtility.IsPartOfPrefabInstance(gameObject) && !PrefabUtility.IsAddedGameObjectOverride(gameObject))
            {
                if (!gameObject.activeSelf) return false;
                resetJournal?.RecordHidden(gameObject);
                Undo.RecordObject(gameObject, "ReFit hide stale armature");
                gameObject.SetActive(false);
                report?.Info("prefab-object-hidden", $"Hid '{HierarchyPath(gameObject.transform)}' instead of removing it: it belongs to a prefab, which stays packed.");
                return true;
            }
            resetJournal?.RecordRemoved(gameObject);
            Undo.DestroyObjectImmediate(gameObject);
            return true;
        }

        // An object of a prefab instance kept hidden (what RemoveOrHide does with a stale one): removed as far as the clean-up
        // and its checks go.
        private static bool IsHiddenPrefabPart(Transform t) =>
            t != null && !t.gameObject.activeSelf && PrefabUtility.IsPartOfPrefabInstance(t.gameObject) &&
            !PrefabUtility.IsAddedGameObjectOverride(t.gameObject);

        private static bool InsideHiddenPrefabPart(Transform t, Transform root)
        {
            for (var current = t; current != null && current != root; current = current.parent)
                if (IsHiddenPrefabPart(current)) return true;
            return false;
        }

        /// <summary>
        /// Moving <paramref name="t"/> keeps every prefab packed: it is not part of a prefab instance, or it is the root of
        /// one (or added to one), which Unity lets move.
        /// </summary>
        private static bool CanMoveWithoutUnpacking(Transform t)
        {
            if (t == null || !PrefabUtility.IsPartOfPrefabInstance(t)) return true;
            return PrefabUtility.IsOutermostPrefabInstanceRoot(t.gameObject) || PrefabUtility.IsAddedGameObjectOverride(t.gameObject);
        }

        // ------------------------------------------------------------------
        // Folders
        // ------------------------------------------------------------------

        private static string EnsureFolder(string path)
        {
            var parts = path.Split('/');
            var current = parts[0]; // "Assets"
            for (int i = 1; i < parts.Length; i++)
            {
                var next = $"{current}/{parts[i]}";
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
            return current;
        }

        private static string Sanitize(string name)
        {
            if (string.IsNullOrEmpty(name)) return "ReFit";
            foreach (var c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name;
        }
    }
}
