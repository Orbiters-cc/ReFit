using System;
using System.Collections.Generic;
using UnityEngine;

namespace Orbiters.ReFit
{
    /// <summary>What kind of re-fit to perform.</summary>
    public enum ReFitMode
    {
        /// <summary>Deform the asset from source avatar A's body surface to target avatar B's body surface.</summary>
        MeshToMesh,
        /// <summary>Transfer a blendshape of the target avatar's body onto the asset (asset already fits the target).</summary>
        Blendshape,
        /// <summary>Both: fit the asset from A to B, and additionally transfer a blendshape of B onto the asset.</summary>
        MeshAndBlendshape
    }

    /// <summary>
    /// Tuning options for a re-fit operation. Lengths are metres on a body of a person's size: every body is fitted at that size
    /// (<see cref="PoseNormalizer.PersonLength"/>), so they stand for the same part of a small avatar as of a tall one.
    /// </summary>
    [Serializable]
    public class ReFitSettings
    {
        public const int DefaultTransferredBlendshapeSmoothingIterations = 0;
        public const float DefaultTransferredBlendshapeSmoothingStrength = 0f;

        /// <summary>
        /// How close refitted clothing sits (0..1): at .5 it keeps the room over the skin it was made with, towards 1 it gives up
        /// part of that room (never the least one), towards 0 it takes a little more. Shapes added to clothing keep its room.
        /// </summary>
        [Range(0f, 1f)] public float tightness = AsMade;
        public const float AsMade = .5f;
        /// <summary>Asset vertices farther than this from the body surface are not deformed at all.</summary>
        public float maxProjectionDistance = 0.25f;
        /// <summary>Asset vertices closer than this to the body surface get the full deformation; between this and <see cref="maxProjectionDistance"/> the deformation fades out smoothly.</summary>
        public float falloffStartDistance = 0.06f;
        /// <summary>Laplacian smoothing iterations applied to transferred body blendshape deformation fields.</summary>
        public int transferredBlendshapeSmoothingIterations = DefaultTransferredBlendshapeSmoothingIterations;
        /// <summary>Strength of each transferred blendshape smoothing iteration (0..1).</summary>
        [Range(0f, 1f)] public float transferredBlendshapeSmoothingStrength = DefaultTransferredBlendshapeSmoothingStrength;
        /// <summary>Detect closed tubular rings (a rope, a collar): matched to the nearest skin whichever way they face, and carried whole.</summary>
        public bool preserveClosedTubes = true;
        /// <summary>
        /// Beta. Rigid pieces of the asset (buttons, studs, buckles: plain meshes or meshes on one or two bones), which a
        /// refit cannot bend, follow the body's blendshapes when the avatar is built (Toolkit's Follow Body Blendshapes).
        /// </summary>
        public bool keepRigidPiecesOnBody;

