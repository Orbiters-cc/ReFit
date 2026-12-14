using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Orbiters.ReFit.Editor.Tests
{
    // Production reports (ReFit 0.8.1, 15 fits in a row for one or two people): finished fits were thrown away with "An input
    // mesh, pose or renderer changed during computation", because every serialized field of every bone and renderer was
    // compared, and the editor changes some of them by itself while a fit runs.
    public static partial class ReFitDeterministicTestRunner
    {
        /// <summary>Runs a fit through the service; <paramref name="meanwhile"/> runs once the inputs are taken, while it computes.</summary>
        private static ReFitResult FitWhile(ReFitTestFixture fixture, Action meanwhile)
        {
            var request = BuildMeshAndBlendshapeRequest(fixture, fixture.sourceSpaceAccessory.renderer, false);
            request.settings.savePrefab = false;
            ReFitResult result = null;
            bool debug = ReFitDebugService.Enabled;
            ReFitDebugService.Enabled = false;
            var coroutine = ReFitService.ExecuteCoroutine(request, null, r => result = r);
            try
            {
                AssertTrue(coroutine.MoveNext(), "The fit finished before it could be changed meanwhile.");
                AssertTrue(result == null, "The fit ended before it computed: " + FormatReport(result?.report));
                meanwhile();
                var timer = System.Diagnostics.Stopwatch.StartNew();
                while (coroutine.MoveNext())
                {
                    if (timer.Elapsed.TotalSeconds > 30) throw new Exception("The fit did not finish.");
                    Thread.Sleep(1);
                }
                AssertTrue(result != null, "The fit gave no result.");
                return result;
            }
            finally
            {
                (coroutine as IDisposable)?.Dispose();
                ReFitDebugService.Enabled = debug;
                if (!string.IsNullOrEmpty(result?.meshAssetPath)) AssetDatabase.DeleteAsset(result.meshAssetPath);
                else if (result?.mesh != null && !AssetDatabase.Contains(result.mesh)) Object.DestroyImmediate(result.mesh);
            }
        }

        internal static void InputCheck_EditorChangesDoNotVoidAFit()
        {
            using (var fixture = ReFitTestFixture.Create())
            {
                GameObject helper = null;
                Material material = null;
                try
                {
                    var result = FitWhile(fixture, () =>
                    {
                        var body = fixture.target.renderer;
                        var clothing = fixture.sourceSpaceAccessory.renderer;
                        // Unity recomputes a skinned renderer's bounds as it draws it, and its renderer flags as tools set them.
                        var bounds = body.localBounds;
                        bounds.Expand(0.05f);
                        body.localBounds = bounds;
                        clothing.updateWhenOffscreen = !clothing.updateWhenOffscreen;
                        // A shader preview or a tool swaps a material.
                        material = new Material(Shader.Find("Standard")) { hideFlags = HideFlags.HideAndDontSave };
                        body.sharedMaterial = material;
                        // Another tool adds a helper object next to the bones (a gizmo, a VRCFury or Modular Avatar preview).
                        helper = new GameObject("Helper") { hideFlags = HideFlags.HideAndDontSave };
                        helper.transform.SetParent(fixture.target.hips, false);
                        // A tool marks the body mesh and the renderer dirty without changing them.
                        EditorUtility.SetDirty(body.sharedMesh);
                        EditorUtility.SetDirty(body);
                        // A constraint evaluated again writes back the same pose, give or take float noise.
                        var chest = fixture.target.chest;
                        chest.localRotation = chest.localRotation * Quaternion.Euler(0.0001f, 0f, 0f);
                        chest.localPosition += new Vector3(1e-7f, 0f, 0f);
                    });
                    AssertTrue(result.success, "A fit was thrown away for changes the fit does not read: " + FormatReport(result.report));
                }
                finally
                {
                    if (helper != null) Object.DestroyImmediate(helper);
                    if (material != null) Object.DestroyImmediate(material);
                }
            }
        }

        internal static void InputCheck_ABlendshapeSetMeanwhileIsNamed()
        {
            using (var fixture = ReFitTestFixture.Create())
            {
                var body = fixture.target.renderer;
                int shape = body.sharedMesh.GetBlendShapeIndex(BodyShapeName);
                AssertTrue(shape >= 0, "The fixture's body has no test shape.");
                LogAssert.Expect(LogType.Error, new Regex("input-changed-shape-weight"));
                var result = FitWhile(fixture, () => body.SetBlendShapeWeight(shape, 60f));
                AssertTrue(!result.success, "A fit was applied over a body blendshape set while it computed.");
                var error = result.report.messages.FirstOrDefault(m => m.severity == ReFitSeverity.Error);
                AssertTrue(error != null && error.code == "input-changed-shape-weight",
                    "The failure does not say a blendshape weight changed: " + FormatReport(result.report));
                AssertTrue(error.text.Contains(BodyShapeName) && error.text.Contains("Run ReFit again"),
                    "The failure does not name the blendshape: " + error.text);
            }
        }

        // Seen live: after a first fit the clothing is worn under the avatar it should fit, and the next fit named that
        // avatar's body "the clothing".
        internal static void InputCheck_AWornClothingsAvatarIsNamedAsTheAvatar()
        {
            using (var fixture = ReFitTestFixture.Create())
            {
                fixture.sourceSpaceAccessory.root.transform.SetParent(fixture.target.root.transform, true);
                var body = fixture.target.renderer;
                int shape = body.sharedMesh.GetBlendShapeIndex(BodyShapeName);
                LogAssert.Expect(LogType.Error, new Regex("input-changed-shape-weight"));
                var result = FitWhile(fixture, () => body.SetBlendShapeWeight(shape, 60f));
                var error = result.report.messages.FirstOrDefault(m => m.severity == ReFitSeverity.Error);
                AssertTrue(error != null && error.code == "input-changed-shape-weight",
                    "The failure does not say a blendshape weight changed: " + FormatReport(result.report));
                AssertTrue(error.text.Contains("(the avatar it should fit)") && !error.text.Contains("the clothing"),
                    "The avatar's body is not named as the avatar's: " + error.text);
            }
        }

        internal static void InputCheck_ABoneMovedMeanwhileIsNamed()
        {
            using (var fixture = ReFitTestFixture.Create())
            {
                var chest = fixture.target.chest;
                LogAssert.Expect(LogType.Error, new Regex("input-changed-bone-pose"));
                var result = FitWhile(fixture, () => chest.localPosition += new Vector3(0f, 0.01f, 0f));
                AssertTrue(!result.success, "A fit was applied over a bone moved while it computed.");
                var error = result.report.messages.FirstOrDefault(m => m.severity == ReFitSeverity.Error);
                AssertTrue(error != null && error.code == "input-changed-bone-pose",
                    "The failure does not say a bone moved: " + FormatReport(result.report));
                AssertTrue(error.text.Contains("'" + chest.name + "'") && error.text.Contains("the avatar it should fit"),
                    "The failure does not name the bone and its avatar: " + error.text);
            }
        }
    }

    /// <summary>Test Runner entry points for the input check run after a fit computed.</summary>
    public sealed class ReFitInputChangeTests
    {
        [Test] public void EditorChangesDoNotVoidAFit() => ReFitDeterministicTestRunner.InputCheck_EditorChangesDoNotVoidAFit();
        [Test] public void ABlendshapeSetMeanwhileIsNamed() => ReFitDeterministicTestRunner.InputCheck_ABlendshapeSetMeanwhileIsNamed();
        [Test] public void AWornClothingsAvatarIsNamedAsTheAvatar() => ReFitDeterministicTestRunner.InputCheck_AWornClothingsAvatarIsNamedAsTheAvatar();
        [Test] public void ABoneMovedMeanwhileIsNamed() => ReFitDeterministicTestRunner.InputCheck_ABoneMovedMeanwhileIsNamed();
    }
}
