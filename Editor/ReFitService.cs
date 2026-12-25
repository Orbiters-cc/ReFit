using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Orbiters.ReFit.Editor
{
    /// <summary>Public editor facade. Computation is read-only; application is a short, undoable transaction.</summary>
    public static class ReFitService
    {
        public static ReFitResult Execute(ReFitRequest request, ReFitProgress progress = null) =>
            Execute(request, progress, CancellationToken.None);

        public static ReFitResult Execute(ReFitRequest request, ReFitProgress progress,
            CancellationToken cancellationToken)
        {
            var result = new ReFitResult();
            try
            {
                request = request?.Clone();
                var preflight = PrepareSceneAsset(request);
                if (preflight.HasErrors) { result.report = preflight; return result; }
                var computation = new ReFitEngine().Run(request, progress, cancellationToken);
                computation.report.messages.InsertRange(0, preflight.messages);
                return Complete(request, computation, progress, cancellationToken);
            }
            catch (Exception e) { RecordException(result, e); }
            return result;
        }

        /// <summary>
        /// Drive this enumerator on the main thread and dispose it when abandoned. Options are copied at
        /// invocation. Cancellation never applies partial output. Completion is called on the driving thread.
        /// </summary>
        public static IEnumerator ExecuteCoroutine(ReFitRequest request, ReFitProgress progress,
            Action<ReFitResult> onComplete) => ExecuteCoroutine(request, progress, onComplete, CancellationToken.None);

        public static IEnumerator ExecuteCoroutine(ReFitRequest request, ReFitProgress progress,
            Action<ReFitResult> onComplete, CancellationToken cancellationToken)
        {
            return ExecuteCoroutineCore(request?.Clone(), progress, onComplete, cancellationToken);
        }

        private static IEnumerator ExecuteCoroutineCore(ReFitRequest request, ReFitProgress progress,
            Action<ReFitResult> onComplete, CancellationToken cancellationToken)
        {
            var preflight = PrepareSceneAsset(request);
            if (preflight.HasErrors)
            {
                onComplete?.Invoke(new ReFitResult { report = preflight });
                yield break;
            }
            ReFitInputState inputs = null;
            try { inputs = new ReFitInputState(request); }
            catch (Exception e) { preflight.Error("input-capture", e.Message); }
            if (preflight.HasErrors)
            {
                onComplete?.Invoke(new ReFitResult { report = preflight });
                yield break;
            }
            ReFitComputation computation = null;
            var worker = new ReFitEngine().RunCoroutine(request, progress, c => computation = c, cancellationToken);
            using (worker as IDisposable)
                while (worker.MoveNext()) yield return worker.Current;

            if (computation == null)
            {
                onComplete?.Invoke(new ReFitResult { report = preflight });
                yield break;
            }
            computation.report.messages.InsertRange(0, preflight.messages);
            // Only what the fit read counts, and the first real change is named (its kind goes in the fit's report codes).
            ReFitInputState.Change change = null;
            bool checkedInputs = false;
            try { change = inputs.FirstChange(); checkedInputs = true; }
            catch (Exception e) { computation.report.Error("input-validation", e.Message); }
            if (!checkedInputs) computation.success = false;
            else if (change != null)
            {
                computation.success = false;
                computation.report.Error("input-changed-" + change.kind,
                    change.text + " while ReFit was computing, so this fit no longer matches it and was not applied. Run ReFit again.");
            }
            var result = Complete(request, computation, progress, cancellationToken);
            onComplete?.Invoke(result);
        }

        /// <summary>
        /// Refits <paramref name="requests"/> one after the other (an outfit's pieces), each applied before the next is staged
        /// so later pieces see the earlier ones, while what ReFit derives from the bodies (enclosed skin, hierarchies, the
        /// bodies laid onto each other) is kept for the whole batch. <paramref name="onEach"/> receives each result in order;
        /// a cancelled batch stops after the piece it was in.
        /// </summary>
        public static IEnumerator ExecuteBatchCoroutine(IReadOnlyList<ReFitRequest> requests, ReFitProgress progress,
            Action<int, ReFitResult> onEach, CancellationToken cancellationToken)
        {
            var copies = new List<ReFitRequest>();
            if (requests != null) foreach (var request in requests) copies.Add(request?.Clone());
            return ExecuteBatchCore(copies, progress, onEach, cancellationToken);
        }

        private static IEnumerator ExecuteBatchCore(List<ReFitRequest> requests, ReFitProgress progress,
            Action<int, ReFitResult> onEach, CancellationToken cancellationToken)
        {
            using (BeginBatch())
                for (int i = 0; i < requests.Count && !cancellationToken.IsCancellationRequested; i++)
                {
                    int index = i;
                    float from = (float)i / requests.Count, span = 1f / requests.Count;
                    ReFitProgress itemProgress = progress == null ? null : (ReFitProgress)((t, label) => progress(from + span * t, label));
                    var item = ExecuteCoroutineCore(requests[i], itemProgress, r => onEach?.Invoke(index, r), cancellationToken);
                    using (item as IDisposable)
                        while (item.MoveNext()) yield return item.Current;
                }
        }

        /// <summary>
        /// Keeps what ReFit derives from the bodies until disposed, for refits run one by one as a batch (the Orbiters tools'
        /// runner, an outfit's pieces between the same bodies). Dispose it once the batch is done.
        /// </summary>
        public static IDisposable BeginBatch() => ReFitCaches.Batch();

        private static ReFitResult Complete(ReFitRequest request, ReFitComputation computation,
            ReFitProgress progress, CancellationToken cancellationToken)
        {
            var result = new ReFitResult { report = computation.report };
            if (!computation.success || result.report.HasErrors || cancellationToken.IsCancellationRequested)
            {
                if (computation.mesh != null) Object.DestroyImmediate(computation.mesh);
                if (cancellationToken.IsCancellationRequested) ReportCancelled(result.report);
                return result;
            }

            ReFitDebugSession debug = null;
            int undoGroup = -1;
            try
            {
                progress?.Invoke(0.94f, "Applying and saving the result");
                cancellationToken.ThrowIfCancellationRequested();
                // No yielding or client callbacks while this undo group is open.
                Undo.IncrementCurrentGroup();
                undoGroup = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName("ReFit");
                debug = ReFitDebugService.BeginSession(request, result.report);
                debug?.Capture("00_input_asset", request.assetRenderer);
                debug?.CaptureScenePoseAsDefault("01_scene_pose_as_default", request.assetRenderer);
                result.sceneRenderer = ReFitAssetPipeline.ApplyToScene(request, computation, result.report,
                    out var originalState, debug);
                if (result.sceneRenderer == null || result.report.HasErrors)
                {
                    // Application reports why it failed (bone-apply-incomplete...): roll back without a second, "unexpected" error.
                    if (result.report.HasErrors) throw new ReportedFailure();
                    throw new InvalidOperationException("Scene application did not produce a valid result.");
                }

                var subfolder = request.assetRenderer != null ? request.assetRenderer.name : "ReFit";
                result.mesh = computation.mesh;
                result.originalMesh = computation.appliedOriginalMesh;
                result.originalRendererState = originalState;
                result.primaryShapeName = computation.primaryShapeName;
                result.secondaryShapeNames = computation.secondaryShapeNames;
                result.secondarySourceShapeNames = computation.secondarySourceShapeNames;
                result.meshAssetPath = ReFitAssetPipeline.SaveMesh(computation.mesh, subfolder, result.report);
                if (request.settings.savePrefab)
                    result.prefabAssetPath = ReFitAssetPipeline.TrySavePrefab(request, computation, result.sceneRenderer, subfolder, result.report);
                debug?.Finish();
                Undo.FlushUndoRecordObjects();
                Undo.CollapseUndoOperations(undoGroup);
                result.success = true;
            }
            catch (Exception e)
            {
                RecordException(result, e);
                if (undoGroup >= 0)
                {
                    Undo.FlushUndoRecordObjects();
                    Undo.RevertAllDownToGroup(undoGroup);
                }
                if (!string.IsNullOrEmpty(result.prefabAssetPath)) AssetDatabase.DeleteAsset(result.prefabAssetPath);
                if (!string.IsNullOrEmpty(result.meshAssetPath)) AssetDatabase.DeleteAsset(result.meshAssetPath);
                if (computation.mesh != null && !AssetDatabase.Contains(computation.mesh))
                    Object.DestroyImmediate(computation.mesh);
                result.mesh = null;
                result.sceneRenderer = null;
                result.meshAssetPath = null;
                result.prefabAssetPath = null;
                result.originalRendererState?.DiscardRemoved();
                result.originalRendererState = null;
            }
            // A caller's progress handler is not part of committing geometry.
            if (result.success)
            {
                ReFitIssueReporter.ReportResidual(result.report);
                try { ReFitBlendshapeHistory.Record(result.secondarySourceShapeNames); }
                catch (Exception e) { result.report.Warn("recent-blendshapes", e.Message); }
                try { progress?.Invoke(1f, "Done"); }
                catch (Exception e) { result.report.Warn("progress-callback", e.Message); }
            }
            return result;
        }

        // Staged checks of the same asset and avatars, kept until the scene changes (ClearValidationCache): staging copies both
        // avatars, far too slow to repeat for every blendshape picked.
        private static readonly Dictionary<string, ReFitReport> StagedChecks = new Dictionary<string, ReFitReport>();
        private const int StagedChecksKept = 16;

        /// <summary>
        /// Dry run (<see cref="ReFitEngine.Validate"/>). With the target body given, the staged part is kept per asset, avatars,
        /// bodies and fit options, and only the blendshapes are checked again.
        /// </summary>
        public static ReFitReport Validate(ReFitRequest request)
        {
            try
            {
                string key = StagedKey(request);
                if (key == null) return new ReFitEngine().Validate(request);
                if (!StagedChecks.TryGetValue(key, out var staged))
                {
                    if (StagedChecks.Count >= StagedChecksKept) StagedChecks.Clear();
                    staged = StagedChecks[key] = new ReFitEngine().ValidateStaging(request);
                }
                var report = new ReFitReport();
                report.messages.AddRange(staged.messages);
                report.proportionScore = staged.proportionScore;
                if (!staged.HasErrors) ReFitEngine.ValidateShapes(request, request.targetBodyRenderer, report);
                return report;
            }
            catch (Exception e)
            {
                var report = new ReFitReport();
                report.Error("validate-exception", e.Message);
                return report;
            }
        }

        /// <summary>Forgets the kept staged checks: the scene changed (objects added, removed, undone, a scene opened).</summary>
        public static void ClearValidationCache() => StagedChecks.Clear();

        private static string StagedKey(ReFitRequest request)
        {
            if (request?.assetRenderer == null || request.targetAvatar == null || request.targetBodyRenderer == null) return null;
            var settings = request.settings ?? new ReFitSettings();
            return string.Join("|", request.assetRenderer.GetInstanceID(), request.targetAvatar.GetInstanceID(),
                request.targetBodyRenderer.GetInstanceID(), request.sourceAvatar != null ? request.sourceAvatar.GetInstanceID() : 0,
                request.sourceBodyRenderer != null ? request.sourceBodyRenderer.GetInstanceID() : 0, request.mode == ReFitMode.Blendshape,
                settings.coverDifferentBaseBody, settings.replaceArmature, settings.proportionWarningThreshold);
        }

        private static ReFitReport PrepareSceneAsset(ReFitRequest request)
        {
            var report = new ReFitReport();
            try { ReFitAssetPipeline.ValidateSceneAssetArmature(request, report); }
            catch (Exception e) { report.Error("preflight-exception", e.Message); }
            // The bodies are fitted as the clothing is worn: with the shapes its toggles set (hidden fluff, shrunk skin).
            try
            {
                if (request != null && request.wornBodyShapes == null && request.assetRenderer != null)
                    request.wornBodyShapes = ReFitOutfitToggles.WornBodyShapes(request.assetRenderer,
                        request.targetBodyRenderer != null ? request.targetBodyRenderer : ReFitAutoSetup.Body(request.targetAvatar, request.assetRenderer),
                        request.targetAvatar != null ? request.targetAvatar.transform : null);
            }
            catch (Exception e) { report.Warn("worn-shapes-unread", "The clothing's toggles could not be read: " + e.Message); }
            return report;
        }

        private static void RecordException(ReFitResult result, Exception e)
        {
            result.success = false;
            if (e is ReportedFailure) return;
            if (e is OperationCanceledException) ReportCancelled(result.report);
            else result.report.Error("refit-exception", $"Unexpected error: {e.Message}\n{e.StackTrace}");
        }

        // The engine reports the cancellations it observes; only one arriving after it finished is reported here.
        private static void ReportCancelled(ReFitReport report)
        {
            if (!report.messages.Exists(m => m.code == "refit-cancelled"))
                report.Warn("refit-cancelled", "ReFit was cancelled before application.");
        }

        /// <summary>Rolls application back when its failure is already in the report under its own code.</summary>
        private sealed class ReportedFailure : Exception { }
    }
}