        /// <summary>
        /// The clothing covers the body it is fitted to (clothing from a different avatar base, or sinking into the body it was
        /// placed on): fitted also where both bodies are one, over the outside of the target only, and over the garments worn under it.
        /// </summary>
        public bool coverDifferentBaseBody;
        /// <summary>
        /// With <see cref="coverDifferentBaseBody"/>: the caller knows the clothing was made for another body than the source
        /// and resized onto it (My Avatar: put on from another base). Whatever of it lies under the source's skin as placed was
        /// never meant: it goes around the source first. Otherwise the share of the clothing under the source's skin decides.
        /// </summary>
        public bool madeForAnotherBody;
        /// <summary>
        /// With <see cref="coverDifferentBaseBody"/>, the asset stays outside each coverage layer only where it was outside
        /// that garment as authored: details made to pass under another part (a bowtie band, a collar) stay there. Needs the
        /// asset and its layers staged together on the target (a refit onto the same avatar).
        /// </summary>
        public bool coverageKeepsLayerOrder;
        /// <summary>Reject body surface candidates whose normal disagrees with the asset vertex normal by more than <see cref="maxNormalAngle"/> degrees. Detected closed tubes and lower-body cloth use their own correspondence policy.</summary>
        public bool filterByNormal = true;
        /// <summary>Maximum angle (degrees) between asset vertex normal and body face normal for a binding to be accepted.</summary>
        public float maxNormalAngle = 80f;
        /// <summary>Reject bindings between incompatible body regions (e.g. left leg vs right leg, arm vs leg) using humanoid bone weights.</summary>
        public bool filterByBoneRegion = true;
        /// <summary>The clothing moves as the target's skin under it: its skin weights, on the target's bones or on its own (mesh refits; see <see cref="WeightTransfer"/>).</summary>
        public bool transferWeights = true;
        /// <summary>Replace the asset's bones with the target avatar's bones (MeshToMesh / MeshAndBlendshape modes).</summary>
        public bool replaceArmature = true;
        /// <summary>Weights on bones that have no equivalent on the target (skirt or hood physics...) stay as they are; the skin's weights share out the rest.</summary>
        public bool keepExtraBoneVertices = true;
        /// <summary>Name of the generated blendshape carrying the mesh deformation.</summary>
        public string blendshapeName = "refit";
        /// <summary>
        /// When true (default), transferred blendshapes are named "&lt;blendshapeName&gt;_&lt;shape&gt;".
        /// When false they keep the exact body shape name, so animations/links driving the body shape name
        /// can drive the asset too (used by the MCB integration).
        /// </summary>
        public bool prefixTransferredShapes = true;
        /// <summary>Also bake per-vertex normal deltas into the generated blendshape for correct lighting at full weight.</summary>
        public bool recalculateNormalDeltas = true;
        /// <summary>Try to save a standalone prefab of the result when the armature is kept (editor pipeline).</summary>
        public bool savePrefab = true;
        /// <summary>Normalized landmark mismatch above which a proportion warning is emitted (never blocks).</summary>
        public float proportionWarningThreshold = 0.05f;
        /// <summary>Capture per-projection diagnostics for editor debug gizmos. Intended for debug runs only.</summary>
        public bool captureProjectionDebug = false;
        /// <summary>Maximum number of projection groups captured for debug visualization. 0 or less captures all groups.</summary>
        public int maxProjectionDebugGroups = 5000;

        /// <summary>Creates a deep copy of these settings.</summary>
        public ReFitSettings Clone() => (ReFitSettings)MemberwiseClone();
    }

    /// <summary>
    /// Describes a complete re-fit operation. Fill it and pass it to the editor facade
    /// (<c>Orbiters.ReFit.Editor.ReFitService.Execute</c>) or to <see cref="ReFitEngine.Run"/> directly.
    /// </summary>
    public class ReFitRequest
    {
        /// <summary>The clothing / accessory mesh to re-fit. Required. May be a scene object or part of a prefab asset.</summary>
        public SkinnedMeshRenderer assetRenderer;
        /// <summary>Avatar the asset was originally made for (model A). Scene object or prefab. Optional for <see cref="ReFitMode.Blendshape"/> (the target is then used as source).</summary>
        public GameObject sourceAvatar;
        /// <summary>Avatar the asset should fit (model B). Required. Scene object or prefab.</summary>
        public GameObject targetAvatar;
        /// <summary>Optional override of the source avatar's main body renderer (auto-detected otherwise).</summary>
        public SkinnedMeshRenderer sourceBodyRenderer;
        /// <summary>Optional override of the target avatar's main body renderer (auto-detected otherwise).</summary>
        public SkinnedMeshRenderer targetBodyRenderer;
        /// <summary>
        /// Fitted garments worn under this one (with <see cref="ReFitSettings.coverDifferentBaseBody"/>): it stays over them. With
        /// <see cref="ReFitSettings.coverageKeepsLayerOrder"/>, the outfit's other parts: each keeps its authored side of this garment.
        /// </summary>
        public List<SkinnedMeshRenderer> coverageLayers = new List<SkinnedMeshRenderer>();
        /// <summary>
        /// Body blendshapes the asset sets while it is worn (its toggle hiding fluff or shrinking the skin under it), by name,
        /// 0..100: both bodies are compared and fitted as worn. Null: the editor reads them from the asset's own toggles
        /// (VRCFury toggles, Modular Avatar Shape Changers). Shapes a body lacks are left out.
        /// </summary>
        public Dictionary<string, float> wornBodyShapes;
        /// <summary>
        /// Shapes-only transfers (<see cref="ReFitMode.Blendshape"/>): the body shapes the asset was made with, by name,
        /// 0..100 (a costume made for a bigger chest worn on a flat body: 100; clothing made on the base before the body
        /// was shaped: 0). For a followed shape the target shows that this leaves out, ReFit looks at which body the asset
        /// lies over (<see cref="ReFitWornShapes.MadeWithShown"/>). A shape it was made with is taken away from it: its
        /// clothing shape is the drape taking it away, and the clothing's rest gives it back, so the clothing at that weight
        /// is as authored and at the body's weight it follows the body.
        /// </summary>
        public Dictionary<string, float> madeWithShapes;
        /// <summary>Name of the blendshape on the target body to transfer (Blendshape / MeshAndBlendshape modes).</summary>
        public string targetBlendshape;
        /// <summary>
        /// Multiple blendshapes to transfer in one pass (bindings are computed once and reused — much faster
        /// than running once per shape). When set, takes precedence over <see cref="targetBlendshape"/>.
        /// Names not found on the target body are skipped with a warning.
        /// </summary>
        public List<string> targetBlendshapes;
        /// <summary>What to do.</summary>
        public ReFitMode mode = ReFitMode.MeshToMesh;
        /// <summary>Tuning options.</summary>
        public ReFitSettings settings = new ReFitSettings();

