using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using Orbiters.Toolkit.Meshes;

namespace Orbiters.ReFit
{
    /// <summary>
    /// The ReFit geometry engine. Produces a <see cref="ReFitComputation"/> (new mesh with "refit"
    /// blendshape(s), optional new skinning) from a <see cref="ReFitRequest"/> without saving assets or
    /// touching the scene — the editor layer applies the result.
    ///
    /// Two entry points:
    /// <see cref="Run"/> — synchronous (blocks until done);
    /// <see cref="RunCoroutine"/> — editor-coroutine friendly: scene access happens up front on the main
    /// thread, the heavy geometry runs on a background thread, and the mesh is baked back on the main thread.
    /// </summary>
    public partial class ReFitEngine
    {
        private readonly int shapeWorkers;

        /// <summary>Limits concurrent blendshape frames; zero chooses a bounded CPU-based default.</summary>
        public ReFitEngine() : this(0) { }

        public ReFitEngine(int maxShapeWorkers)
        {
            shapeWorkers = maxShapeWorkers > 0 ? Math.Min(8, maxShapeWorkers)
                : Math.Min(8, Math.Max(1, Environment.ProcessorCount / 2));
        }

        // ------------------------------------------------------------------
        // Public API
        // ------------------------------------------------------------------

        /// <summary>Runs the full computation synchronously.</summary>
        public ReFitComputation Run(ReFitRequest request, ReFitProgress progress = null) =>
            Run(request, progress, CancellationToken.None);

        public ReFitComputation Run(ReFitRequest request, ReFitProgress progress,
            CancellationToken cancellationToken)
        {
            State state = null;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var watch = System.Diagnostics.Stopwatch.StartNew();
                state = Prepare(request, progress);
                ReportPhase(state, "Staging", watch);
                state.cancellationToken = cancellationToken;
                if (state.failed) return state.comp;
                ComputeGeometry(state);
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Invoke(0.85f, "Baking the mesh");
                cancellationToken.ThrowIfCancellationRequested();
                watch.Restart();
                Bake(state);
                ReportPhase(state, "Baking", watch);
            }
            catch (OperationCanceledException)
            {
                if (state == null) state = new State();
                state.comp.success = false;
                state.comp.report.Warn("refit-cancelled", "ReFit was cancelled before application.");
            }
            catch (Exception e)
            {
                if (state == null) state = new State();
                state.comp.success = false;
                state.comp.report.Error("refit-exception", $"Unexpected error: {e.Message}\n{e.StackTrace}");
            }
            finally { DestroyOwnedTemplate(state); }
            NotifyCompletion(progress, state.comp.report);
            return state.comp;
        }

        // A main-thread phase's time, reported as the background phases are (phase-timing).
        private static void ReportPhase(State state, string phase, System.Diagnostics.Stopwatch watch) =>
            state?.Report.Info("phase-timing", $"{phase}: {watch.Elapsed.TotalMilliseconds:F1} ms");

        private static void NotifyCompletion(ReFitProgress progress, ReFitReport report)
        {
            // Output already exists; a UI callback must not prevent its owner receiving it.
            try { progress?.Invoke(1f, "Done"); }
            catch (Exception e) { report.Warn("progress-callback", e.Message); }
        }

        /// <summary>
        /// Runs the computation as an editor coroutine: yield it from any coroutine runner. The heavy geometry
        /// is computed on a background thread so the editor stays responsive. <paramref name="onComplete"/> is
        /// invoked on the main thread with the result.
        /// </summary>
        public IEnumerator RunCoroutine(ReFitRequest request, ReFitProgress progress, Action<ReFitComputation> onComplete) =>
            RunCoroutine(request, progress, onComplete, CancellationToken.None);

        public IEnumerator RunCoroutine(ReFitRequest request, ReFitProgress progress, Action<ReFitComputation> onComplete,
            CancellationToken cancellationToken) => RunCoroutineCore(request?.Clone(), progress, onComplete, cancellationToken);

        private IEnumerator RunCoroutineCore(ReFitRequest request, ReFitProgress progress, Action<ReFitComputation> onComplete,
            CancellationToken cancellationToken)
        {
            State state;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                state = Prepare(request, progress);
                ReportPhase(state, "Staging", watch);
            }
            catch (OperationCanceledException)
            {
                var cancelled = new ReFitComputation();
                cancelled.report.Warn("refit-cancelled", "ReFit was cancelled before staging.");
                onComplete?.Invoke(cancelled);
                yield break;
            }
            catch (Exception e)
            {
                var comp = new ReFitComputation();
                comp.report.Error("staging-exception", $"Unexpected error while staging: {e.Message}");
                onComplete?.Invoke(comp);
                yield break;
            }

            if (state.failed)
            {
                onComplete?.Invoke(state.comp);
                yield break;
            }

