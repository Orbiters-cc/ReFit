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

    /// <summary>How the asset's offset from the body surface is preserved during projection.</summary>
    public enum OffsetMode
    {
        /// <summary>The asset vertex follows the translation of its closest body surface point (ShapeKeyTransfer-style). Robust default.</summary>
        Translate,
        /// <summary>The asset vertex offset is additionally rotated from the source surface normal to the target surface normal. Better for strongly rotated surfaces, more sensitive to noisy normals.</summary>
        RotateWithNormal
    }

    public enum ReFitGarmentKind { Auto, UpperBody, Other }

    /// <summary>Tuning options for a re-fit operation. Defaults are sensible for ~1.5m humanoid avatars (units: meters).</summary>
    [Serializable]
    public class ReFitSettings
    {
        public const int DefaultPrimarySmoothingIterations = 3;
        public const float DefaultPrimarySmoothingStrength = 0.6f;
        public const int DefaultTransferredBlendshapeSmoothingIterations = 0;
        public const float DefaultTransferredBlendshapeSmoothingStrength = 0f;

        /// <summary>Asset vertices farther than this from the body surface are not deformed at all.</summary>
        public float maxProjectionDistance = 0.25f;
        /// <summary>Asset vertices closer than this to the body surface get the full deformation; between this and <see cref="maxProjectionDistance"/> the deformation fades out smoothly.</summary>
        public float falloffStartDistance = 0.06f;
        /// <summary>Laplacian smoothing iterations applied to the primary mesh-to-mesh deformation field.</summary>
        public int primarySmoothingIterations = DefaultPrimarySmoothingIterations;
        /// <summary>Strength of each primary mesh-to-mesh smoothing iteration (0..1).</summary>
        [Range(0f, 1f)] public float primarySmoothingStrength = DefaultPrimarySmoothingStrength;
        /// <summary>Laplacian smoothing iterations applied to transferred body blendshape deformation fields.</summary>
        public int transferredBlendshapeSmoothingIterations = DefaultTransferredBlendshapeSmoothingIterations;
        /// <summary>Strength of each transferred blendshape smoothing iteration (0..1).</summary>
        [Range(0f, 1f)] public float transferredBlendshapeSmoothingStrength = DefaultTransferredBlendshapeSmoothingStrength;
        /// <summary>Preserve small detached accessory components when a transferred body blendshape only affects part of the component.</summary>
        public bool stabilizeDetachedTransferredComponents = true;
        /// <summary>Detect closed tubular rings and preserve their cross-sections with a coherent centerline field.</summary>
        public bool preserveClosedTubes = true;
        /// <summary>
        /// Beta. Rigid pieces of the asset (buttons, studs, buckles: plain meshes or meshes on one or two bones), which a
        /// refit cannot bend, follow the body's blendshapes when the avatar is built (Toolkit's Follow Body Blendshapes).
        /// </summary>
        public bool keepRigidPiecesOnBody;
        /// <summary>Keep lower-body cloth over dense body surfaces between garment vertices, including inward-facing hems.</summary>
        public bool preserveLowerBodyCoverage = true;

        /// <summary>
        /// Mesh refits between two bodies: lay the source body onto the target as one surface first (see
        /// <c>ReFitBodyRegistration</c>), so clothing points find their counterparts consistently instead of each on its own.
        /// </summary>
        public bool registerBodies = true;
        /// <summary>
        /// With <see cref="registerBodies"/>: fit the clothing like cloth (see <c>ReFitClothFit</c>): it moves with the skin
        /// around it, then is draped out of the target skin it covered on the source; its body shapes are draped the same way.
        /// </summary>
        public bool clothFit = true;
        /// <summary>
        /// With <see cref="registerBodies"/>: above this share of the clothing near the skin whose laid counterpart lies 3 cm or
        /// more from the skin met along the source's normal, the bodies are taken as too different to lay onto each other and
        /// the different-base passes fit the clothing instead.
        /// </summary>
        public float registrationDisagreementLimit = .15f;
        /// <summary>
        /// Skin weights, when the armature is replaced: the change of skinning between the bodies, known where the clothing lies
        /// on the skin (and known to be none where it stands far off it), is filled in smoothly for the clothing between them
        /// and for points without a match (weight inpainting), instead of fading with the distance and stopping where a
        /// match is missing.
        /// </summary>
        public bool inpaintSkinningChange = true;
        /// <summary>Opt-in residual body coverage for clothing detected on a different avatar base.</summary>
        public bool coverDifferentBaseBody;
        /// <summary>
        /// With <see cref="coverDifferentBaseBody"/>: the caller knows the clothing was made for another body than the source
        /// and resized onto it (My Avatar: put on from another base). Whatever of it lies under the source's skin as placed was
        /// never meant, and is covered after the cloth fit. Otherwise the share of the clothing under the source's skin decides.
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
        /// <summary>Project the target body's skin weights onto the asset (only used when the armature is replaced).</summary>
        public bool transferWeights = true;
        /// <summary>Replace the asset's bones with the target avatar's bones (MeshToMesh / MeshAndBlendshape modes).</summary>
        public bool replaceArmature = true;
        /// <summary>Vertices mostly weighted to bones that have no equivalent on the target (skirt/physics bones, buttons...) keep their original weights, and those bones are preserved.</summary>
        public bool keepExtraBoneVertices = true;
        /// <summary>Fraction of skin weight on unmapped bones above which a vertex keeps its original weights.</summary>
        [Range(0f, 1f)] public float extraBoneWeightThreshold = 0.4f;
        /// <summary>Name of the generated blendshape carrying the mesh deformation.</summary>
        public string blendshapeName = "refit";
        /// <summary>
        /// When true (default), transferred blendshapes are named "&lt;blendshapeName&gt;_&lt;shape&gt;".
        /// When false they keep the exact body shape name, so animations/links driving the body shape name
        /// can drive the asset too (used by the MCB integration).
        /// </summary>
        public bool prefixTransferredShapes = true;
        /// <summary>How the asset-to-body offset is preserved.</summary>
        public OffsetMode offsetMode = OffsetMode.Translate;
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
        /// <summary>Preserve clothing/body signed clearance after mesh refit and transferred body blendshapes.</summary>
        public bool enableClearanceCorrection = true;
        /// <summary>
        /// "Fix clipping": after the fit (mesh refits, both the cloth fit and the different-base passes), fabric left inside
        /// the target's body or closer to it than <see cref="declipRoomMm"/> is pushed out along the body's distance field,
        /// smoothed over the fabric (<see cref="ReFitDeclip"/>). Clothing made for the body it is fitted from keeps what it
        /// had under that body as made. At rest; body shapes then drape from the fixed fit.
        /// </summary>
        public bool declipAfterFit = DefaultDeclipAfterFit;
        public const bool DefaultDeclipAfterFit = false;
        /// <summary>The room <see cref="declipAfterFit"/> leaves between the skin and the fabric, in millimetres.</summary>
        public float declipRoomMm = DefaultDeclipRoomMm;
        public const float DefaultDeclipRoomMm = ReFitDeclip.DefaultRoom * 1000f;
        /// <summary>Small body clearance kept even when the adaptive target clearance is compressed by muscle expansion.</summary>
        public float clearanceMinimumSafetyDistance = 0.003f;
        /// <summary>Source clearance multiplier retained on strongly expanded body areas; lower values make clothing fit tighter there.</summary>
        [Range(0f, 1f)] public float clearanceTightnessFactor = 0.5f;
        /// <summary>Body expansion distance where adaptive clearance compression starts.</summary>
        public float clearanceExpansionStart = 0.01f;
        /// <summary>Body expansion distance where adaptive clearance compression reaches <see cref="clearanceTightnessFactor"/>.</summary>
        public float clearanceExpansionFull = 0.06f;
        /// <summary>Maximum outward correction per pass, in meters.</summary>
        public float clearanceMaxOutwardCorrection = 0.04f;
        /// <summary>Maximum inward correction per pass, in meters. Keep below outward correction to avoid shrinkwrap.</summary>
        public float clearanceMaxInwardCorrection = 0.015f;
        /// <summary>Scale applied to outward correction before clamping.</summary>
        [Range(0f, 1f)] public float clearanceOutwardStrength = 1f;
        /// <summary>Scale applied to inward correction before clamping.</summary>
        [Range(0f, 1f)] public float clearanceInwardStrength = 0.65f;
        /// <summary>Smoothing iterations applied only to the clearance correction field.</summary>
        public int clearanceSmoothingIterations = 2;
        /// <summary>Strength of each clearance correction smoothing iteration.</summary>
        [Range(0f, 1f)] public float clearanceSmoothingStrength = 0.5f;
        /// <summary>Extra edge/triangle surface samples used after smoothing to catch curved-surface clipping between vertices.</summary>
        public int clearanceSurfaceGuardIterations = 1;
        /// <summary>Strength of each surface guard iteration.</summary>
        [Range(0f, 1f)] public float clearanceSurfaceGuardStrength = 0.45f;
        /// <summary>Maximum per-iteration correction from edge/triangle surface samples, in meters.</summary>
        public float clearanceMaxSurfaceGuardCorrection = 0.003f;
        /// <summary>Penetration depth required before edge/triangle surface samples are corrected, in meters.</summary>
        public float clearanceSurfaceGuardTriggerDistance = 0.0015f;
        /// <summary>Number of checked samples per triangle edge for the surface guard.</summary>
        public int clearanceSurfaceGuardEdgeSamples = 1;
        /// <summary>Maximum total clearance correction added to the primary refit field for one welded group.</summary>
        public float clearanceMaxPrimaryTotalCorrection = 0.06f;
        /// <summary>Maximum total clearance correction added to one transferred blendshape field for one welded group.</summary>
        public float clearanceMaxTransferredTotalCorrection = 0.045f;
        /// <summary>Scale applied to inward tightening when correcting transferred blendshapes.</summary>
        [Range(0f, 1f)] public float clearanceTransferredInwardScale = 1f;
        /// <summary>Scale applied to transferred clearance correction on open garment boundary groups.</summary>
        [Range(0f, 1f)] public float clearanceOpenBoundaryCorrectionScale = 0.08f;
        /// <summary>Scale applied to transferred clearance correction when the body binding used a relaxed or low-normal match.</summary>
        [Range(0f, 1f)] public float clearanceLowConfidenceCorrectionScale = 0.35f;
        /// <summary>Scale applied to source-to-target fitting/transfer and clearance limits near upper-body hems. Direct same-avatar shape motion is not damped.</summary>
        [Range(0f, 1f)] public float upperBodyGarmentHemFollowScale = 0.25f;
        /// <summary>Auto uses only the asset renderer/mesh name, never names of avatar ancestors.</summary>
        public ReFitGarmentKind garmentKind = ReFitGarmentKind.Auto;
        /// <summary>Propagate clearance corrections from corrected garment polygons to nearby disconnected garment islands.</summary>
        public bool clearancePropagateDisconnectedIslands = true;
        /// <summary>Strength of topology-independent garment-to-garment correction propagation.</summary>
        [Range(0f, 1f)] public float clearanceIslandPropagationStrength = 0.6f;
        /// <summary>Maximum distance, in meters, for disconnected garment islands to inherit nearby garment corrections.</summary>
        public float clearanceIslandPropagationSearchDistance = 0.08f;
        /// <summary>Maximum extra correction added by disconnected island propagation, in meters.</summary>
        public float clearanceMaxIslandPropagationCorrection = 0.025f;
        /// <summary>Minimum donor correction magnitude, in meters, before a garment polygon can propagate its correction.</summary>
        public float clearanceIslandPropagationMinDonorCorrection = 0.001f;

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
        /// Fitted inner garments to keep beneath this garment during different-base coverage repair. With
        /// <see cref="ReFitSettings.coverageKeepsLayerOrder"/>, the outfit's other parts: each keeps its authored side of this
        /// garment, and clipping they cover as authored is not visible and stays as it is.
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
        /// <summary>For a measured outcome: how deep some clothing is still inside what it covers, in metres; 0 otherwise.</summary>
        public float inside;
        public override string ToString() => $"[{severity}] {code}: {text}";
    }

    /// <summary>Collected diagnostics of a re-fit operation.</summary>
    public class ReFitReport
    {
        public readonly List<ReFitMessage> messages = new List<ReFitMessage>();
        /// <summary>Normalized landmark mismatch between source and target (0 = identical proportions). NaN when not evaluated.</summary>
        public float proportionScore = float.NaN;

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
        /// <summary>A measured outcome: clothing the fit left <paramref name="inside"/> metres deep in what it covers.</summary>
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

    /// <summary>How a vertex/group skin weight was selected during armature replacement.</summary>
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

    /// <summary>Aggregate stats for the clearance correction pass.</summary>
    [Serializable]
    public class ReFitClearanceCorrectionStats
    {
        public int eligibleGroups;
        /// <summary>Groups moved outwards by the pass or its guards (each counted once per pass).</summary>
        public int outwardGroups;
        // Within one pass: the groups counted in outwardGroups.
        [NonSerialized] private bool[] outwardSeen;

        /// <summary>Counts <paramref name="group"/> in <see cref="outwardGroups"/> once per pass of <paramref name="groupCount"/> groups.</summary>
        internal void CountOutward(int group, int groupCount)
        {
            outwardSeen ??= new bool[groupCount];
            if (group < 0 || group >= outwardSeen.Length || outwardSeen[group]) return;
            outwardSeen[group] = true;
            outwardGroups++;
        }
        public int inwardGroups;
        public float maxOutwardCorrection;
        public float maxInwardCorrection;
        public float maxPenetrationBefore;
        /// <summary>
        /// The deepest a surface sample of the clothing lies in the body after the whole pass (its final measure), when it was
        /// taken (<see cref="finalPenetrationMeasured"/>; <see cref="ReFitSettings.captureProjectionDebug"/>); 0 otherwise.
        /// </summary>
        public float maxPenetrationAfter;
        /// <summary>Whether <see cref="maxPenetrationAfter"/> was measured.</summary>
        public bool finalPenetrationMeasured;
        /// <summary>The deepest a welded group lay in the body after the safety guard (measured at the groups, before the surface guard).</summary>
        public float maxPenetrationAfterGuard;
        public int safetyGuardGroups;
        public float maxSafetyGuardCorrection;
        public int surfaceGuardSamples;
        public int surfaceGuardGroups;
        public float maxSurfaceGuardCorrection;
        public float maxClearanceLossBefore;
        public float maxExpansion;
        public int cappedGroups;
        public float maxCappedCorrection;
        public int islandPropagationCandidateGroups;
        public int islandPropagationRejectedGroups;
        public int propagatedIslandGroups;
        public int islandPropagationCandidateComponents;
        public int islandPropagationPropagatedComponents;
        public int islandPropagationRejectedNoSupportGroups;
        public int islandPropagationRejectedUnstableGroups;
        public int islandPropagationRejectedInsufficientSupportGroups;
        public int islandPropagationRejectedWeakDonorGroups;
        public int islandPropagationRejectedWeightGroups;
        public int islandPropagationRejectedBudgetGroups;
        public float maxPropagatedIslandCorrection;
        public float maxIslandPropagationSupportDistance;
        public ReFitIslandPropagationDebugData islandPropagationDebug;

        public bool HasCorrections => outwardGroups > 0 || inwardGroups > 0 || surfaceGuardGroups > 0 ||
                                      cappedGroups > 0 || propagatedIslandGroups > 0 ||
                                      islandPropagationCandidateGroups > 0 || islandPropagationRejectedGroups > 0;

        public void Add(ReFitClearanceCorrectionStats other)
        {
            if (other == null) return;
            eligibleGroups += other.eligibleGroups;
            outwardGroups += other.outwardGroups;
            inwardGroups += other.inwardGroups;
            maxOutwardCorrection = Mathf.Max(maxOutwardCorrection, other.maxOutwardCorrection);
            maxInwardCorrection = Mathf.Max(maxInwardCorrection, other.maxInwardCorrection);
            maxPenetrationBefore = Mathf.Max(maxPenetrationBefore, other.maxPenetrationBefore);
            maxPenetrationAfter = Mathf.Max(maxPenetrationAfter, other.maxPenetrationAfter);
            finalPenetrationMeasured |= other.finalPenetrationMeasured;
            maxPenetrationAfterGuard = Mathf.Max(maxPenetrationAfterGuard, other.maxPenetrationAfterGuard);
            safetyGuardGroups += other.safetyGuardGroups;
            maxSafetyGuardCorrection = Mathf.Max(maxSafetyGuardCorrection, other.maxSafetyGuardCorrection);
            surfaceGuardSamples += other.surfaceGuardSamples;
            surfaceGuardGroups += other.surfaceGuardGroups;
            maxSurfaceGuardCorrection = Mathf.Max(maxSurfaceGuardCorrection, other.maxSurfaceGuardCorrection);
            maxClearanceLossBefore = Mathf.Max(maxClearanceLossBefore, other.maxClearanceLossBefore);
            maxExpansion = Mathf.Max(maxExpansion, other.maxExpansion);
            cappedGroups += other.cappedGroups;
            maxCappedCorrection = Mathf.Max(maxCappedCorrection, other.maxCappedCorrection);
            islandPropagationCandidateGroups += other.islandPropagationCandidateGroups;
            islandPropagationRejectedGroups += other.islandPropagationRejectedGroups;
            propagatedIslandGroups += other.propagatedIslandGroups;
            islandPropagationCandidateComponents += other.islandPropagationCandidateComponents;
            islandPropagationPropagatedComponents += other.islandPropagationPropagatedComponents;
            islandPropagationRejectedNoSupportGroups += other.islandPropagationRejectedNoSupportGroups;
            islandPropagationRejectedUnstableGroups += other.islandPropagationRejectedUnstableGroups;
            islandPropagationRejectedInsufficientSupportGroups += other.islandPropagationRejectedInsufficientSupportGroups;
            islandPropagationRejectedWeakDonorGroups += other.islandPropagationRejectedWeakDonorGroups;
            islandPropagationRejectedWeightGroups += other.islandPropagationRejectedWeightGroups;
            islandPropagationRejectedBudgetGroups += other.islandPropagationRejectedBudgetGroups;
            maxPropagatedIslandCorrection = Mathf.Max(maxPropagatedIslandCorrection, other.maxPropagatedIslandCorrection);
            maxIslandPropagationSupportDistance = Mathf.Max(maxIslandPropagationSupportDistance, other.maxIslandPropagationSupportDistance);
            if (other.islandPropagationDebug != null)
                islandPropagationDebug = other.islandPropagationDebug;
        }

        public string Summary(string label)
        {
            return $"{label}: eligible={eligibleGroups}, outward={outwardGroups}, inward={inwardGroups}, " +
                   $"maxOut={maxOutwardCorrection * 1000f:0.###}mm, maxIn={maxInwardCorrection * 1000f:0.###}mm, " +
                   $"guarded={safetyGuardGroups}, maxGuard={maxSafetyGuardCorrection * 1000f:0.###}mm, " +
                   $"surfaceSamples={surfaceGuardSamples}, surfaceGroups={surfaceGuardGroups}, maxSurfaceGuard={maxSurfaceGuardCorrection * 1000f:0.###}mm, " +
                   $"capped={cappedGroups}, maxCapped={maxCappedCorrection * 1000f:0.###}mm, " +
                   $"islandCandidates={islandPropagationCandidateGroups}, islandRejected={islandPropagationRejectedGroups}, " +
                   $"islandPropagated={propagatedIslandGroups}, islandComponents={islandPropagationCandidateComponents}/{islandPropagationPropagatedComponents}, " +
                   $"islandRejects(noSupport={islandPropagationRejectedNoSupportGroups}, unstable={islandPropagationRejectedUnstableGroups}, insufficientSupport={islandPropagationRejectedInsufficientSupportGroups}, weakDonor={islandPropagationRejectedWeakDonorGroups}, weight={islandPropagationRejectedWeightGroups}, budget={islandPropagationRejectedBudgetGroups}), " +
                   $"maxIslandPropagated={maxPropagatedIslandCorrection * 1000f:0.###}mm, " +
                   $"maxIslandSupportDistance={maxIslandPropagationSupportDistance * 1000f:0.###}mm, " +
                   $"maxPenetrationBefore={maxPenetrationBefore * 1000f:0.###}mm, " +
                   (finalPenetrationMeasured ? $"maxPenetrationAfter={maxPenetrationAfter * 1000f:0.###}mm, " : "") +
                   $"maxPenetrationAfterGuard={maxPenetrationAfterGuard * 1000f:0.###}mm, " +
                   $"maxClearanceLossBefore={maxClearanceLossBefore * 1000f:0.###}mm, maxExpansion={maxExpansion * 1000f:0.###}mm.";
        }
    }

    /// <summary>Group-level state of topology-independent garment island propagation.</summary>
    public enum ReFitIslandPropagationStatus
    {
        None = 0,
        Candidate = 1,
        Applied = 2,
        RejectedNoSupport = 3,
        RejectedUnstableSupport = 4,
        RejectedWeakDonor = 5,
        RejectedInsufficientComponentSupport = 6,
        RejectedWeight = 7,
        RejectedBudget = 8
    }

    /// <summary>Per-group diagnostics for disconnected garment island propagation.</summary>
    [Serializable]
    public class ReFitIslandPropagationDebugData
    {
        public ReFitIslandPropagationDebugPoint[] groups;
    }

    /// <summary>One propagation decision, stored by welded group index.</summary>
    [Serializable]
    public class ReFitIslandPropagationDebugPoint
    {
        public int groupIndex;
        public int componentIndex = -1;
        public int componentSize;
        public int supportComponentIndex = -1;
        public int supportGroupIndex = -1;
        public ReFitIslandPropagationStatus status;
        public string reason;
        public float supportDistance;
        public float receiverWeight;
        public float currentCorrectionMagnitude;
        public float targetCorrectionMagnitude;
        public float appliedCorrectionMagnitude;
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

    /// <summary>Reusable source-to-target binding data saved on generated assets for later target-space blendshape transfers.</summary>
    [Serializable]
    public class ReFitGeneratedAssetMetadataData
    {
        public string targetIdentity;
        public string assetIdentity;
        public string settingsIdentity;
        public string bindingSettingsIdentity;
        /// <summary>Fitted with the different-base coverage (and drape): shapes added later are covered the same way.</summary>
        public bool coverDifferentBaseBody;
        /// <summary>Covered as made for another body (pieces carried, limbs covered): shapes added later keep those guards.</summary>
        public bool madeForAnother;
        public string primaryShapeName;
        public int groupCount;
        public int targetBodyVertexCount;
        public int targetBodyTriangleIndexCount;
        public int targetBodyBoneCount;
        public bool hasDeltaWorldToLocal;
        public Matrix4x4 deltaWorldToLocal;
        public Matrix4x4[] targetBodyShapeBoneMatrices;
        public bool[] targetBodyShapeBoneValid;
        public int[] transferTriangles;
        public Vector3[] transferBarycentrics;
        public float[] falloff;
        public float[] upperBodyHemWeights;
        public float[] openBoundaryWeights;
        public bool[] clearanceEligible;
        public float[] sourceClearance;
        public float[] sourcePrimaryExpansion;
        public Vector3[] sourceBodyPointLocal;
        public Vector3[] sourceBodyPointFromRefitLocalOffset;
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
                groupCount = groupCount,
                targetBodyVertexCount = targetBodyVertexCount,
                targetBodyTriangleIndexCount = targetBodyTriangleIndexCount,
                targetBodyBoneCount = targetBodyBoneCount,
                hasDeltaWorldToLocal = hasDeltaWorldToLocal,
                deltaWorldToLocal = deltaWorldToLocal,
                targetBodyShapeBoneMatrices = targetBodyShapeBoneMatrices != null
                    ? (Matrix4x4[])targetBodyShapeBoneMatrices.Clone()
                    : null,
                targetBodyShapeBoneValid = targetBodyShapeBoneValid != null
                    ? (bool[])targetBodyShapeBoneValid.Clone()
                    : null,
                transferTriangles = transferTriangles != null ? (int[])transferTriangles.Clone() : null,
                transferBarycentrics = transferBarycentrics != null ? (Vector3[])transferBarycentrics.Clone() : null,
                falloff = falloff != null ? (float[])falloff.Clone() : null,
                upperBodyHemWeights = upperBodyHemWeights != null ? (float[])upperBodyHemWeights.Clone() : null,
                openBoundaryWeights = openBoundaryWeights != null ? (float[])openBoundaryWeights.Clone() : null,
                clearanceEligible = clearanceEligible != null ? (bool[])clearanceEligible.Clone() : null,
                sourceClearance = sourceClearance != null ? (float[])sourceClearance.Clone() : null,
                sourcePrimaryExpansion = sourcePrimaryExpansion != null ? (float[])sourcePrimaryExpansion.Clone() : null,
                sourceBodyPointLocal = sourceBodyPointLocal != null ? (Vector3[])sourceBodyPointLocal.Clone() : null,
                sourceBodyPointFromRefitLocalOffset = sourceBodyPointFromRefitLocalOffset != null
                    ? (Vector3[])sourceBodyPointFromRefitLocalOffset.Clone()
                    : null,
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
        public int islandPropagationComponentIndex = -1;
        public int islandPropagationComponentSize;
        public int islandPropagationSupportComponentIndex = -1;
        public int islandPropagationSupportGroupIndex = -1;
        public ReFitIslandPropagationStatus islandPropagationStatus;
        public string islandPropagationReason;
        public float islandPropagationSupportDistance;
        public float islandPropagationReceiverWeight;
        public float islandPropagationCurrentCorrectionMagnitude;
        public float islandPropagationTargetCorrectionMagnitude;
        public float islandPropagationAppliedCorrectionMagnitude;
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
        /// <summary>Aggregate stats for the clearance correction pass, when enabled.</summary>
        public ReFitClearanceCorrectionStats clearanceCorrectionStats;
        /// <summary>Debug-only island propagation decisions from the primary clearance correction pass.</summary>
        public ReFitIslandPropagationDebugData primaryIslandPropagationDebug;
        /// <summary>Debug-only island propagation decisions from the latest transferred-shape clearance correction pass.</summary>
        public ReFitIslandPropagationDebugData transferredIslandPropagationDebug;
        /// <summary>Debug-only primary field before clearance correction.</summary>
        public Vector3[] debugPrimaryRawLocalDeltas;
        /// <summary>Debug-only transferred fields before clearance correction, aligned with <see cref="secondaryShapeNames"/>.</summary>
        public Vector3[][] debugSecondaryRawLocalDeltas;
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