        /// <summary>Snapshots mutable operation options; Unity object references remain input handles.</summary>
        public ReFitRequest Clone()
        {
            var copy = (ReFitRequest)MemberwiseClone();
            copy.settings = settings?.Clone() ?? new ReFitSettings();
            copy.targetBlendshapes = targetBlendshapes != null ? new List<string>(targetBlendshapes) : null;
            copy.coverageLayers = coverageLayers != null ? new List<SkinnedMeshRenderer>(coverageLayers) : new List<SkinnedMeshRenderer>();
            copy.wornBodyShapes = wornBodyShapes != null ? new Dictionary<string, float>(wornBodyShapes) : null;
            copy.madeWithShapes = madeWithShapes != null ? new Dictionary<string, float>(madeWithShapes) : null;
            return copy;
        }
    }

    /// <summary>Severity of a <see cref="ReFitMessage"/>.</summary>
    public enum ReFitSeverity { Info, Warning, Error }

    /// <summary>A single diagnostic emitted during a re-fit.</summary>
    public class ReFitMessage
    {
        public ReFitSeverity severity;
        /// <summary>Stable machine-readable identifier (e.g. "proportions-mismatch").</summary>
        public string code;
        /// <summary>Human readable explanation.</summary>
        public string text;
        /// <summary>For a measured outcome: how deep some clothing is still inside what it covers, in metres on a body of a person's size; 0 otherwise.</summary>
        public float inside;
        public override string ToString() => $"[{severity}] {code}: {text}";
    }

    /// <summary>Collected diagnostics of a re-fit operation.</summary>
    public class ReFitReport
    {
        public readonly List<ReFitMessage> messages = new List<ReFitMessage>();
        /// <summary>Normalized landmark mismatch between source and target (0 = identical proportions). NaN when not evaluated.</summary>
        public float proportionScore = float.NaN;
        /// <summary>How much larger the bodies were fitted than they are (<see cref="NormalizedStage.size"/>).</summary>
        internal float size = 1f;

        /// <summary>A length of the fit as it is on the avatar.</summary>
        internal float Metres(float fitted) => fitted / size;

        public bool HasErrors
        {
            get { foreach (var m in messages) if (m.severity == ReFitSeverity.Error) return true; return false; }
        }
        public bool HasWarnings
        {
            get { foreach (var m in messages) if (m.severity == ReFitSeverity.Warning) return true; return false; }
        }

        public void Info(string code, string text) => Add(ReFitSeverity.Info, code, text);
        public void Warn(string code, string text) => Add(ReFitSeverity.Warning, code, text);
        /// <summary>A measured outcome: clothing the fit left this deep (<see cref="ReFitMessage.inside"/>) in what it covers.</summary>
        public void Limited(string code, string text, float inside)
        {
            Warn(code, text);
            messages[messages.Count - 1].inside = Mathf.Max(0f, inside);
        }
        public void Error(string code, string text) => Add(ReFitSeverity.Error, code, text);
        public void Add(ReFitSeverity severity, string code, string text)
        {
            messages.Add(new ReFitMessage { severity = severity, code = code, text = text });
            switch (severity)
            {
                case ReFitSeverity.Error: Debug.LogError($"[ReFit] {code}: {text}"); break;
                case ReFitSeverity.Warning: Debug.LogWarning($"[ReFit] {code}: {text}"); break;
                default: Debug.Log($"[ReFit] {code}: {text}"); break;
            }
        }
    }