            using (var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                state.cancellationToken = lifetime.Token;
                try
                {
                    var task = Task.Run(() =>
                    {
                        try { ComputeGeometry(state); }
                        catch (Exception e) { state.backgroundError = e; }
                    });

                    while (!task.IsCompleted)
                    {
                        progress?.Invoke(0.25f + Mathf.Clamp01(state.backgroundProgress) * 0.6f, state.backgroundLabel);
                        yield return null;
                    }

                    if (state.cancellationToken.IsCancellationRequested)
                    {
                        state.comp.report.Warn("refit-cancelled", "ReFit was cancelled before application.");
                        onComplete?.Invoke(state.comp);
                        yield break;
                    }
                    if (state.backgroundError != null)
                    {
                        state.comp.report.Error("refit-exception",
                            $"Unexpected error during computation: {state.backgroundError.Message}\n{state.backgroundError.StackTrace}");
                        onComplete?.Invoke(state.comp);
                        yield break;
                    }

                    progress?.Invoke(0.9f, "Baking the mesh");
                    try
                    {
                        state.cancellationToken.ThrowIfCancellationRequested();
                        watch.Restart();
                        Bake(state);
                        ReportPhase(state, "Baking", watch);
                    }
                    catch (OperationCanceledException)
                    {
                        state.comp.report.Warn("refit-cancelled", "ReFit was cancelled before baking.");
                    }
                    catch (Exception e)
                    {
                        state.comp.report.Error("refit-exception", $"Unexpected error while baking: {e.Message}");
                    }
                    NotifyCompletion(progress, state.comp.report);
                    onComplete?.Invoke(state.comp);
                }
                finally
                {
                    // Disposing the enumerator must not leave a worker producing a result nobody owns.
                    // Workers use captured arrays only; cancellation is observed at phase boundaries.
                    lifetime.Cancel();
                    DestroyOwnedTemplate(state);
                }
            }
        }

        /// <summary>
        /// Dry run: stages the avatars, checks armature matching, proportions and blendshape availability, and
        /// returns the diagnostics without computing any geometry.
        /// </summary>
        public ReFitReport Validate(ReFitRequest request)
        {
            var report = new ReFitReport();
            if (!ValidateRequest(request, report)) return report;
            using (var stage = PoseNormalizer.CreateStage(request, report))
            {
                if (stage == null) return report;
                ProportionChecker.Check(stage, request.settings ?? new ReFitSettings(), report);
                ValidateShapes(request, stage.targetBody, report);
            }
            return report;
        }

        /// <summary>
        /// The part of <see cref="Validate"/> that stages the avatars (armature matching, proportions): it does not depend on
        /// the requested blendshapes, so it holds for every shape choice of the same avatars and asset.
        /// </summary>
        public ReFitReport ValidateStaging(ReFitRequest request)
        {
            var report = new ReFitReport();
            if (!ValidateRequest(request, report, false)) return report;
            using (var stage = PoseNormalizer.CreateStage(request, report))
                if (stage != null) ProportionChecker.Check(stage, request.settings ?? new ReFitSettings(), report);
            return report;
        }

        /// <summary>The part of <see cref="Validate"/> about the requested blendshapes, on the target body (no staging).</summary>
        public static void ValidateShapes(ReFitRequest request, SkinnedMeshRenderer targetBody, ReFitReport report)
        {
            if (request != null && request.mode != ReFitMode.MeshToMesh && RequestedShapeNames(request).Count == 0)
            {
                report.Error("missing-blendshape", "Blendshape transfer needs at least one target body blendshape name.");
                return;
            }
            var names = RequestedShapeNames(request);
            if (names.Count == 0 || targetBody == null || targetBody.sharedMesh == null) return;
            int found = 0;
            foreach (var name in names)
            {
                if (targetBody.sharedMesh.GetBlendShapeIndex(name) >= 0) found++;
                else report.Warn("blendshape-not-found", $"Blendshape '{name}' was not found on the target body '{targetBody.name}'.");
            }
            if (found == 0 && request.mode != ReFitMode.MeshToMesh)
                report.Error("blendshapes-missing", "None of the requested blendshapes exist on the target body.");
        }

        // ------------------------------------------------------------------
        // State
        // ------------------------------------------------------------------

        private class ShapeTask
        {
            public string sourceName;
            public int shapeIndex;
            public float mirrorWeight;
            /// <summary>
            /// How much of its frame the target shows (0..1, as Unity applies the shape at <see cref="mirrorWeight"/>): the target
            /// is fitted with it, and the clothing shape is the drape taking it away, per frame. 0: fitted at zero, the clothing
            /// shape is the drape adding it.
            /// </summary>
            public float shown;
            /// <summary>The weight (percent) the clothing is made over it at: what it was made with, else what the target has.</summary>
            public float wornWeight;
            /// <summary>Why the shape could not be transferred; null: it could.</summary>
            public volatile string failure;
            /// <summary>The body shape's frames, each transferred on its own so in-between frames keep their geometry.</summary>
            public List<ShapeFrame> frames = new List<ShapeFrame>();
        }

        private class ShapeFrame
        {
            public float weight;
            /// <summary>Mesh-local frame deltas on the target body (captured on the main thread).</summary>
            public Vector3[] deltas;
            public string identity;
            // background results
            public Vector3[] localDeltas;
            public Vector3[] normalDeltas;
            public Vector3[] tangentDeltas;
            public readonly List<Vector3[]> layerDeltas = new List<Vector3[]>();
        }

        private class State
        {
            public ReFitRequest request;
            public Mesh ownedTemplateMesh;
            public ReFitSettings settings;
            public ReFitComputation comp = new ReFitComputation();
            public bool failed;
            public bool wantMesh;
            public bool replace;
            public bool sourceIsTarget;
            // The clothing took the source's pose from elsewhere (NormalizedStage.assetReposed).
            public bool assetReposed;

            public MeshSnapshot asset;
            public ReFitTubeField tubes;
            public MeshSnapshot sourceBody;   // null when not wantMesh; == targetBasis when source == target
            public MeshSnapshot targetBasis;
            /// <summary>The target without the followed shapes it shows (see <see cref="ShapeTask.shown"/>), or null when it shows none.</summary>
            public MeshSnapshot targetBare;
            public readonly List<MeshSnapshot> coverageLayers = new List<MeshSnapshot>();
            // Each layer's vertices as authored (before its own refit), when the layer order is kept.
            public readonly List<Vector3[]> coverageLayersAuthored = new List<Vector3[]>();
            // Each layer's name, read on the main thread for the coverage diagnostics.
            public readonly List<string> coverageLayerNames = new List<string>();
            // The clothing was made for another body than the source (see AuthoredUnder): it goes around the source first.
            public bool madeForAnother;
            public MeshBvh targetBvh;
            /// <summary>The source body laid onto the target, or null (shapes only; one body on which nothing is fitted anew).</summary>
            public ReFitBodyRegistration registration;
            /// <summary>Per source body bone, the transform carrying it onto the target skeleton (see SkeletonRetarget), or null.</summary>
            public Matrix4x4[] sourceBoneRetarget;
            /// <summary>The clothing on the target, draping the shape frames.</summary>
            public ReFitClothFit clothFit;
            // Each group's matching point on the target body for its source match (the same anatomical point), for debugging.
            public SurfaceBinding[] chainedTargetBindings;
            public List<ShapeTask> shapes = new List<ShapeTask>();

            public BodyRegion[] assetGroupRegions;
            public BodyRegion[] sourceTriRegions;
            public BodyRegion[] targetTriRegions;
            // Per target vertex, how much of its skinning is the legs', the feet not (LegShares).
            public float[] targetLegShares;
            // Every region of each triangle (SurfaceBindingSolver.RegionMask bits), for binding across transition bands.
            public int[] sourceTriRegionMasks;
            public int[] targetTriRegionMasks;
            // For matches from the other body or the fitted clothing: a limb's region also accepts torso skin.
            public int[] targetTriCrossMasks;

            // bone plan (resolved on the main thread; weights computed in the background)
            public Matrix4x4[] newBindposes;
            public int[] assetBoneToNew;
            /// <summary>The body the clothing takes its skin weights from, or null: it keeps those it was made with.</summary>
            public WeightTransfer.Wearer wearer;

            // background outputs
            public Vector3[] primaryLocalDeltas;
            public Vector3[] primaryNormalDeltas;
            public Vector3[] primaryTangentDeltas;
            public Vector3[] restLocalDeltas, restNormalDeltas, restTangentDeltas;
            public Vector3[] targetSpaceBaseLocalDeltas;
            public Vector3[] targetSpaceBaseGroupDeltas;
            public string[] targetSpaceBaseShapeNames;
            public ReFitGeneratedAssetMetadataData targetSpaceMetadata;
            public string targetIdentity;
            public string settingsIdentity;
            public string bindingSettingsIdentity;
            public BoneWeight[] newWeights;
            /// <summary>Where the clothing lay (its groups' motions) when <see cref="newWeights"/> were made, and what was said about them.</summary>
            public Vector3[] weighedAs;
            public ReFitReport weightReport;
            /// <summary>Per group, by how much it lies raised from where its weights are to be taken (see BendingCover); null: nowhere.</summary>
            public Vector3[] raised;
            public ReFitWeightTransferDebugInfo weightDebug;

            // background progress
            public volatile string backgroundLabel = "Computing...";
            public float backgroundProgress;
            public Exception backgroundError;
            public CancellationToken cancellationToken;
            public readonly System.Diagnostics.Stopwatch phaseTimer = new System.Diagnostics.Stopwatch();

            public ReFitReport Report => comp.report;

            public State ForShape()
            {
                var worker = (State)MemberwiseClone();
                worker.comp = new ReFitComputation();
                return worker;
            }
        }

        // ------------------------------------------------------------------
        // Phase 1: Prepare (main thread — all scene/Unity-object access)
        // ------------------------------------------------------------------

        private State Prepare(ReFitRequest request, ReFitProgress progress)
        {
            request = request?.Clone();
            var state = new State { request = request, settings = request?.settings ?? new ReFitSettings() };
            var report = state.Report;

            if (!ValidateRequest(request, report)) { state.failed = true; return state; }
            progress?.Invoke(0.02f, "Staging avatars");
            // With Burst compilation off the [BurstCompile] entries run as managed code. The solver and smoothing kernels compute
            // in double with bit-equal managed twins, so they agree; the hierarchy's queries (float, Toolkit's BvhKernels) may round
            // differently in the last bit, and every stage reads them: the fit is then not exactly the one a machine with Burst
            // on makes. Registrations computed so are cached under a key of their own (ReFitBodyRegistration.Build).
            // Compiles every hierarchy query before the first parallel pass (a one-time stall per editor session the first time
            // Burst meets them, under the progress bar; MeshBvh.WarmUp): no result of the run mixes managed and Burst code.
            ReFitRegistrationLoops.WarmUp();
            ReFitFieldLoops.WarmUp();
            WeightDiffusion.WarmUp();
            ReFitClothFit.WarmUp();
            if (!MeshBvh.WarmUp())
                report.Warn("burst-off", "Burst compilation is off (Jobs > Burst) or failed: ReFit runs slower, and its surface queries may round differently, so results can differ slightly from a machine with Burst on.");

            using (var stage = PoseNormalizer.CreateStage(request, report))
            {
                if (stage == null) { state.failed = true; return state; }
                state.comp.assetRendererPath = stage.assetRendererPath;
                state.sourceIsTarget = stage.sourceIsTarget;
                state.wantMesh = request.mode != ReFitMode.Blendshape;
                ProportionChecker.Check(stage, state.settings, report);

                // Resolve requested blendshapes
                var requestedNames = RequestedShapeNames(request);
                foreach (var name in requestedNames.ToArray())
                {
                    int idx = stage.targetBody.sharedMesh.GetBlendShapeIndex(name);
                    if (idx < 0)
                    {
                        report.Warn("blendshape-not-found",
                            $"Blendshape '{name}' was not found on the target body '{stage.targetBody.name}'; skipped.");
                        continue;
                    }
                    var shape = new ShapeTask
                    {
                        sourceName = name,
                        shapeIndex = idx,
                        mirrorWeight = stage.targetBody.GetBlendShapeWeight(idx)
                    };
                    if (ReadFrames(shape, stage.targetBody.sharedMesh)) state.shapes.Add(shape);
                    else
                    {
                        requestedNames.Remove(name);
                        report.Warn("blendshape-broken", $"Blendshape '{name}' of '{stage.targetBody.name}' is damaged (positions that are no numbers, or no " +
                                                         "frames in order): skipped. The clothing is fitted without it.");
                    }
                }
                if (request.mode != ReFitMode.MeshToMesh && state.shapes.Count == 0)
                {
                    report.Error("blendshapes-missing", "None of the requested blendshapes can be read from the target body.");
                    state.failed = true;
                    return state;
                }

                // Clothing fitted from another body is fitted on the target as it shows, the followed shapes it shows included:
                // their clothing shapes take them away from that fit. Clothing given shapes alone made with followed shapes
                // the target shows gets them taken away the same way, and its rest gives them back (see MadeWithShownShapes).
                // The others are fitted at zero.
                bool targetSpace = ShouldUseTargetSpaceBaseBlendshape(request, stage);
                var metadata = targetSpace ? CopyGeneratedMetadata(stage.assetRenderer) : null;
                var made = state.wantMesh ? null : request.madeWithShapes;
                var zeroed = state.wantMesh
                    ? ReFitWornShapes.FittedAtZero(stage.targetBody, request.wornBodyShapes, requestedNames, stage.sourceBody != stage.targetBody)
                    : ShapesOnlyFittedAtZero(request, stage, requestedNames, metadata, report);
                var followedShown = new List<string>();
                foreach (var shape in state.shapes)
                {
                    if (zeroed.Contains(shape.sourceName)) continue;
                    shape.shown = ReFitWornShapes.Shown(stage.targetBody, shape.sourceName, request.wornBodyShapes, made);
                    shape.wornWeight = made != null && made.TryGetValue(shape.sourceName, out float madeWeight) ? madeWeight : shape.mirrorWeight;
                    followedShown.Add(shape.sourceName + " " + shape.wornWeight.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture));
                }
                if (followedShown.Count > 0)
                    report.Info("followed-shapes-shown", state.wantMesh
                        ? "Fitted with the shapes it follows as the target shows them (" + string.Join(", ", followedShown) + "): their clothing shapes take them away from the fit."
                        : "Made with the shapes it follows (" + string.Join(", ", followedShown) + "): their clothing shapes take them away, and its rest gives them back.");

                // Snapshots
                progress?.Invoke(0.08f, "Capturing meshes");
                var originalTarget = request.targetBodyRenderer;
                if (originalTarget == null)
                {
                    var path = ReFitUtility.IndexPath(stage.targetBody.transform, stage.targetRoot.transform);
                    var originalTransform = ReFitUtility.ResolvePath(request.targetAvatar.transform, path);
                    originalTarget = originalTransform != null ? originalTransform.GetComponent<SkinnedMeshRenderer>() : null;
                }
                // Shapes added to clothing fitted across bases are covered as the fit's own were, whoever asks.
                if (metadata != null && metadata.coverDifferentBaseBody && !state.settings.coverDifferentBaseBody)
                {
                    state.settings.coverDifferentBaseBody = true;
                    report.Info("coverage-kept", "The clothing was fitted from another base: its new shapes are covered like the fit.");
                }
                // Its pieces follow the fabric held over the garments worn under it, as in the fit.
                if (metadata != null && metadata.madeForAnother) state.madeForAnother = true;
                state.targetIdentity = ReFitCacheIdentity.Renderer(originalTarget, false);
                string worn = ReFitWornShapes.Describe(stage.targetBody, request.wornBodyShapes);
                if (worn.Length > 0)
                {
                    // The body as worn is another body: fits made on the bare one are not reused.
                    state.targetIdentity += "|worn:" + worn;
                    report.Info("worn-body-shapes", "Fitted on the bodies as the clothing is worn: " + worn + ".");
                }
                string shown = ReFitWornShapes.DescribeShown(stage.targetBody, request.wornBodyShapes, zeroed, made);
                if (shown.Length > 0)
                {
                    state.targetIdentity += "|shown:" + shown;
                    report.Info("shown-body-shapes", "Fitted on the target as it shows: " + shown + ".");
                }
                state.settingsIdentity = ReFitCacheIdentity.Settings(state.settings);
                state.bindingSettingsIdentity = ReFitCacheIdentity.BindingSettings(state.settings);
                Dictionary<int, float> assetShapeOverrides = null;
                if (targetSpace)
                {
                    state.targetSpaceMetadata = metadata;
                    if (state.targetSpaceMetadata != null &&
                        (string.IsNullOrEmpty(state.targetSpaceMetadata.targetIdentity) ||
                         state.targetSpaceMetadata.targetIdentity != state.targetIdentity ||
                         state.targetSpaceMetadata.bindingSettingsIdentity != state.bindingSettingsIdentity ||
                         state.targetSpaceMetadata.assetIdentity != ReFitCacheIdentity.Renderer(request.assetRenderer, true)))
                    {
                        report.Warn("transfer-cache-invalidated", "Mesh topology, skinning or pose changed (or provenance is missing); rebuilding target bindings.");
                        state.targetSpaceMetadata = null;
                    }
                    assetShapeOverrides = BuildTargetSpaceBaseBlendshapeOverrides(
                        stage.assetRenderer,
                        requestedNames,
                        state.settings,
                        state.targetSpaceMetadata?.primaryShapeName,
                        out state.targetSpaceBaseLocalDeltas,
                        out state.targetSpaceBaseShapeNames);
                    if (state.targetSpaceBaseShapeNames != null && state.targetSpaceBaseShapeNames.Length > 0)
                    {
                        report.Info("target-space-base-blendshape",
                            $"Using active base blendshape(s) '{string.Join(", ", state.targetSpaceBaseShapeNames)}' as the already-fitted target-space deformation.");
                    }
                }

                state.asset = MeshSnapshot.Capture(stage.assetRenderer, true, assetShapeOverrides, report);
                state.assetReposed = stage.assetReposed;
                if (stage.skinnedAssetNormals != null)
                {
                    var toWorld = state.asset.rendererLocalToWorld.inverse.transpose;
                    state.asset.worldNormals = Array.ConvertAll(stage.skinnedAssetNormals, normal => toWorld.MultiplyVector(normal).normalized);
                }
                if (state.targetSpaceBaseLocalDeltas != null)
                    state.targetSpaceBaseGroupDeltas = ToRendererWorldGroupDeltas(
                        state.asset,
                        state.targetSpaceBaseLocalDeltas,
                        state.targetSpaceMetadata);
                state.targetBasis = MeshSnapshot.Capture(stage.targetBody, false,
                    ReFitWornShapes.AsShown(stage.targetBody, request.wornBodyShapes, zeroed, made), report);
                if (followedShown.Count > 0)
                    state.targetBare = MeshSnapshot.Capture(stage.targetBody, false,
                        ReFitWornShapes.AsShown(stage.targetBody, request.wornBodyShapes, requestedNames), report);
                if (state.wantMesh)
                    state.sourceBody = stage.sourceBody == stage.targetBody
                        ? state.targetBasis
                        : stage.sourceSurface ?? MeshSnapshot.Capture(stage.sourceBody, false,
                            ReFitWornShapes.Overrides(stage.sourceBody, request.wornBodyShapes), report);

                // Regions
                progress?.Invoke(0.16f, "Classifying body regions");
                var sourceRegions = HumanoidBoneMapper.ClassifyBones(stage.sourceRoot, stage.sourceHumanMap);
                var targetRegions = stage.sourceIsTarget ? sourceRegions : HumanoidBoneMapper.ClassifyBones(stage.targetRoot, stage.targetHumanMap);
                state.targetTriRegions = TriangleRegions(state.targetBasis, targetRegions);
                state.targetLegShares = LegShares(state.targetBasis, targetRegions, stage.targetHumanMap);
                state.targetTriRegionMasks = TriangleRegionMasks(state.targetBasis, targetRegions);
                state.targetTriCrossMasks = LimbsAcceptTorso(state.targetTriRegionMasks);
                state.sourceTriRegionMasks = state.wantMesh && state.sourceBody != state.targetBasis
                    ? TriangleRegionMasks(state.sourceBody, sourceRegions)
                    : state.targetTriRegionMasks;
                state.sourceTriRegions = state.wantMesh && state.sourceBody != state.targetBasis
                    ? TriangleRegions(state.sourceBody, sourceRegions)
                    : state.targetTriRegions;
                state.assetGroupRegions = AssetGroupRegions(state.asset, stage, sourceRegions);
                if (state.wantMesh && state.sourceBody != state.targetBasis)
                    state.sourceBoneRetarget = SkeletonRetarget(stage, stage.sourceBody);

                // Bone plan (no weight transfer here — that runs in the background)
                state.replace = state.settings.replaceArmature && state.wantMesh && !stage.sourceIsTarget && !state.asset.rigid;
                if (state.replace && ArmatureMatchesTarget(stage, state.asset, out int sameBones))
                {
                    state.replace = false;
                    report.Info("armature-kept-same-skeleton",
                        $"Kept the clothing's armature: its {sameBones} weighted bones already stand on the target's skeleton.");
                }
                if (state.replace)
                {
                    progress?.Invoke(0.2f, "Resolving the target armature");
                    state.replace = BuildBonePlan(stage, state.asset, state.comp, report, out state.newBindposes, out state.assetBoneToNew);
                    if (!state.replace)
                        report.Warn("armature-replace-skipped", "Could not build the target bone plan; keeping the asset's original armature.");
                }
                state.comp.armatureReplaced = state.replace;
                // Clothing that keeps hanging on the source avatar's bones keeps its weights.
                if (state.settings.transferWeights && state.wantMesh && !state.asset.rigid && !state.targetBasis.rigid &&
                    state.targetBasis.boneWeights != null && (state.replace || !stage.assetOnSourceAvatar))
                {
                    if (!state.replace) state.assetBoneToNew = Enumerable.Range(0, state.asset.bones.Length).ToArray();
                    state.wearer = DescribeWearer(stage, state.asset, state.targetBasis, state.assetBoneToNew, NewBoneCount(state));
                }
                CaptureCoverageLayers(state, stage);
                state.ownedTemplateMesh = stage.TakeAssetMesh();
            } // stage disposed: everything below works on captured arrays only

            return state;
        }

        // The mesh-local deltas of a body shape, per frame (main thread: Mesh API). False when they cannot be used.
        private static bool ReadFrames(ShapeTask shape, Mesh body)
        {
            int frameCount = body.GetBlendShapeFrameCount(shape.shapeIndex);
            for (int f = 0; f < frameCount; f++)
            {
                var deltas = new Vector3[body.vertexCount];
                body.GetBlendShapeFrameVertices(shape.shapeIndex, f, deltas, null, null);
                float weight = body.GetBlendShapeFrameWeight(shape.shapeIndex, f);
                if (f > 0 && !(weight > shape.frames[f - 1].weight) || !MeshSnapshot.Usable(deltas)) return false;
                shape.frames.Add(new ShapeFrame { weight = weight, deltas = deltas, identity = ReFitCacheIdentity.Shape(deltas) });
            }
            return frameCount > 0;
        }

        private static void DestroyOwnedTemplate(State state)
        {
            if (state?.ownedTemplateMesh != null) UnityEngine.Object.DestroyImmediate(state.ownedTemplateMesh);
            if (state != null) state.ownedTemplateMesh = null;
        }

        /// <summary>
        /// The followed shapes clothing given shapes alone is fitted at zero for: those the target does not show, those a refit
        /// of it already follows (its refit shape gives them back), and those it was not made with. What it was made with is
        /// what the request says (<see cref="ReFitRequest.madeWithShapes"/>), else which body it lies over
        /// (<see cref="ReFitWornShapes.MadeWithShown"/>): made on the base before the body was shaped, it follows the shape
        /// from zero; made over the shape, it is taken away and given back.
        /// </summary>
        private static List<string> ShapesOnlyFittedAtZero(ReFitRequest request, NormalizedStage stage, List<string> followed,
            ReFitGeneratedAssetMetadataData metadata, ReFitReport report)
        {
            var body = stage.targetBody;
            var made = request.madeWithShapes;
            var zeroed = ReFitWornShapes.FittedAtZero(body, request.wornBodyShapes, followed, true, made);
            var refitted = new HashSet<string>(metadata?.transferredShapes?.Select(shape => shape.sourceName) ?? Enumerable.Empty<string>());
            var unknown = new List<string>();
            foreach (var name in followed)
            {
                if (zeroed.Contains(name)) continue;
                if (refitted.Contains(name)) zeroed.Add(name);
                else if (made == null || !made.ContainsKey(name)) unknown.Add(name);
            }
            if (unknown.Count == 0) return zeroed;

            // The clothing as it is worn over the body as it shows those shapes.
            var shownBody = MeshSnapshot.Capture(body, false, ReFitWornShapes.AsShown(body, request.wornBodyShapes, zeroed, made), null);
            var index = shownBody.Index();
            var cloth = MeshSnapshot.SkinnedPositions(stage.assetRenderer, null);
            var mesh = body.sharedMesh;
            var frame = new Vector3[mesh.vertexCount];
            foreach (var name in unknown)
            {
                float shown = ReFitWornShapes.Shown(body, name, request.wornBodyShapes);
                mesh.GetBlendShapeFrameVertices(mesh.GetBlendShapeIndex(name), 0, frame, null, null);
                var motion = new Vector3[frame.Length];
                for (int i = 0; i < frame.Length; i++) motion[i] = shownBody.skinMatrices[i].MultiplyVector(frame[i]) * shown;
                bool? with = ReFitWornShapes.MadeWithShown(cloth, shownBody, index, motion);
                if (with != true) zeroed.Add(name);
                report.Info("made-with-shape", with == null
                    ? $"'{name}' moves too little of the body under the clothing to tell what it was made with: it follows the shape from zero."
                    : with.Value
                        ? $"The clothing lies over the body with '{name}' as it shows: made with it, the shape is taken away and its rest gives it back."
                        : $"The clothing lies over the body without '{name}': made before it was shown, it follows the shape from zero.");
            }
            return zeroed;
        }

        private static bool ShouldUseTargetSpaceBaseBlendshape(ReFitRequest request, NormalizedStage stage)
        {
            return request != null &&
                   stage != null &&
                   request.mode == ReFitMode.Blendshape &&
                   stage.sourceIsTarget &&
                   stage.assetInTargetSpace;
        }

        private static Dictionary<int, float> BuildTargetSpaceBaseBlendshapeOverrides(
            SkinnedMeshRenderer renderer,
            List<string> requestedTargetShapes,
            ReFitSettings settings,
            string metadataPrimaryShapeName,
            out Vector3[] baseLocalDeltas,
            out string[] baseShapeNames)
        {
            baseLocalDeltas = null;
            baseShapeNames = null;
            var mesh = renderer != null ? renderer.sharedMesh : null;
            if (mesh == null || mesh.blendShapeCount == 0)
                return null;

            var names = new List<string>();
            var overrides = new Dictionary<int, float>();
            var accumulated = new Vector3[mesh.vertexCount];
            var scratch = new Orbiters.Toolkit.Meshes.BlendShapeEvaluation.Scratch(mesh.vertexCount);
            bool clamp = Orbiters.Toolkit.Meshes.BlendShapeEvaluation.ClampWeights;
            for (int s = 0; s < mesh.blendShapeCount; s++)
            {
                float weight = renderer.GetBlendShapeWeight(s);
                if (Mathf.Abs(weight) <= 1e-2f)
                    continue;

                string shapeName = mesh.GetBlendShapeName(s);
                if (!IsTargetSpaceBaseBlendshapeName(shapeName, requestedTargetShapes, settings, metadataPrimaryShapeName))
                    continue;

                if (mesh.GetBlendShapeFrameCount(s) == 0)
                    continue;

                Orbiters.Toolkit.Meshes.BlendShapeEvaluation.Add(mesh, s, weight, clamp, accumulated, null, scratch);

                overrides[s] = 0f;
                names.Add(shapeName);
            }

            if (names.Count == 0)
                return null;

            baseLocalDeltas = accumulated;
            baseShapeNames = names.ToArray();
            return overrides;
        }

        private static bool IsTargetSpaceBaseBlendshapeName(
            string shapeName,
            List<string> requestedTargetShapes,
            ReFitSettings settings,
            string metadataPrimaryShapeName)
        {
            if (string.IsNullOrEmpty(shapeName) || settings == null)
                return false;

            if (!string.IsNullOrEmpty(metadataPrimaryShapeName))
                return string.Equals(shapeName, metadataPrimaryShapeName, StringComparison.Ordinal);

            string baseName = settings.blendshapeName;
            if (string.IsNullOrEmpty(baseName))
                return false;

            if (requestedTargetShapes != null)
            {
                for (int i = 0; i < requestedTargetShapes.Count; i++)
                {
                    string requested = requestedTargetShapes[i];
                    if (string.IsNullOrEmpty(requested))
                        continue;

                    string generated = settings.prefixTransferredShapes ? $"{baseName}_{requested}" : requested;
                    if (string.Equals(shapeName, generated, StringComparison.Ordinal))
                        return false;
                }
            }

            if (string.Equals(shapeName, baseName, StringComparison.Ordinal))
                return true;

            return shapeName.StartsWith(baseName + " ", StringComparison.Ordinal);
        }

        private static ReFitGeneratedAssetMetadataData CopyGeneratedMetadata(SkinnedMeshRenderer renderer)
        {
            var component = renderer != null ? renderer.GetComponent<ReFitGeneratedAssetMetadata>() : null;
            return component != null && component.data != null ? component.data.Clone() : null;
        }

        private static Vector3[] ToRendererWorldGroupDeltas(
            MeshSnapshot asset,
            Vector3[] localDeltas,
            ReFitGeneratedAssetMetadataData metadata)
        {
            if (asset == null || localDeltas == null || asset.groupRep == null)
                return null;

            int groupCount = asset.GroupCount;
            var groupDeltas = new Vector3[groupCount];
            var localToWorld = metadata != null && metadata.hasDeltaWorldToLocal
                ? metadata.deltaWorldToLocal.inverse
                : asset.rendererLocalToWorld;
            Parallel.For(0, groupCount, g =>
            {
                int rep = asset.groupRep[g];
                if (rep < 0 || rep >= localDeltas.Length)
                    return;

                groupDeltas[g] = localToWorld.MultiplyVector(localDeltas[rep]);
            });
            return groupDeltas;
        }

        private static void ApplyMetadataFalloff(ReFitGeneratedAssetMetadataData metadata, float[] falloff)
        {
            if (metadata == null || metadata.falloff == null || falloff == null ||
                metadata.falloff.Length != falloff.Length)
                return;

            Array.Copy(metadata.falloff, falloff, falloff.Length);
        }

        private static Vector3 TargetShapeDeltaToWorld(
            State state,
            MeshSnapshot targetBasis,
            int vertex,
            Vector3 localDelta)
        {
            var metadata = state?.targetSpaceMetadata;
            var matrices = metadata?.targetBodyShapeBoneMatrices;
            var valid = metadata?.targetBodyShapeBoneValid;
            var weights = targetBasis?.boneWeights;
            if (metadata != null &&
                matrices != null &&
                valid != null &&
                weights != null &&
                vertex >= 0 &&
                vertex < weights.Length &&
                metadata.targetBodyBoneCount == matrices.Length &&
                valid.Length >= matrices.Length &&
                matrices.Length > 0)
            {
                Vector3 result = Vector3.zero;
                float total = 0f;
                var bw = weights[vertex];
                AccumulateMetadataShapeDelta(ref result, ref total, matrices, valid, bw.boneIndex0, bw.weight0, localDelta);
                AccumulateMetadataShapeDelta(ref result, ref total, matrices, valid, bw.boneIndex1, bw.weight1, localDelta);
                AccumulateMetadataShapeDelta(ref result, ref total, matrices, valid, bw.boneIndex2, bw.weight2, localDelta);
                AccumulateMetadataShapeDelta(ref result, ref total, matrices, valid, bw.boneIndex3, bw.weight3, localDelta);
                if (total > 1e-6f)
                    return Mathf.Abs(total - 1f) > 1e-4f ? result / total : result;
            }

            return targetBasis.skinMatrices[vertex].MultiplyVector(localDelta);
        }

        private static void AccumulateMetadataShapeDelta(
            ref Vector3 result,
            ref float total,
            Matrix4x4[] matrices,
            bool[] valid,
            int index,
            float weight,
            Vector3 localDelta)
        {
            if (weight <= 0f || index < 0 || index >= matrices.Length || !valid[index])
                return;

            result += matrices[index].MultiplyVector(localDelta) * weight;
            total += weight;
        }

        private static Vector3[] FindCachedTransferredLocalDeltas(
            ReFitGeneratedAssetMetadataData metadata,
            string sourceName,
            int vertexCount,
            string frameIdentity,
            string settingsIdentity)
        {
            if (metadata?.transferredShapes == null || string.IsNullOrEmpty(sourceName) || vertexCount <= 0 ||
                metadata.settingsIdentity != settingsIdentity)
                return null;

            for (int i = 0; i < metadata.transferredShapes.Length; i++)
            {
                var shape = metadata.transferredShapes[i];
                if (shape == null ||
                    shape.frameIdentity != frameIdentity ||
                    !string.Equals(shape.sourceName, sourceName, StringComparison.Ordinal) ||
                    shape.localDeltas == null ||
                    shape.localDeltas.Length != vertexCount)
                    continue;

                return (Vector3[])shape.localDeltas.Clone();
            }

            return null;
        }

        private static ReFitGeneratedAssetMetadataData BuildGeneratedMetadata(
            State state,
            MeshSnapshot targetBasis,
            float[] falloff)
        {
            var asset = state?.asset;
            if (asset == null || targetBasis == null || falloff == null || asset.GroupCount == 0) return null;

            var data = new ReFitGeneratedAssetMetadataData
            {
                targetIdentity = state.targetIdentity,
                settingsIdentity = state.settingsIdentity,
                bindingSettingsIdentity = state.bindingSettingsIdentity,
                coverDifferentBaseBody = state.settings.coverDifferentBaseBody,
                madeForAnother = state.madeForAnother,
                targetBodyBoneCount = targetBasis.boneMatrices != null ? targetBasis.boneMatrices.Length : 0,
                hasDeltaWorldToLocal = true,
                deltaWorldToLocal = asset.rendererWorldToLocal,
                targetBodyShapeBoneMatrices = targetBasis.boneMatrices != null
                    ? (Matrix4x4[])targetBasis.boneMatrices.Clone()
                    : null,
                targetBodyShapeBoneValid = targetBasis.boneMatrixValid != null
                    ? (bool[])targetBasis.boneMatrixValid.Clone()
                    : null,
                falloff = (float[])falloff.Clone()
            };
            return data;
        }

        // Per target vertex, how the followed shapes the target shows move it (world): the target less the target without them.
        private static Vector3[] ShownMotion(MeshSnapshot target, MeshSnapshot bare)
        {
            var motion = new Vector3[target.worldVertices.Length];
            for (int i = 0; i < motion.Length; i++) motion[i] = target.worldVertices[i] - bare.worldVertices[i];
            return motion;
        }

        // Each group's counterpart on a target, met along the source's normal (see SurfaceBindingSolver.ChainPoint).
        private static SurfaceBinding[] Chained(State state, SurfaceBinding[] bindings, MeshSnapshot firstSnap, MeshSnapshot target, MeshBvh index)
        {
            var settings = state.settings;
            float cosMax = Mathf.Cos(settings.maxNormalAngle * Mathf.Deg2Rad);
            float chainRange = Mathf.Max(settings.maxProjectionDistance * 2f, 0.05f);
            var chained = new SurfaceBinding[bindings.Length];
            Parallel.For(0, bindings.Length, g =>
            {
                if (!bindings[g].valid) return;
                var region = state.assetGroupRegions != null ? state.assetGroupRegions[g] : BodyRegion.Unknown;
                chained[g] = SurfaceBindingSolver.ChainPoint(bindings[g].point, firstSnap.BaryNormal(bindings[g].triangle, bindings[g].bary),
                    target, index, chainRange, region, settings.filterByBoneRegion ? state.targetTriRegions : null, cosMax,
                    settings.filterByNormal, state.targetTriCrossMasks);
            });
            return chained;
        }

        private static List<string> RequestedShapeNames(ReFitRequest request)
        {
            var names = new List<string>();
            if (request == null) return names;
            if (request.targetBlendshapes != null && request.targetBlendshapes.Count > 0)
            {
                foreach (var n in request.targetBlendshapes)
                    if (!string.IsNullOrEmpty(n) && !names.Contains(n)) names.Add(n);
            }
            else if (!string.IsNullOrEmpty(request.targetBlendshape))
            {
                names.Add(request.targetBlendshape);
            }
            return names;
        }

        private static bool ValidateRequest(ReFitRequest request, ReFitReport report, bool shapes = true)
        {
            if (request == null) { report.Error("bad-request", "Request is null."); return false; }
            if (request.assetRenderer == null) { report.Error("missing-asset", "No asset renderer set."); return false; }
            if (request.targetAvatar == null) { report.Error("missing-target", "No target avatar set."); return false; }
            if (request.mode != ReFitMode.Blendshape && request.sourceAvatar == null)
            {
                report.Error("missing-source", "Mesh re-fit needs the avatar the asset was made for (source avatar).");
                return false;
            }
            if (shapes && request.mode != ReFitMode.MeshToMesh && RequestedShapeNames(request).Count == 0)
            {
                report.Error("missing-blendshape", "Blendshape transfer needs at least one target body blendshape name.");
                return false;
            }
            return true;
        }

        // ------------------------------------------------------------------
        // Phase 2: ComputeGeometry (thread-safe — captured arrays + pure math only)
        // ------------------------------------------------------------------

        private void ComputeGeometry(State state)
        {
            // The stages and what each hands the next: the bodies' hierarchies, the correspondence (bindings, the registration,
            // falloff), the fit, the shape frames, the skin weights.
            IndexBodies(state);
            var correspondence = Correspond(state);
            var fit = FitPrimary(state, correspondence);
            if (state.shapes.Count > 0) TransferShapes(state, correspondence, fit);
            TransferSkinWeights(state, fit);
            if (state.settings.captureProjectionDebug)
                state.comp.projectionDebug = BuildProjectionDebugData(state, correspondence.bindings, fit.transferBindings, correspondence.falloff);
            SetBackgroundProgress(state, 1f, "Finishing");
        }

        /// <summary>What ties the clothing to the bodies (<see cref="Correspond"/>).</summary>
        private sealed class Correspondence
        {
            /// <summary>The surface the clothing is bound to first (the source body for a mesh refit, else the target) and its hierarchy.</summary>
            public MeshSnapshot firstSnap;
            public MeshBvh firstBvh;
            /// <summary>Each welded group's point on the first surface, and its counterpart on the target.</summary>
            public SurfaceBinding[] bindings, targetBindings;
            /// <summary>How the followed shapes the target shows move it, and the target without them it is laid onto (or the target).</summary>
            public Vector3[] shownMotion;
            public MeshSnapshot laidOnto;
            public MeshBvh laidIndex;
            /// <summary>The source laid onto <see cref="laidOnto"/>, before the shown shapes carry it (or null).</summary>
            public ReFitBodyRegistration laid;
            /// <summary>Source and target are copies of one body.</summary>
            public bool sameBody;
            /// <summary>Per group, how much of the motion it takes (its distance to the first surface).</summary>
            public float[] falloff;
        }

        /// <summary>The primary fit and what the shape frames need of it (<see cref="FitPrimary"/>).</summary>
        private sealed class FitResult
        {
            /// <summary>Per welded group, the world motion of the fit (null: shapes only, no fit).</summary>
            public Vector3[] primaryGroupDeltas;
            /// <summary>Each group's point on the target as fitted, for the frames' body motion.</summary>
            public SurfaceBinding[] transferBindings;
            /// <summary>The coverage of each garment worn under it.</summary>
            public List<ReFitSurfaceCoverage> layerCoverage;
        }

        // The garment's own data, the enclosed skin of the target and every body's hierarchy (state.targetBvh).
        private static void IndexBodies(State state)
        {
            var settings = state.settings;
            var asset = state.asset;
            var targetBasis = state.targetBasis;
            int groupCount = asset.GroupCount;
            state.tubes = ReFitTubeField.Build(asset, settings.preserveClosedTubes);

            // Spatial indices
            SetBackgroundProgress(state, 0.05f, "Building spatial indices");
            // Clothing fitted across bases covers the outside of the target: skin enclosed in another part of it (a chest
            // under added breasts) must not be matched, covered or skinned to.
            bool hidesEnclosed = settings.coverDifferentBaseBody;
            // Bodies with the same content as an earlier refit's (the outfit's other pieces) share what was derived from them.
            ReFitBodyCache.Attach(targetBasis);
            ReFitBodyCache.Attach(state.targetBare);
            if (state.wantMesh) ReFitBodyCache.Attach(state.sourceBody);
            int enclosed = hidesEnclosed ? targetBasis.HideEnclosedSkin() : 0;
            // Skin enclosed under large muscles is not enclosed without them.
            if (hidesEnclosed && state.targetBare != null) state.targetBare.HideEnclosedSkin();
            if (enclosed > 0)
                state.Report.Info("enclosed-skin", $"Target body: {enclosed} triangles of skin enclosed in another part of the body are ignored.");
            state.targetBvh = targetBasis.Index();
        }

        // Binds the clothing to the first surface, carries the bindings onto the target (through the registration of two
        // bodies), and derives the falloff.
        private static Correspondence Correspond(State state)
        {
            var settings = state.settings;
            var asset = state.asset;
            var targetBasis = state.targetBasis;
            var bvhTarget = state.targetBvh;
            var bvhSource = state.wantMesh && state.sourceBody != targetBasis ? state.sourceBody.Index() : bvhTarget;
            int groupCount = asset.GroupCount;
            // Bindings to the first surface (source body for mesh refit, target body otherwise)
            SetBackgroundProgress(state, 0.15f, "Binding the asset to the body");
            var firstSnap = state.wantMesh ? state.sourceBody : targetBasis;
            var firstBvh = state.wantMesh ? bvhSource : bvhTarget;
            var firstTriRegions = state.wantMesh ? state.sourceTriRegions : state.targetTriRegions;
            var firstTriRegionMasks = state.wantMesh ? state.sourceTriRegionMasks : state.targetTriRegionMasks;
            var bindings = SurfaceBindingSolver.ComputeGroupBindings(
                asset, firstSnap, firstBvh, settings, state.assetGroupRegions, firstTriRegions, state.Report, state.tubes.groups,
                firstTriRegionMasks);

            // Chain onto the target surface
            var targetBindings = bindings;
            // The target without the followed shapes it shows (muscles at 100), or the target: the bodies alike.
            var shownMotion = state.wantMesh && state.targetBare != null ? ShownMotion(targetBasis, state.targetBare) : null;
            var laidOnto = shownMotion != null ? state.targetBare : targetBasis;
            var laidIndex = shownMotion != null ? laidOnto.Index() : bvhTarget;
            ReFitBodyRegistration laid = null;
            bool same = false;
            if (state.wantMesh)
            {
                // Two bodies: the source laid onto the target gives each source point its counterpart. Two copies of one body
                // are one body: each point is its own, and on it clothing is only fitted anew to cover it (closed tubes alone
                // never), over the shapes it shows, or closer or looser than it was made.
                same = state.sourceBody == laidOnto || SameSurface(state.sourceBody, laidOnto);
                if (same)
                {
                    if (settings.coverDifferentBaseBody && Array.IndexOf(state.tubes.groups, false) >= 0 || shownMotion != null || settings.tightness != ReFitSettings.AsMade)
                        state.registration = laid = ReFitBodyRegistration.OntoItself(state.sourceBody);
                }
                else
                {
                    SetBackgroundProgress(state, 0.2f, "Laying the bodies onto each other");
                    // Onto the bodies alike, then carried by the shown shapes with the skin it lies on: laid onto large muscles,
                    // the source reached too little of them.
                    var start = state.sourceBoneRetarget != null ? ReFitBodyRegistration.Retarget(state.sourceBody, state.sourceBoneRetarget) : null;
                    if (start != null)
                    {
                        // Only where it brings the source closer: bodies alike over different joints stay where they lie.
                        float before = MeanDistance(state.sourceBody.worldVertices, laidIndex), after = MeanDistance(start, laidIndex);
                        float most = 0f;
                        for (int v = 0; v < start.Length; v++) most = Mathf.Max(most, (start[v] - state.sourceBody.worldVertices[v]).magnitude);
                        if (after < before - RetargetGain)
                            state.Report.Info("skeleton-retarget", $"The skeletons carry the source body onto the target (up to {state.Report.Metres(most) * 1000f:0} mm; " +
                                $"{state.Report.Metres(before) * 1000f:0.0} mm from it on average before, {state.Report.Metres(after) * 1000f:0.0} mm after).");
                        else
                        {
                            state.Report.Info("skeleton-retarget", $"The skeletons would not bring the bodies closer ({state.Report.Metres(before) * 1000f:0.0} mm apart on " +
                                $"average, {state.Report.Metres(after) * 1000f:0.0} mm carried): laid onto each other from where they stand.");
                            start = null;
                        }
                    }
                    state.registration = laid = ReFitBodyRegistration.Build(state.sourceBody, state.sourceTriRegionMasks, laidOnto, laidIndex,
                        state.targetTriCrossMasks, state.cancellationToken, t => state.backgroundProgress = 0.2f + 0.1f * t, start);
                    state.Report.Info("body-registration", $"The source body lies on the target within {state.Report.Metres(state.registration.medianGap) * 1000f:0.0} mm " +
                        $"(95 % within {state.Report.Metres(state.registration.p95Gap) * 1000f:0.0} mm)" + (shownMotion != null ? ", the followed shapes it shows left out, then carried by them." : "."));
                    state.Report.Info("registration-timing", state.registration.timing);
                }
                if (laid != null && shownMotion != null) state.registration = laid.Carried(laidOnto, laidIndex, shownMotion, targetBasis);
                SetBackgroundProgress(state, 0.3f, "Projecting onto the target body");
                targetBindings = new SurfaceBinding[groupCount];
                var localBindings = bindings;
                var localTarget = targetBindings;
                var registration = state.registration;
                var chained = Chained(state, bindings, firstSnap, targetBasis, bvhTarget);
                Parallel.For(0, groupCount, g =>
                {
                    if (!localBindings[g].valid) { localTarget[g].valid = false; return; }
                    var region = state.assetGroupRegions != null ? state.assetGroupRegions[g] : BodyRegion.Unknown;
                    localTarget[g] = chained[g];
                    if (registration != null && RegisteredPoint(registration, localBindings[g], targetBasis, bvhTarget, state.targetTriRegions, region, out var registered))
                        localTarget[g] = registered;
                });
            }
            state.chainedTargetBindings = targetBindings;

            // Falloff weight per group (asset distance to its base surface)
            var falloff = new float[groupCount];
            for (int g = 0; g < groupCount; g++)
                falloff[g] = bindings[g].valid
                    ? DeltaField.Falloff(bindings[g].distance, settings.falloffStartDistance, settings.maxProjectionDistance)
                    : 0f;
            // Shapes added to a fit follow the body as far as the fit did.
            ApplyMetadataFalloff(state.targetSpaceMetadata, falloff);

            return new Correspondence
            {
                firstSnap = firstSnap,
                firstBvh = firstBvh,
                bindings = bindings,
                targetBindings = targetBindings,
                shownMotion = shownMotion,
                laidOnto = laidOnto,
                laidIndex = laidIndex,
                laid = laid,
                sameBody = same,
                falloff = falloff,
            };
        }

        // The clothing on the target: fitted from the source laid onto it, else left as it is (one body, or shapes added to
        // clothing already there, with its earlier fit as saved); over the garments worn under it; ready for the shape frames.
        private static FitResult FitPrimary(State state, Correspondence c)
        {
            var settings = state.settings;
            var asset = state.asset;
            var targetBasis = state.targetBasis;
            var fit = new FitResult { transferBindings = c.targetBindings, layerCoverage = new List<ReFitSurfaceCoverage>() };
            if (state.registration != null)
            {
                if (settings.coverDifferentBaseBody) DecideMadeForAnother(state, c);
                SetBackgroundProgress(state, 0.4f, "Draping the clothing over the body");
                state.clothFit = new ReFitClothFit(asset, c.bindings, c.firstSnap, state.assetGroupRegions, state.cancellationToken)
                {
                    targetMasks = state.targetTriCrossMasks, legs = state.targetLegShares, resized = state.madeForAnother || state.assetReposed, tightness = settings.tightness,
                };
                fit.primaryGroupDeltas = state.clothFit.Fit(c.firstSnap, state.sourceTriRegionMasks, state.registration, targetBasis, state.targetBvh,
                    state.targetTriRegions, c.falloff, state.Report, t => state.backgroundProgress = 0.4f + 0.08f * t);
                if (state.wantMesh)
                {
                    SetBackgroundProgress(state, 0.48f, "Bending the joints under the clothing");
                    CoverBending(state, fit.primaryGroupDeltas);
                }
            }
            else
            {
                fit.primaryGroupDeltas = state.wantMesh ? new Vector3[asset.GroupCount] : state.targetSpaceBaseGroupDeltas;
                if (state.wantMesh) NotBent(state, "it was made for this body and stays as it lies on it.");
            }

            if (state.wantMesh)
            {
                SetBackgroundProgress(state, 0.49f, "Laying the clothing over what is worn under it");
                CoverLayers(state, fit.primaryGroupDeltas);
                state.primaryLocalDeltas = ToLocalDeltas(state, fit.primaryGroupDeltas, true);
                if (settings.recalculateNormalDeltas)
                    (state.primaryNormalDeltas, state.primaryTangentDeltas) = SurfaceDeltas(asset, state.primaryLocalDeltas, null);
            }
            if (fit.primaryGroupDeltas != null)
                fit.transferBindings = BindRefittedAssetToTarget(state, state.targetBvh, fit.primaryGroupDeltas, c.targetBindings);
            if (state.wantMesh) state.comp.generatedMetadata = BuildGeneratedMetadata(state, targetBasis, c.falloff);
            if (state.shapes.Count == 0) return fit;

            SetBackgroundProgress(state, 0.48f, "Preparing the body shapes");
            if (state.clothFit == null)
            {
                state.clothFit = new ReFitClothFit(asset, fit.transferBindings, targetBasis, state.assetGroupRegions, state.cancellationToken)
                    { targetMasks = state.targetTriCrossMasks };
                state.clothFit.Rest(fit.primaryGroupDeltas, targetBasis, state.targetTriRegionMasks, state.targetBvh, state.targetTriRegions, state.Report);
            }
            state.clothFit.PrepareShapes(fit.primaryGroupDeltas, targetBasis, state.targetTriCrossMasks);
            for (int layer = 0; layer < state.coverageLayers.Count; layer++)
                fit.layerCoverage.Add(ReFitSurfaceCoverage.Build(asset, state.coverageLayers[layer], fit.primaryGroupDeltas,
                    state.assetGroupRegions, state.tubes.groups, state.coverageLayersAuthored[layer], state.coverageLayerNames[layer], CarriesPieces(state)));
            return fit;
        }

        // Clothing made for the source keeps what came through it as made (a strap pressing in, fluff through a collar): it was
        // meant to. Clothing made for another body and resized onto this one lies under much of the source skin as authored:
        // nothing there was meant, and it goes around the source before it is fitted. It can lie under little of it (only the
        // calves through a pair of trousers): the caller's word decides.
        private static void DecideMadeForAnother(State state, Correspondence c)
        {
            float under = AuthoredUnder(state.asset, c.bindings, c.firstSnap);
            // On one body the fit is only asked for to cover it: nothing coming through was meant.
            state.madeForAnother = state.settings.madeForAnotherBody || c.sameBody || under > MadeForAnotherShare;
            state.Report.Info("cloth-fit-covered", $"{under * 100f:0.0} % of the clothing near the skin lay more than {state.Report.Metres(MadeForAnotherDepth) * 1000f:0} mm " +
                "under the body it is fitted from: made for " + (state.madeForAnother ? "another body, it goes around this one first." : "it, the fit keeps it as made."));
        }

        // What a frame worker reads of the fit (read only, shared by the frames).
        private sealed class FrameInputs
        {
            public ReFitSettings settings;
            public MeshSnapshot asset, targetBasis;
            public int vertexCount, bodyVerts;
            public float[] falloff;
            public List<ReFitSurfaceCoverage> layerCoverage;
            public Vector3 garmentMin, garmentMax;
            public float frameReach;
            public WeldedNormalsCache normals;
        }

        // Every frame of every requested shape, transferred on its own, at most shapeWorkers at once.
        private void TransferShapes(State state, Correspondence c, FitResult fit)
        {
            var settings = state.settings;
            var asset = state.asset;
            var targetBasis = state.targetBasis;
            var primaryGroupDeltas = fit.primaryGroupDeltas;
            // World-space delta of each target body vertex for a shape: M(v) applied to the frame delta.
            int bodyVerts = targetBasis.localVertices.Length;
            var work = state.shapes.SelectMany(shape => shape.frames.Select(frame => (shape, frame))).ToArray();
            var outputs = new ReFitComputation[work.Length];
            int completed = 0;
            // Where the clothing lies (as authored and as fitted), and how far from it any stage looks at the body.
            GarmentBounds(asset, primaryGroupDeltas, out var garmentMin, out var garmentMax);
            float frameReach = FrameReach(settings);
            var inputs = new FrameInputs
            {
                settings = settings, asset = asset, targetBasis = targetBasis, vertexCount = asset.localVertices.Length,
                bodyVerts = bodyVerts, falloff = c.falloff, layerCoverage = fit.layerCoverage, garmentMin = garmentMin, garmentMax = garmentMax, frameReach = frameReach,
                normals = new WeldedNormalsCache(asset, state.primaryLocalDeltas),
            };
            SetBackgroundProgress(state, 0.5f, $"Transferring blendshapes: 0/{work.Length}");
            // Frames own their arrays. Shared snapshots, BVHs and coverage supports are read-only.
            // Bound concurrent frames to avoid multiplying the temporary memory by the shape count.
            Parallel.For(0, work.Length, new ParallelOptions
            {
                MaxDegreeOfParallelism = shapeWorkers,
                CancellationToken = state.cancellationToken
            }, index =>
            {
                var shape = work[index].shape;
                var frame = work[index].frame;
                var worker = state.ForShape();
                outputs[index] = worker.comp;
                try
                {
                    if (shape.failure != null) return;
                    TransferFrame(worker, shape, frame, inputs);
                    if (!MeshSnapshot.Usable(frame.localDeltas)) shape.failure = "it gave positions that are no numbers";
                }
                catch (Exception e) when (!(e is OperationCanceledException)) { shape.failure = e.Message; }
                finally
                {
                    lock (outputs)
                    {
                        completed++;
                        state.backgroundProgress = 0.5f + 0.35f * completed / work.Length;
                        state.backgroundLabel = $"Transferred blendshapes: {completed}/{work.Length} / {shape.sourceName}";
                    }
                }
            });
            // Merge diagnostics in input order, independent of worker completion order.
            foreach (var output in outputs) state.Report.messages.AddRange(output.report.messages);
            // A shape that failed costs only itself.
            foreach (var shape in state.shapes)
                if (shape.failure != null)
                    state.Report.Warn("blendshape-failed", $"Blendshape '{shape.sourceName}' could not be brought to the clothing ({shape.failure}): the clothing does not follow it.");
            state.shapes.RemoveAll(shape => shape.failure != null);
            if (state.shapes.Count == 0 && !state.wantMesh) state.Report.Error("blendshapes-failed", "None of the blendshapes could be brought to the clothing.");
            GiveBackShown(state);
            GiveBackShownToRest(state);
        }

        // One frame of a shape, on its worker's copy of the state: the clothing's motion for it, per frame.
        private static void TransferFrame(State worker, ShapeTask shape, ShapeFrame frame, FrameInputs inputs)
        {
            var settings = inputs.settings;
            var asset = inputs.asset;
            var targetBasis = inputs.targetBasis;
            int vertexCount = inputs.vertexCount, bodyVerts = inputs.bodyVerts;
            var falloff = inputs.falloff;
            var layerCoverage = inputs.layerCoverage;
            var garmentMin = inputs.garmentMin;
            var garmentMax = inputs.garmentMax;
            float frameReach = inputs.frameReach;
            // A shape the target shows is taken away from the fit (the body moved by -shown of the frame): the clothing
            // frame is what that moves the clothing, reversed and per frame (see PerFrame).
            float motion = shape.shown > 0f ? -shape.shown : 1f;
            var worldShapeDelta = new Vector3[bodyVerts];
            // Ranges of body vertices per task, not a delegate call per vertex.
            Parallel.For(0, (bodyVerts + 4095) / 4096, range =>
            {
                for (int i = range * 4096, end = Math.Min(bodyVerts, (range + 1) * 4096); i < end; i++)
                    worldShapeDelta[i] = TargetShapeDeltaToWorld(worker, targetBasis, i, frame.deltas[i]) * motion;
            });
            if (!FrameReaches(targetBasis, worldShapeDelta, worker.coverageLayers, frame.layerDeltas, garmentMin, garmentMax, frameReach))
            {
                // A viseme under trousers: nothing the frame moves is within reach of any stage, so the clothing stays
                // as fitted (exactly: no fabric point takes a motion).
                frame.localDeltas = new Vector3[vertexCount];
                if (settings.recalculateNormalDeltas)
                {
                    frame.normalDeltas = new Vector3[vertexCount];
                    frame.tangentDeltas = asset.baseTangents != null ? new Vector3[vertexCount] : null;
                }
                frame.deltas = null;
                worker.Report.Info("frame-out-of-reach", $"'{shape.sourceName}' (frame at {frame.weight:0.#}) moves no skin within " +
                                                         $"{worker.Report.Metres(frameReach) * 100f:0} cm of the clothing: it stays as fitted.");
                return;
            }
            frame.localDeltas = FindCachedTransferredLocalDeltas(worker.targetSpaceMetadata, shape.sourceName, vertexCount, frame.identity,
                worker.settingsIdentity);
            if (frame.localDeltas != null)
                worker.Report.Info("target-space-cached-transferred-shape", $"Reused the previously generated transfer for '{shape.sourceName}'.");
            else
            {
                // Draped over the shaped body from the clothing on the target, like the fit.
                var draped = worker.clothFit.Shape(targetBasis, worldShapeDelta, falloff, worker.Report, shape.sourceName,
                    settings.transferredBlendshapeSmoothingIterations, settings.transferredBlendshapeSmoothingStrength);
                if (layerCoverage.Count > 0)
                {
                    // Over the garments worn under it as they take the shape too.
                    var drapedRaw = (Vector3[])draped.Clone();
                    for (int layer = 0; layer < layerCoverage.Count; layer++)
                        layerCoverage[layer]?.Apply(worker.coverageLayers[layer], frame.layerDeltas[layer], draped, drapedRaw,
                            worker.Report, shape.sourceName);
                }
                frame.localDeltas = PerFrame(ToLocalDeltas(worker, draped, false), motion);
            }
            if (settings.recalculateNormalDeltas)
                (frame.normalDeltas, frame.tangentDeltas) = SurfaceDeltas(asset, frame.localDeltas, FrameBase(worker.primaryLocalDeltas, frame.localDeltas, shape.shown), inputs.normals);
            frame.deltas = null;
        }

        // The clothing's skin weights: the skin's under it as fitted, or its own on the target's bones.
        private static void TransferSkinWeights(State state, FitResult fit)
        {
            if (state.wearer == null)
            {
                if (state.replace) state.newWeights = RemapAllOriginal(state.asset, state.assetBoneToNew);
                return;
            }
            SetBackgroundProgress(state, 0.9f, "Transferring skin weights");
            state.wearer.index = state.targetBvh;
            var deltas = fit.primaryGroupDeltas;
            if (state.raised != null) deltas = deltas.Select((d, g) => d - state.raised[g]).ToArray();
            // Made already to look at the wearer bent, and nothing to weigh moved since.
            if (state.weighedAs != null && !deltas.Where((d, g) => (d - state.weighedAs[g]).sqrMagnitude > 1e-12f).Any()) state.Report.messages.AddRange(state.weightReport.messages);
            else state.newWeights = NewWeights(state, deltas, state.Report, out state.weightDebug);
        }

        // How far from the clothing a stage of a shape frame can look at the body, with room to spare: the bindings (twice
        // maxProjectionDistance, 0.5 m by default). The motion samples (0.15 m), the contacts and the coverage of the garments worn
        // under it (0.2 m) reach less.
        private const float FrameReachLeast = .6f;

        private static float FrameReach(ReFitSettings settings) => Mathf.Max(FrameReachLeast, settings.maxProjectionDistance * 2f) + .05f;

        // The bounds of the clothing's welded groups as authored and as fitted.
        private static void GarmentBounds(MeshSnapshot asset, Vector3[] fit, out Vector3 min, out Vector3 max)
        {
            min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            for (int g = 0; g < asset.GroupCount; g++)
            {
                var p = asset.worldVertices[asset.groupRep[g]];
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
                if (fit == null) continue;
                min = Vector3.Min(min, p + fit[g]);
                max = Vector3.Max(max, p + fit[g]);
            }
        }

        /// <summary>
        /// Whether a frame moves anything within <paramref name="reach"/> of the clothing's bounds: a triangle of the body with a
        /// moved corner (all three corners, where they rest and where the frame takes them: a point inside it moves too), or
        /// such a triangle of a garment worn under it by that garment's own version of the frame.
        /// </summary>
        internal static bool FrameReaches(MeshSnapshot body, Vector3[] bodyMotion, IReadOnlyList<MeshSnapshot> layers,
            IReadOnlyList<Vector3[]> layerMotion, Vector3 garmentMin, Vector3 garmentMax, float reach)
        {
            var low = garmentMin - new Vector3(reach, reach, reach);
            var high = garmentMax + new Vector3(reach, reach, reach);
            if (Reaches(body.worldVertices, body.triangles, bodyMotion, low, high)) return true;
            if (layers != null && layerMotion != null)
                for (int layer = 0; layer < layers.Count && layer < layerMotion.Count; layer++)
                    if (Reaches(layers[layer].worldVertices, layers[layer].triangles, layerMotion[layer], low, high)) return true;
            return false;
        }

        private static bool Reaches(Vector3[] vertices, int[] triangles, Vector3[] motion, Vector3 low, Vector3 high)
        {
            if (motion == null || triangles == null) return false;
            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
                if (!Moves(motion[a]) && !Moves(motion[b]) && !Moves(motion[c])) continue;
                var min = Vector3.Min(Vector3.Min(vertices[a], vertices[b]), vertices[c]);
                var max = Vector3.Max(Vector3.Max(vertices[a], vertices[b]), vertices[c]);
                min = Vector3.Min(min, Vector3.Min(Vector3.Min(vertices[a] + motion[a], vertices[b] + motion[b]), vertices[c] + motion[c]));
                max = Vector3.Max(max, Vector3.Max(Vector3.Max(vertices[a] + motion[a], vertices[b] + motion[b]), vertices[c] + motion[c]));
                if (min.x <= high.x && min.y <= high.y && min.z <= high.z && max.x >= low.x && max.y >= low.y && max.z >= low.z) return true;
            }
            return false;

            bool Moves(Vector3 d) => d.x != 0f || d.y != 0f || d.z != 0f;
        }

        // Over the garments worn under the clothing, in their authored order: the last word on the layers.
        private static void CoverLayers(State state, Vector3[] primaryGroupDeltas)
        {
            for (int layer = 0; layer < state.coverageLayers.Count; layer++)
                ReFitSurfaceCoverage.RepairPrimary(state.asset, state.coverageLayers[layer], primaryGroupDeltas,
                    state.assetGroupRegions, state.tubes.groups, state.Report, state.coverageLayersAuthored[layer], state.coverageLayerNames[layer], CarriesPieces(state));
        }

        // Clothing kept in its authored order, or made for another body, takes its separate pieces along where the garments under it move it.
        private static bool CarriesPieces(State state) => state.settings.coverageKeepsLayerOrder || state.madeForAnother;

        // Clothing lying under the skin it is fitted from by more than this, over more than this share of it near the skin, was
        // made for another body (see AuthoredUnder).
        private const float MadeForAnotherDepth = 0.005f, MadeForAnotherShare = 0.1f;

        /// <summary>
        /// The share of the clothing within <see cref="ClothingNearSkin"/> of the skin it is fitted from that lay more than
        /// <see cref="MadeForAnotherDepth"/> under it as authored: next to none for clothing made for that body (a strap pressing
        /// in, a collar under fluff), much of it for clothing made for another body and resized onto this one.
        /// </summary>
        private static float AuthoredUnder(MeshSnapshot asset, SurfaceBinding[] bindings, MeshSnapshot body)
        {
            int near = 0, under = 0;
            for (int g = 0; g < asset.GroupCount; g++)
            {
                if (!bindings[g].valid) continue;
                var p = asset.worldVertices[asset.groupRep[g]];
                float gap = Vector3.Dot(p - bindings[g].point, body.BaryNormal(bindings[g].triangle, bindings[g].bary));
                if (Mathf.Abs(gap) > ClothingNearSkin) continue;
                near++;
                if (gap < -MadeForAnotherDepth) under++;
            }
            return near > 0 ? (float)under / near : 0f;
        }

        internal sealed class StepTimer
        {
            private readonly System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            private readonly List<string> laps = new List<string>();

            public void Lap(string step)
            {
                laps.Add($"{step} {watch.ElapsedMilliseconds} ms");
                watch.Restart();
            }

            public override string ToString() => string.Join(", ", laps);
        }

        private const float ClothingNearSkin = 0.1f;

        // The skeletons' carry is used when it brings the source this much closer to the target on average.
        private const float RetargetGain = 0.002f;

        // Mean distance of (a sample of) points to a surface, up to 30 cm each.
        private static float MeanDistance(Vector3[] points, MeshBvh surface)
        {
            int step = Mathf.Max(1, points.Length / 4000);
            var distances = new float[(points.Length + step - 1) / step];
            Parallel.For(0, distances.Length, i =>
            {
                var hit = surface.ClosestPoint(points[i * step], .3f);
                distances[i] = hit.Found ? hit.Distance : .3f;
            });
            double total = 0;
            foreach (float distance in distances) total += distance;
            return distances.Length > 0 ? (float)(total / distances.Length) : 0f;
        }

        // Two bodies whose vertices lie within this of each other (same topology) are the same body.
        private const float SameSurfaceDistance = 0.0005f;

        private static bool SameSurface(MeshSnapshot a, MeshSnapshot b)
        {
            if (a == null || b == null || a.worldVertices.Length != b.worldVertices.Length || a.triangles.Length != b.triangles.Length) return false;
            for (int i = 0; i < a.worldVertices.Length; i++)
                if ((a.worldVertices[i] - b.worldVertices[i]).sqrMagnitude > SameSurfaceDistance * SameSurfaceDistance) return false;
            return true;
        }

        // How far the registered point may lie from the target skin and still be taken (then pressed onto it along the skin's
        // normal, so it keeps its place along the skin).
        private const float RegisteredReach = 0.03f;

        /// <summary>
        /// The target counterpart of a source binding through the registration: the registered point, pressed onto the target
        /// skin nearest to it along that skin's normal. False when no target skin is near (the caller falls back to chaining).
        /// </summary>
        private static bool RegisteredPoint(ReFitBodyRegistration registration, SurfaceBinding source, MeshSnapshot target, MeshBvh targetIndex,
            BodyRegion[] targetRegions, BodyRegion region, out SurfaceBinding binding)
        {
            binding = default;
            var point = registration.Point(source.triangle, source.bary);
            var hit = targetIndex.ClosestPoint(point, RegisteredReach);
            if (!hit.Found) return false;
            var normal = target.FaceNormal(hit.TriangleOrNone);
            binding = new SurfaceBinding
            {
                valid = true,
                triangle = hit.TriangleOrNone,
                bary = hit.Bary,
                point = point + normal * Vector3.Dot(hit.Position - point, normal),
                distance = hit.Distance,
                requestedRegion = region,
                hitRegion = targetRegions != null && hit.TriangleOrNone < targetRegions.Length ? targetRegions[hit.TriangleOrNone] : BodyRegion.Unknown,
                normalDot = Vector3.Dot(registration.Turn(source.triangle) * registration.source.FaceNormal(source.triangle), normal)
            };
            return true;
        }

        private static SurfaceBinding[] BindRefittedAssetToTarget(
            State state,
            MeshBvh bvhTarget,
            Vector3[] primaryGroupDeltas,
            SurfaceBinding[] fallbackBindings)
        {
            var asset = state.asset;
            var targetBasis = state.targetBasis;
            var settings = state.settings;
            int groupCount = asset.GroupCount;
            var bindings = new SurfaceBinding[groupCount];
            float cosMax = Mathf.Cos(settings.maxNormalAngle * Mathf.Deg2Rad);
            float range = Mathf.Max(settings.maxProjectionDistance * 2f, 0.05f);
            bool lowerBodyCloth = ReFitSurfaceCoverage.IsLowerBodyCloth(asset, state.assetGroupRegions, state.tubes.groups);

            Parallel.For(0, groupCount, g =>
            {
                int rep = asset.groupRep[g];
                var delta = primaryGroupDeltas != null && g < primaryGroupDeltas.Length ? primaryGroupDeltas[g] : Vector3.zero;
                var queryPoint = asset.worldVertices[rep] + delta;
                var region = state.assetGroupRegions != null ? state.assetGroupRegions[g] : BodyRegion.Unknown;
                bool useNormal = settings.filterByNormal && !lowerBodyCloth && !state.tubes.groups[g];
                var binding = SurfaceBindingSolver.BindPoint(
                    queryPoint, targetBasis, bvhTarget, range,
                    region, settings.filterByBoneRegion ? state.targetTriRegions : null,
                    asset.worldNormals[rep], cosMax, useNormal, true, state.targetTriCrossMasks);

                if (!binding.valid && fallbackBindings != null && g < fallbackBindings.Length)
                    binding = fallbackBindings[g];
                bindings[g] = binding;
            });

            return bindings;
        }

        private static void SetBackgroundProgress(State state, float t, string label)
        {
            state.cancellationToken.ThrowIfCancellationRequested();
            if (state.phaseTimer.IsRunning)
                state.Report.Info("phase-timing", $"{state.backgroundLabel}: {state.phaseTimer.Elapsed.TotalMilliseconds:F1} ms");
            state.phaseTimer.Restart();
            state.backgroundProgress = t;
            state.backgroundLabel = label;
        }

        private static ReFitProjectionDebugData BuildProjectionDebugData(
            State state, SurfaceBinding[] sourceBindings, SurfaceBinding[] targetBindings, float[] falloff)
        {
            var asset = state.asset;
            if (asset == null || sourceBindings == null || targetBindings == null || falloff == null)
                return null;

            int groupCount = Mathf.Min(asset.GroupCount, Mathf.Min(sourceBindings.Length, targetBindings.Length));
            int max = state.settings.maxProjectionDebugGroups;
            int captureCount = max > 0 ? Mathf.Min(max, groupCount) : groupCount;
            var points = new ReFitProjectionDebugPoint[captureCount];
            var weightDebug = state.weightDebug;
            bool lowerBodyCloth = ReFitSurfaceCoverage.IsLowerBodyCloth(asset, state.assetGroupRegions, state.tubes.groups);

            for (int g = 0; g < captureCount; g++)
            {
                int vertex = asset.groupRep[g];
                var source = sourceBindings[g];
                var target = targetBindings[g];
                var point = new ReFitProjectionDebugPoint
                {
                    groupIndex = g,
                    vertexIndex = vertex,
                    assetLocalPoint = asset.localVertices[vertex],
                    sourceHitLocalPoint = source.valid
                        ? asset.rendererWorldToLocal.MultiplyPoint3x4(source.point)
                        : asset.localVertices[vertex],
                    targetHitLocalPoint = target.valid
                        ? asset.rendererWorldToLocal.MultiplyPoint3x4(target.point)
                        : asset.localVertices[vertex],
                    chainedTargetValid = state.chainedTargetBindings != null && g < state.chainedTargetBindings.Length && state.chainedTargetBindings[g].valid,
                    chainedTargetLocalPoint = state.chainedTargetBindings != null && g < state.chainedTargetBindings.Length && state.chainedTargetBindings[g].valid
                        ? asset.rendererWorldToLocal.MultiplyPoint3x4(state.chainedTargetBindings[g].point)
                        : asset.localVertices[vertex],
                    sourceTriangle = source.triangle,
                    targetTriangle = target.triangle,
                    sourceBarycentric = source.bary,
                    targetBarycentric = target.bary,
                    sourceDistance = source.distance,
                    targetDistance = target.distance,
                    falloff = falloff[g],
                    normalDot = target.valid ? target.normalDot : source.normalDot,
                    weldedVertexCount = asset.groupMembers != null && g < asset.groupMembers.Length && asset.groupMembers[g] != null
                        ? asset.groupMembers[g].Count
                        : 1,
                    assetRegion = state.assetGroupRegions != null && g < state.assetGroupRegions.Length
                        ? state.assetGroupRegions[g]
                        : BodyRegion.Unknown,
                    sourceHitRegion = source.hitRegion,
                    targetHitRegion = target.hitRegion,
                    sourceUsedRelaxedFallback = source.usedRelaxedFallback,
                    targetUsedRelaxedFallback = target.usedRelaxedFallback,
                    sourceValid = source.valid,
                    targetValid = target.valid
                };

                if (weightDebug != null)
                {
                    if (weightDebug.decisionsByVertex != null && vertex < weightDebug.decisionsByVertex.Length)
                        point.weightDecision = weightDebug.decisionsByVertex[vertex];
                    if (weightDebug.projectedByGroup != null && g < weightDebug.projectedByGroup.Length &&
                        weightDebug.projectedValidByGroup != null && g < weightDebug.projectedValidByGroup.Length &&
                        weightDebug.projectedValidByGroup[g])
                        point.projectedWeights = FormatWeights(weightDebug.projectedByGroup[g], state.comp.bones);
                    if (weightDebug.originalByVertex != null && vertex < weightDebug.originalByVertex.Length &&
                        weightDebug.originalValidByVertex != null && vertex < weightDebug.originalValidByVertex.Length &&
                        weightDebug.originalValidByVertex[vertex])
                        point.originalWeights = FormatWeights(weightDebug.originalByVertex[vertex], state.comp.bones);
                    if (weightDebug.finalByVertex != null && vertex < weightDebug.finalByVertex.Length)
                        point.finalWeights = FormatWeights(weightDebug.finalByVertex[vertex], state.comp.bones);
                }

                if (!source.valid || !target.valid)
                    point.note = "unbound";
                else if (source.usedRelaxedFallback || target.usedRelaxedFallback)
                    point.note = "relaxed fallback";
                if (state.tubes.groups[g])
                    point.note = "closed tube: nearest surface with configured region policy; tube face normal is not a skin-facing constraint; centerline field" +
                                 (string.IsNullOrEmpty(point.note) ? "" : "; " + point.note);
                else if (lowerBodyCloth)
                    point.note = "lower-body cloth: nearest surface with configured region policy; lining and hem normals do not reject the nearby leg" +
                                 (string.IsNullOrEmpty(point.note) ? "" : "; " + point.note);

                points[g] = point;
            }

            return new ReFitProjectionDebugData { points = points };
        }

        private static string FormatWeights(BoneWeight weight, ReFitBoneRef[] bones)
        {
            var sb = new System.Text.StringBuilder(96);
            AppendWeight(sb, weight.boneIndex0, weight.weight0, bones);
            AppendWeight(sb, weight.boneIndex1, weight.weight1, bones);
            AppendWeight(sb, weight.boneIndex2, weight.weight2, bones);
            AppendWeight(sb, weight.boneIndex3, weight.weight3, bones);
            return sb.Length > 0 ? sb.ToString() : "-";
        }

        private static void AppendWeight(System.Text.StringBuilder sb, int index, float weight, ReFitBoneRef[] bones)
        {
            if (weight <= 0.0001f || index < 0) return;
            if (sb.Length > 0) sb.Append(", ");
            string name = index < (bones != null ? bones.Length : 0) && bones[index] != null && !string.IsNullOrEmpty(bones[index].name)
                ? bones[index].name
                : ("bone" + index);
            sb.Append(name).Append('=').Append((weight * 100f).ToString("0.#")).Append('%');
        }

        // The deltas of a transfer that moved the body by motion times a frame, per frame (a shape taken away: reversed).
        private static Vector3[] PerFrame(Vector3[] deltas, float motion)
        {
            if (motion == 1f) return deltas;
            for (int i = 0; i < deltas.Length; i++) deltas[i] /= motion;
            return deltas;
        }

        // The clothing a frame's normals turn from: the fit (or the clothing given shapes alone), without what a shape the
        // target shows adds to it.
        private static Vector3[] FrameBase(Vector3[] primary, Vector3[] frame, float shown)
        {
            if (shown <= 0f) return primary;
            var result = new Vector3[frame.Length];
            for (int i = 0; i < result.Length; i++) result[i] = (primary != null ? primary[i] : Vector3.zero) - frame[i] * shown;
            return result;
        }

        /// <summary>
        /// The fit holds the followed shapes the target shows: the refit shape gives back what their clothing shapes show of
        /// them, so the refit and the shapes at the body's weights are the fit again (and the refit alone, the clothing without them).
        /// </summary>
        private static void GiveBackShown(State state)
        {
            if (state.primaryLocalDeltas == null || !state.shapes.Any(shape => shape.shown > 0f)) return;
            var primary = (Vector3[])state.primaryLocalDeltas.Clone();
            foreach (var shape in state.shapes)
            {
                if (shape.shown <= 0f) continue;
                var frame = shape.frames[0];
                for (int i = 0; i < primary.Length; i++) primary[i] -= frame.localDeltas[i] * shape.shown;
            }
            state.primaryLocalDeltas = primary;
            if (state.settings.recalculateNormalDeltas)
                (state.primaryNormalDeltas, state.primaryTangentDeltas) = SurfaceDeltas(state.asset, primary, null);
        }

        /// <summary>
        /// Clothing given shapes alone, made with followed shapes the target shows (or the request says): with no refit shape to
        /// give them back, its rest does. Each such shape's clothing frame takes it away, so the rest becomes the clothing
        /// without them and, at the weights it was made with, the clothing is as authored.
        /// </summary>
        private static void GiveBackShownToRest(State state)
        {
            if (state.wantMesh || !state.shapes.Any(shape => shape.shown > 0f)) return;
            var rest = new Vector3[state.asset.localVertices.Length];
            foreach (var shape in state.shapes)
            {
                if (shape.shown <= 0f) continue;
                var frame = shape.frames[0];
                for (int i = 0; i < rest.Length; i++) rest[i] -= frame.localDeltas[i] * shape.shown;
            }
            state.restLocalDeltas = rest;
            (state.restNormalDeltas, state.restTangentDeltas) = SurfaceDeltas(state.asset, rest, null);
        }

        /// <summary>Converts per-group world deltas into per-vertex mesh-space blendshape deltas.</summary>
        private static Vector3[] ToLocalDeltas(State state, Vector3[] groupDeltas, bool isPositionFrame)
        {
            var asset = state.asset;
            int vertexCount = asset.localVertices.Length;
            var result = new Vector3[vertexCount];
            var w2l = state.targetSpaceMetadata != null && state.targetSpaceMetadata.hasDeltaWorldToLocal
                ? state.targetSpaceMetadata.deltaWorldToLocal
                : asset.rendererWorldToLocal;
            bool rendererLocalDeltas = state.replace || state.targetSpaceMetadata != null;
            var inverseSkin = rendererLocalDeltas ? null : asset.InverseSkinMatrices();
            Parallel.For(0, vertexCount, i =>
            {
                var dWorld = groupDeltas[asset.groupOfVertex[i]];
                if (rendererLocalDeltas)
                {
                    // New bindposes are captured in the staged pose: at rest the rebuilt armature maps mesh
                    // space through the renderer transform. Store only the requested surface displacement here.
                    // Re-baking asset.worldVertices would turn an existing skinned-pose offset into a refit delta.
                    result[i] = w2l.MultiplyVector(dWorld);
                }
                else
                {
                    // Original skinning kept: un-skin the world delta through the inverse skinning matrix.
                    result[i] = inverseSkin[i].MultiplyVector(dWorld);
                }
            });
            return result;
        }

        // ------------------------------------------------------------------
        // Phase 3: Bake (main thread — Mesh API)
        // ------------------------------------------------------------------

        private void Bake(State state)
        {
            var comp = state.comp;
            var settings = state.settings;
            var newMesh = UnityEngine.Object.Instantiate(state.asset.mesh);
            comp.mesh = newMesh;
            newMesh.name = state.asset.mesh.name.Replace("(Clone)", "") + "_ReFit";

            if (state.primaryLocalDeltas != null)
            {
                comp.primaryShapeName = UniqueShapeName(newMesh, settings.blendshapeName);
                newMesh.AddBlendShapeFrame(comp.primaryShapeName, 100f, state.primaryLocalDeltas, state.primaryNormalDeltas, state.primaryTangentDeltas);
                if (comp.generatedMetadata != null)
                    comp.generatedMetadata.primaryShapeName = comp.primaryShapeName;
            }

            if (state.shapes.Count > 0)
            {
                comp.secondaryShapeNames = new string[state.shapes.Count];
                comp.secondarySourceShapeNames = new string[state.shapes.Count];
                comp.secondaryMirrorWeights = new float[state.shapes.Count];
                var transferredShapes = new List<ReFitGeneratedTransferredShapeMetadata>();
                for (int s = 0; s < state.shapes.Count; s++)
                {
                    var shape = state.shapes[s];
                    string desired = settings.prefixTransferredShapes
                        ? $"{settings.blendshapeName}_{shape.sourceName}"
                        : shape.sourceName;
                    var name = UniqueShapeName(newMesh, desired);
                    // Same frame weights as the body shape: the mirrored slider value then interpolates identically.
                    foreach (var frame in shape.frames)
                    {
                        newMesh.AddBlendShapeFrame(name, frame.weight, frame.localDeltas, frame.normalDeltas, frame.tangentDeltas);
                        transferredShapes.Add(new ReFitGeneratedTransferredShapeMetadata
                        {
                            frameIdentity = frame.identity,
                            generatedName = name,
                            sourceName = shape.sourceName,
                            localDeltas = frame.localDeltas != null
                                ? (Vector3[])frame.localDeltas.Clone()
                                : null
                        });
                    }
                    comp.secondarySourceShapeNames[s] = shape.sourceName;
                    comp.secondaryShapeNames[s] = name;
                    comp.secondaryMirrorWeights[s] = shape.mirrorWeight;
                }
                if (comp.generatedMetadata != null)
                    comp.generatedMetadata.transferredShapes = transferredShapes.ToArray();
            }

            if (state.newWeights != null) newMesh.boneWeights = state.newWeights;
            if (state.replace) newMesh.bindposes = state.newBindposes;
            if (state.restLocalDeltas != null) MoveRest(newMesh, state);
            ReportReducedInfluences(state.request?.assetRenderer != null ? state.request.assetRenderer.sharedMesh : null, newMesh, comp.report);

            comp.mesh = newMesh;
            comp.success = !comp.report.HasErrors;
        }

        /// <summary>
        /// ReFit skins with the four largest influences of each vertex and writes four when it writes skin weights (a
        /// replaced armature, or a staged pose baked into the rest): says so when the clothing had more.
        /// </summary>
        internal static void ReportReducedInfluences(Mesh original, Mesh refitted, ReFitReport report)
        {
            if (original == null || refitted == null || report == null) return;
            int before = MeshSnapshot.MaxBonesPerVertex(original);
            if (before <= 4) return;
            int after = MeshSnapshot.MaxBonesPerVertex(refitted);
            if (after >= before) return;
            report.Warn("skin-influences-reduced",
                $"'{original.name}' has up to {before} bone influences per vertex; the refitted mesh keeps the {after} largest of each " +
                "(as Unity and VRChat render with four by default).");
        }

        // The clothing's rest moved by GiveBackShownToRest: its positions, and its normals and tangents turned with them.
        private static void MoveRest(Mesh mesh, State state)
        {
            var vertices = mesh.vertices;
            for (int i = 0; i < vertices.Length; i++) vertices[i] += state.restLocalDeltas[i];
            mesh.vertices = vertices;
            var normals = mesh.normals;
            if (normals.Length == vertices.Length)
            {
                for (int i = 0; i < normals.Length; i++) normals[i] += state.restNormalDeltas[i];
                mesh.normals = normals;
            }
            var tangents = mesh.tangents;
            if (state.restTangentDeltas != null && tangents.Length == vertices.Length)
            {
                for (int i = 0; i < tangents.Length; i++)
                {
                    var t = state.restTangentDeltas[i];
                    tangents[i] = new Vector4(tangents[i].x + t.x, tangents[i].y + t.y, tangents[i].z + t.z, tangents[i].w);
                }
                mesh.tangents = tangents;
            }
            mesh.RecalculateBounds();
        }

        // ------------------------------------------------------------------
        // Regions
        // ------------------------------------------------------------------

        /// <summary>
        /// How much of each body vertex's skinning is the legs' (0 the torso, arms and feet, 1 the thighs and shins, in between
        /// across the hips and ankles), from its weights. The feet and the bones under them are not the legs: a shoe's sole or a
        /// sock keeps no leg room over them (the foot floated in the shoe, the sole sank below the floor). Null for a body
        /// without skin weights.
        /// </summary>
        internal static float[] LegShares(MeshSnapshot body, Dictionary<Transform, BodyRegion> boneRegions, Dictionary<HumanBodyBones, Transform> humanMap)
        {
            var weights = body.boneWeights;
            if (weights == null || weights.Length != body.worldVertices.Length || body.bones == null) return null;
            var feet = new[] { HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.LeftToes, HumanBodyBones.RightToes }
                .Select(bone => humanMap != null && humanMap.TryGetValue(bone, out var t) ? t : null).Where(t => t != null).ToArray();
            var leg = new bool[body.bones.Length];
            for (int k = 0; k < leg.Length; k++)
                leg[k] = body.bones[k] != null && boneRegions.TryGetValue(body.bones[k], out var r) && (r == BodyRegion.LeftLeg || r == BodyRegion.RightLeg) &&
                         !feet.Any(body.bones[k].IsChildOf);
            float Leg(int bone, float weight) => bone >= 0 && bone < leg.Length && leg[bone] ? weight : 0f;
            var shares = new float[weights.Length];
            for (int v = 0; v < weights.Length; v++)
            {
                var w = weights[v];
                shares[v] = Mathf.Clamp01(Leg(w.boneIndex0, w.weight0) + Leg(w.boneIndex1, w.weight1) + Leg(w.boneIndex2, w.weight2) + Leg(w.boneIndex3, w.weight3));
            }
            return shares;
        }

        private static BodyRegion[] TriangleRegions(MeshSnapshot body, Dictionary<Transform, BodyRegion> boneRegions)
        {
            var perBone = new BodyRegion[body.bones != null ? body.bones.Length : 0];
            for (int k = 0; k < perBone.Length; k++)
            {
                perBone[k] = BodyRegion.Unknown;
                if (body.bones[k] != null && boneRegions.TryGetValue(body.bones[k], out var r)) perBone[k] = r;
            }
            var perVertex = VertexRegions(body, perBone);

            int triCount = body.triangles.Length / 3;
            var perTri = new BodyRegion[triCount];
            for (int t = 0; t < triCount; t++)
            {
                var ra = perVertex[body.triangles[t * 3]];
                var rb = perVertex[body.triangles[t * 3 + 1]];
                var rc = perVertex[body.triangles[t * 3 + 2]];
                perTri[t] = ra == rb || ra == rc ? ra : (rb == rc ? rb : ra);
            }
            return perTri;
        }

        // A region holding this share of a triangle's skinning makes the triangle part of it (a transition band).
        private const float TriangleRegionShare = 0.25f;

        /// <summary>Every region holding at least <see cref="TriangleRegionShare"/> of each triangle's skin weight.</summary>
        private static int[] TriangleRegionMasks(MeshSnapshot body, Dictionary<Transform, BodyRegion> boneRegions)
        {
            int triCount = body.triangles.Length / 3;
            var masks = new int[triCount];
            if (body.rigid || body.boneWeights == null || body.boneWeights.Length != body.localVertices.Length) return masks;
            var perBone = new BodyRegion[body.bones != null ? body.bones.Length : 0];
            for (int k = 0; k < perBone.Length; k++)
                perBone[k] = body.bones[k] != null && boneRegions.TryGetValue(body.bones[k], out var r) ? r : BodyRegion.Unknown;
            Parallel.For(0, triCount, t =>
            {
                Span<float> shares = stackalloc float[6];
                float total = 0f;
                for (int corner = 0; corner < 3; corner++)
                {
                    var w = body.boneWeights[body.triangles[t * 3 + corner]];
                    AddRegionShare(shares, ref total, perBone, w.boneIndex0, w.weight0);
                    AddRegionShare(shares, ref total, perBone, w.boneIndex1, w.weight1);
                    AddRegionShare(shares, ref total, perBone, w.boneIndex2, w.weight2);
                    AddRegionShare(shares, ref total, perBone, w.boneIndex3, w.weight3);
                }
                int mask = 0;
                if (total > 1e-6f)
                    for (int region = 0; region < shares.Length; region++)
                        if (shares[region] >= TriangleRegionShare * total) mask |= SurfaceBindingSolver.RegionMask((BodyRegion)region);
                masks[t] = mask;
            });
            return masks;
        }

        /// <summary>
        /// Region masks for matching across bodies: a triangle the torso holds also counts for every limb. Two bases can
        /// split the same skin differently (a buttock weighted to the hips on one and to the thighs on the other), so a
        /// limb's clothing may land on torso skin of the other body, never on another limb.
        /// </summary>
        private static int[] LimbsAcceptTorso(int[] masks)
        {
            int torso = SurfaceBindingSolver.RegionMask(BodyRegion.Torso);
            int limbs = SurfaceBindingSolver.RegionMask(BodyRegion.LeftArm) | SurfaceBindingSolver.RegionMask(BodyRegion.RightArm) |
                        SurfaceBindingSolver.RegionMask(BodyRegion.LeftLeg) | SurfaceBindingSolver.RegionMask(BodyRegion.RightLeg);
            var result = new int[masks.Length];
            for (int t = 0; t < masks.Length; t++) result[t] = (masks[t] & torso) != 0 ? masks[t] | limbs : masks[t];
            return result;
        }

        private static void AddRegionShare(Span<float> shares, ref float total, BodyRegion[] perBone, int index, float weight)
        {
            if (weight <= 0f || index < 0 || index >= perBone.Length || perBone[index] == BodyRegion.Unknown) return;
            shares[(int)perBone[index]] += weight;
            total += weight;
        }

        private static BodyRegion[] VertexRegions(MeshSnapshot snap, BodyRegion[] perBone)
        {
            int n = snap.localVertices.Length;
            var regions = new BodyRegion[n];
            bool hasWeights = !snap.rigid && snap.boneWeights != null && snap.boneWeights.Length == n;
            for (int i = 0; i < n; i++)
            {
                regions[i] = BodyRegion.Unknown;
                if (!hasWeights) continue;
                var bw = snap.boneWeights[i];
                float best = 0f;
                PickRegion(bw.boneIndex0, bw.weight0, perBone, ref best, ref regions[i]);
                PickRegion(bw.boneIndex1, bw.weight1, perBone, ref best, ref regions[i]);
                PickRegion(bw.boneIndex2, bw.weight2, perBone, ref best, ref regions[i]);
                PickRegion(bw.boneIndex3, bw.weight3, perBone, ref best, ref regions[i]);
            }
            return regions;
        }

        private static void PickRegion(int idx, float w, BodyRegion[] perBone, ref float best, ref BodyRegion region)
        {
            if (w <= best || idx < 0 || idx >= perBone.Length) return;
            if (perBone[idx] == BodyRegion.Unknown) return;
            best = w;
            region = perBone[idx];
        }

        private static BodyRegion[] AssetGroupRegions(MeshSnapshot asset, NormalizedStage stage, Dictionary<Transform, BodyRegion> sourceRegions)
        {
            var perBone = new BodyRegion[asset.bones != null ? asset.bones.Length : 0];
            for (int k = 0; k < perBone.Length; k++)
            {
                perBone[k] = BodyRegion.Unknown;
                var bone = asset.bones[k];
                if (bone == null) continue;
                if (stage.assetOnSourceAvatar)
                {
                    if (sourceRegions.TryGetValue(bone, out var r)) perBone[k] = r;
                }
                else if (stage.assetBoneToSource.TryGetValue(bone, out var src) && src != null &&
                         sourceRegions.TryGetValue(src, out var r2))
                {
                    perBone[k] = r2;
                }
            }
            var perVertex = VertexRegions(asset, perBone);
            var perGroup = new BodyRegion[asset.GroupCount];
            for (int g = 0; g < perGroup.Length; g++) perGroup[g] = perVertex[asset.groupRep[g]];
            return perGroup;
        }


        // ------------------------------------------------------------------
        // Blendshape helpers (thread-safe)
        // ------------------------------------------------------------------

        private static string UniqueShapeName(Mesh mesh, string desired)
        {
            if (string.IsNullOrEmpty(desired)) desired = "refit";
            if (mesh.GetBlendShapeIndex(desired) < 0) return desired;
            for (int i = 2; ; i++)
            {
                var candidate = $"{desired}_{i}";
                if (mesh.GetBlendShapeIndex(candidate) < 0) return candidate;
            }
        }

        /// <summary>
        /// Per-vertex normal and tangent deltas so the shape lights as authored at full weight: each authored normal (and
        /// tangent) turns as the surface around it turns, from the welded smooth normal before the frame to the one after it.
        /// Hard edges and custom normals keep their look, and a vertex whose surface does not turn gets no delta (the
        /// shapes stay sparse). <paramref name="baseDeltas"/> is what lies under the frame already (the refit, for stacked
        /// shapes), may be null: the authored normal is first turned by it.
        /// </summary>
        internal static (Vector3[] normals, Vector3[] tangents) SurfaceDeltas(MeshSnapshot asset, Vector3[] frameDeltas, Vector3[] baseDeltas,
            WeldedNormalsCache cache = null)
        {
            int n = asset.localVertices.Length;
            var before = new Vector3[n];
            var after = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                var b = asset.localVertices[i];
                if (baseDeltas != null) b += baseDeltas[i];
                before[i] = b;
                after[i] = b + frameDeltas[i];
            }
            // The normals of the rest and of the fit are the same for every frame: computed once (the same sums, the same bits).
            var weldedRest = cache != null ? cache.Rest() : null;
            var weldedBefore = baseDeltas == null ? weldedRest ?? WeldedNormals(before, asset)
                : cache?.Fitted(baseDeltas, before) ?? WeldedNormals(before, asset);
            var weldedAfter = WeldedNormals(after, asset);
            weldedRest ??= baseDeltas == null ? weldedBefore : WeldedNormals(asset.localVertices, asset);
            var tangentsIn = asset.baseTangents;
            var normals = new Vector3[n];
            var tangents = tangentsIn != null ? new Vector3[n] : null;
            Parallel.For(0, n, i =>
            {
                if (weldedBefore[i] == weldedAfter[i]) return;
                var under = baseDeltas == null ? Quaternion.identity : Quaternion.FromToRotation(weldedRest[i], weldedBefore[i]);
                var turn = Quaternion.FromToRotation(weldedBefore[i], weldedAfter[i]);
                var normal = under * asset.baseNormals[i];
                normals[i] = turn * normal - normal;
                if (tangents == null) return;
                var tangent = under * new Vector3(tangentsIn[i].x, tangentsIn[i].y, tangentsIn[i].z);
                tangents[i] = turn * tangent - tangent;
            });
            return (normals, tangents);
        }

        /// <summary>
        /// The clothing's welded normals at rest and as fitted (for <see cref="SurfaceDeltas"/>), kept for the frames of one
        /// transfer: every frame turns its normals from them. Thread safe.
        /// </summary>
        internal sealed class WeldedNormalsCache
        {
            private readonly MeshSnapshot asset;
            private readonly Vector3[] fit;
            private Vector3[] rest, fitted;

            /// <param name="fit">The fit the frames add to (their base deltas when they show no shape), or null.</param>
            public WeldedNormalsCache(MeshSnapshot asset, Vector3[] fit)
            {
                this.asset = asset;
                this.fit = fit;
            }

            public Vector3[] Rest()
            {
                lock (this) return rest ??= WeldedNormals(asset.localVertices, asset);
            }

            /// <summary>The normals at <paramref name="positions"/> (rest plus <paramref name="baseDeltas"/>), kept when those are the fit; else null.</summary>
            public Vector3[] Fitted(Vector3[] baseDeltas, Vector3[] positions)
            {
                if (!ReferenceEquals(baseDeltas, fit)) return null;
                lock (this) return fitted ??= WeldedNormals(positions, asset);
            }
        }

        private static Vector3[] WeldedNormals(Vector3[] verts, MeshSnapshot asset) =>
            WeldedNormals(verts, asset.triangles, asset.groupOfVertex, asset.GroupCount);

        /// <summary>Per vertex the normal of the surface through its group (vertices at one place).</summary>
        internal static Vector3[] WeldedNormals(Vector3[] verts, int[] tris, int[] groupOfVertex, int groupCount)
        {
            var normals = new Vector3[verts.Length];
            for (int t = 0; t < tris.Length; t += 3)
            {
                int a = tris[t], b = tris[t + 1], c = tris[t + 2];
                var fn = Vector3.Cross(verts[b] - verts[a], verts[c] - verts[a]);
                normals[a] += fn; normals[b] += fn; normals[c] += fn;
            }
            var groupSum = new Vector3[groupCount];
            for (int i = 0; i < verts.Length; i++) groupSum[groupOfVertex[i]] += normals[i];
            for (int i = 0; i < verts.Length; i++)
            {
                var v = groupSum[groupOfVertex[i]];
                normals[i] = v.sqrMagnitude > 1e-12f ? v.normalized : Vector3.up;
            }
            return normals;
        }
    }
}