    /// <summary>Progress callback: <c>t</c> in [0,1], <c>label</c> describes the current phase.</summary>
    public delegate void ReFitProgress(float t, string label);

    /// <summary>Where a kept (non-replaced) bone lives.</summary>
    public enum ReFitBoneOrigin
    {
        /// <summary>Resolved on the target avatar hierarchy.</summary>
        Target,
        /// <summary>Kept from the asset's own hierarchy.</summary>
        Asset,
        /// <summary>Kept from the source avatar hierarchy (must be duplicated onto the target by the applier).</summary>
        SourceAvatar
    }

    /// <summary>Reference to a bone of the produced skinning, expressed as a child-index path so it can be resolved on clones / fresh prefab instances.</summary>
    public class ReFitBoneRef
    {
        public ReFitBoneOrigin origin;
        /// <summary>Diagnostic name of the referenced bone at computation time.</summary>
        public string name;
        /// <summary>Child-index path relative to the origin root (target avatar root, asset root or source avatar root).</summary>
        public int[] path;
    }

    /// <summary>Placement of the root of a kept bone subtree, relative to a bone of the target avatar.</summary>
    public class ReFitKeptBonePlacement
    {
        /// <summary>Index into <see cref="ReFitComputation.bones"/> of the kept subtree root.</summary>
        public int boneIndex;
        /// <summary>Child-index path of the new parent, relative to the target avatar root.</summary>
        public int[] targetParentPath;
        public Vector3 localPosition;
        public Quaternion localRotation;
        public Vector3 localScale;
    }

    /// <summary>Non-deforming tail helper for a rebuilt leaf bone, stored local to the rebuilt bone.</summary>
    [Serializable]
    public class ReFitLeafTailHint
    {
        public int boneIndex = -1;
        public string name;
        public Vector3 localPosition;
        public string source;
    }

    /// <summary>How a vertex got its skin weights (<see cref="WeightTransfer"/>).</summary>
    public enum ReFitWeightDecision
    {
        None,
        Projected,
        Original,
        Blended,
        ExtraPreserved,
        Fallback
    }

    /// <summary>Debug outputs from weight transfer, aligned to asset groups / vertices.</summary>
    public class ReFitWeightTransferDebugInfo
    {
        public BoneWeight[] projectedByGroup;
        public bool[] projectedValidByGroup;
        public BoneWeight[] originalByVertex;
        public bool[] originalValidByVertex;
        public BoneWeight[] finalByVertex;
        public ReFitWeightDecision[] decisionsByVertex;
    }

    /// <summary>Per-group projection and weight-transfer diagnostics for debug scene gizmos.</summary>
    [Serializable]
    public class ReFitProjectionDebugData
    {
        public ReFitProjectionDebugPoint[] points;
    }

    /// <summary>One projection diagnostic line, stored in renderer-local coordinates for debug snapshots.</summary>
    [Serializable]
    public class ReFitProjectionDebugPoint
    {
        public int groupIndex;
        public int vertexIndex;
        public Vector3 assetLocalPoint;
        public Vector3 sourceHitLocalPoint;
        public Vector3 targetHitLocalPoint;
        /// <summary>The target body point matched to the source hit (same anatomical point), from which the fit is measured.</summary>
        public Vector3 chainedTargetLocalPoint;
        public bool chainedTargetValid;
        public int sourceTriangle = -1;
        public int targetTriangle = -1;
        public Vector3 sourceBarycentric;
        public Vector3 targetBarycentric;
        public float sourceDistance;
        public float targetDistance;
        public float falloff;
        public float normalDot;
        public int weldedVertexCount = 1;
        public BodyRegion assetRegion = BodyRegion.Unknown;
        public BodyRegion sourceHitRegion = BodyRegion.Unknown;
        public BodyRegion targetHitRegion = BodyRegion.Unknown;
        public bool sourceUsedRelaxedFallback;
        public bool targetUsedRelaxedFallback;
        public bool sourceValid;
        public bool targetValid;
        public ReFitWeightDecision weightDecision = ReFitWeightDecision.None;
        public string projectedWeights;
        public string originalWeights;
        public string finalWeights;
        public string note;
    }

    /// <summary>What a fit saves on the generated asset for shapes added to it later.</summary>
    [Serializable]
    public class ReFitGeneratedAssetMetadataData
    {
        public string targetIdentity;
        public string assetIdentity;
        public string settingsIdentity;
        public string bindingSettingsIdentity;
        /// <summary>Fitted to cover a different base: shapes added later are covered the same way.</summary>
        public bool coverDifferentBaseBody;
        /// <summary>Made for another body than the one it was fitted from: shapes added later carry its pieces the same way.</summary>
        public bool madeForAnother;
        public string primaryShapeName;
        public int targetBodyBoneCount;
        public bool hasDeltaWorldToLocal;
        public Matrix4x4 deltaWorldToLocal;
        public Matrix4x4[] targetBodyShapeBoneMatrices;
        public bool[] targetBodyShapeBoneValid;
        public float[] falloff;
        public ReFitGeneratedTransferredShapeMetadata[] transferredShapes;

        public ReFitGeneratedAssetMetadataData Clone()
        {
            return new ReFitGeneratedAssetMetadataData
            {
                targetIdentity = targetIdentity,
                assetIdentity = assetIdentity,
                settingsIdentity = settingsIdentity,
                bindingSettingsIdentity = bindingSettingsIdentity,
                coverDifferentBaseBody = coverDifferentBaseBody,
                madeForAnother = madeForAnother,
                primaryShapeName = primaryShapeName,
                targetBodyBoneCount = targetBodyBoneCount,
                hasDeltaWorldToLocal = hasDeltaWorldToLocal,
                deltaWorldToLocal = deltaWorldToLocal,
                targetBodyShapeBoneMatrices = targetBodyShapeBoneMatrices != null
                    ? (Matrix4x4[])targetBodyShapeBoneMatrices.Clone()
                    : null,
                targetBodyShapeBoneValid = targetBodyShapeBoneValid != null
                    ? (bool[])targetBodyShapeBoneValid.Clone()
                    : null,
                falloff = falloff != null ? (float[])falloff.Clone() : null,
                transferredShapes = CloneTransferredShapes(transferredShapes)
            };
        }

        private static ReFitGeneratedTransferredShapeMetadata[] CloneTransferredShapes(
            ReFitGeneratedTransferredShapeMetadata[] shapes)
        {
            if (shapes == null)
                return null;

            var clone = new ReFitGeneratedTransferredShapeMetadata[shapes.Length];
            for (int i = 0; i < shapes.Length; i++)
                clone[i] = shapes[i]?.Clone();
            return clone;
        }
    }

    [Serializable]
    public class ReFitGeneratedTransferredShapeMetadata
    {
        public string frameIdentity;
        public string generatedName;
        public string sourceName;
        public Vector3[] localDeltas;

        public ReFitGeneratedTransferredShapeMetadata Clone()
        {
            return new ReFitGeneratedTransferredShapeMetadata
            {
                frameIdentity = frameIdentity,
                generatedName = generatedName,
                sourceName = sourceName,
                localDeltas = localDeltas != null ? (Vector3[])localDeltas.Clone() : null
            };
        }
    }

    /// <summary>
    /// Scene component carrying binding metadata from a mesh refit to later blendshape-only passes.
    /// Editor-only for the VRChat SDK (IEditorOnly, from its always-referenced base assembly), which strips it from builds.
    /// </summary>
    [DisallowMultipleComponent]
    public class ReFitGeneratedAssetMetadata : MonoBehaviour
#if REFIT_VRCHAT
        , VRC.SDKBase.IEditorOnly
#endif
    {
        public ReFitGeneratedAssetMetadataData data;
    }

    /// <summary>Per-snapshot welded vertex group diagnostics for Scene view mesh-edge overlays.</summary>
    [Serializable]
    public class ReFitWeldedGroupDebugData
    {
        public ReFitWeldedGroupDebugPoint[] groups;
    }

    /// <summary>One welded vertex group marker, stored in renderer-local coordinates.</summary>
    [Serializable]
    public class ReFitWeldedGroupDebugPoint
    {
        public int groupIndex;
        public int representativeVertexIndex;
        public int vertexCount;
        public Vector3 localPoint;
    }

    /// <summary>
    /// Pure result of the geometry computation (no assets saved, no scene modified).
    /// The editor layer (<c>ReFitAssetPipeline</c>) turns this into saved assets and scene changes.
    /// </summary>
    public class ReFitComputation
    {
        public bool success;
        public ReFitReport report = new ReFitReport();
        /// <summary>New mesh instance (not saved to disk) with the generated blendshape(s), and new bindposes/weights when the armature is replaced.</summary>
        public Mesh mesh;
        /// <summary>The mesh the scene renderer used before the re-fit was applied (for reverting). Set by the editor pipeline.</summary>
        public Mesh appliedOriginalMesh;
        /// <summary>Name of the generated main "refit" blendshape, null when not generated.</summary>
        public string primaryShapeName;
        /// <summary>Names of the generated transferred blendshapes (one per requested target shape), null/empty when none.</summary>
        public string[] secondaryShapeNames;
        /// <summary>Source target-body blendshape names aligned with <see cref="secondaryShapeNames"/>.</summary>
        public string[] secondarySourceShapeNames;
        /// <summary>For each transferred shape, the weight it currently has on the target body (used to mirror it on the asset).</summary>
        public float[] secondaryMirrorWeights;
        /// <summary>True when <see cref="bones"/>/<see cref="rootBoneIndex"/> describe a new skinning that must be applied to the renderer.</summary>
        public bool armatureReplaced;
        /// <summary>New bone list (aligned with the mesh bindposes), null when the armature is kept.</summary>
        public ReFitBoneRef[] bones;
        /// <summary>For each original asset renderer bone, the corresponding index in <see cref="bones"/>.</summary>
        public int[] assetBoneToNewBoneIndices;
        /// <summary>Kept bone subtree roots that must be (re)attached under target bones.</summary>
        public ReFitKeptBonePlacement[] keptPlacements;
        /// <summary>Non-deforming leaf-tail helpers to create under rebuilt leaf bones for debug/armature visualization.</summary>
        public ReFitLeafTailHint[] leafTailHints;
        /// <summary>Optional per-projection diagnostics captured for editor debug gizmos.</summary>
        public ReFitProjectionDebugData projectionDebug;
        /// <summary>Reusable source-to-target binding metadata for later target-space blendshape-only passes.</summary>
        public ReFitGeneratedAssetMetadataData generatedMetadata;
        /// <summary>Index into <see cref="bones"/> to use as the renderer root bone, -1 if unavailable.</summary>
        public int rootBoneIndex = -1;
        /// <summary>Child-index path of the asset renderer inside the asset root hierarchy.</summary>
        public int[] assetRendererPath;
    }

    /// <summary>Small helpers shared across the package.</summary>
    public static class ReFitUtility
    {
        /// <summary>Builds the child-index path of <paramref name="t"/> relative to <paramref name="root"/>; null if not a descendant.</summary>
        public static int[] IndexPath(Transform t, Transform root)
        {
            if (t == null || root == null) return null;
            var stack = new List<int>();
            var cur = t;
            while (cur != null && cur != root)
            {
                if (cur.parent == null) return null;
                stack.Add(cur.GetSiblingIndex());
                cur = cur.parent;
            }
            if (cur != root) return null;
            stack.Reverse();
            return stack.ToArray();
        }

        /// <summary>Resolves a child-index path produced by <see cref="IndexPath"/> on another (structurally identical) hierarchy.</summary>
        public static Transform ResolvePath(Transform root, int[] path)
        {
            if (root == null || path == null) return null;
            var cur = root;
            foreach (var i in path)
            {
                if (i < 0 || i >= cur.childCount) return null;
                cur = cur.GetChild(i);
            }
            return cur;
        }

        /// <summary>Lower-cases and strips separators (":" included) of free text for keyword searches ("Body Mesh" = "bodymesh"). Bone names use <c>BoneNames.Normalize</c>.</summary>
        public static string NormalizeName(string name)
        {
            if (string.IsNullOrEmpty(name)) return string.Empty;
            var sb = new System.Text.StringBuilder(name.Length);
            foreach (var c in name)
            {
                if (c == ' ' || c == '_' || c == '.' || c == '-' || c == ':') continue;
                sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }
    }
}
