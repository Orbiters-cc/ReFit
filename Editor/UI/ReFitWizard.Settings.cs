using System;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Orbiters.ReFit.Editor
{
    public partial class ReFitWizard
    {
        // ------------------------------------------------------------------
        // Settings page: connection, every advanced option, Orbiters tools, debug
        // ------------------------------------------------------------------

        private void BuildSettings(VisualElement parent)
        {
            var name = new TextField("Blendshape name") { value = settings.blendshapeName };
            name.RegisterValueChangedCallback(e => settings.blendshapeName = e.newValue);
            parent.Add(name);

            var maxDist = new FloatField("Max projection distance (m)") { value = settings.maxProjectionDistance };
            maxDist.RegisterValueChangedCallback(e => settings.maxProjectionDistance = Mathf.Max(0.001f, e.newValue));
            parent.Add(maxDist);

            var falloff = new FloatField("Full-effect distance (m)") { value = settings.falloffStartDistance };
            falloff.RegisterValueChangedCallback(e => settings.falloffStartDistance = Mathf.Max(0f, e.newValue));
            parent.Add(falloff);

            AddIntFieldWithReset(parent, "Transferred blendshape smoothing iterations", 0, 10,
                settings.transferredBlendshapeSmoothingIterations,
                ReFitSettings.DefaultTransferredBlendshapeSmoothingIterations,
                value => settings.transferredBlendshapeSmoothingIterations = value);

            AddFloatFieldWithReset(parent, "Transferred blendshape smoothing strength", 0f, 1f,
                settings.transferredBlendshapeSmoothingStrength,
                ReFitSettings.DefaultTransferredBlendshapeSmoothingStrength,
                value => settings.transferredBlendshapeSmoothingStrength = value);

            var tubes = new Toggle("Preserve closed tubes") { value = settings.preserveClosedTubes,
                tooltip = "Automatically detect closed tubular rings and preserve their thickness while fitting. Other meshes keep surface fitting." };
            tubes.RegisterValueChangedCallback(e => settings.preserveClosedTubes = e.newValue);
            parent.Add(tubes);
#if REFIT_VRCHAT_AVATARS
            var rigid = new Toggle("Keep rigid pieces on the body (beta)") { value = settings.keepRigidPiecesOnBody,
                tooltip = "Buttons, studs, buckles and other pieces a refit cannot bend follow the body's blendshapes when the avatar is built (Orbiters Follow Body Blendshapes)." };
            rigid.RegisterValueChangedCallback(e => settings.keepRigidPiecesOnBody = e.newValue);
            parent.Add(rigid);
#endif

            var normalFilter = new Toggle("Filter by normals") { value = settings.filterByNormal };
            normalFilter.RegisterValueChangedCallback(e => settings.filterByNormal = e.newValue);
            parent.Add(normalFilter);

            var regionFilter = new Toggle("Filter by body region") { value = settings.filterByBoneRegion };
            regionFilter.RegisterValueChangedCallback(e => settings.filterByBoneRegion = e.newValue);
            parent.Add(regionFilter);

            if (mode != ReFitMode.Blendshape)
            {
                var replace = new Toggle("Replace armature with target's") { value = settings.replaceArmature };
                replace.RegisterValueChangedCallback(e => settings.replaceArmature = e.newValue);
                parent.Add(replace);

                var weights = new Toggle("Transfer skin weights from target") { value = settings.transferWeights };
                weights.RegisterValueChangedCallback(e => settings.transferWeights = e.newValue);
                parent.Add(weights);

                var keepExtra = new Toggle("Keep extra bones (physics, props)") { value = settings.keepExtraBoneVertices };
                keepExtra.RegisterValueChangedCallback(e => settings.keepExtraBoneVertices = e.newValue);
                parent.Add(keepExtra);
            }

            var normals = new Toggle("Recalculate shape normals") { value = settings.recalculateNormalDeltas };
            normals.RegisterValueChangedCallback(e => settings.recalculateNormalDeltas = e.newValue);
            parent.Add(normals);
        }

        private static void AddInlineHelp(VisualElement parent, string text)
        {
            var label = new Label(text);
            label.AddToClassList("refit-help");
            parent.Add(label);
        }

        private static void AddIntFieldWithReset(VisualElement parent, string label, int min, int max,
            int currentValue, int defaultValue, Action<int> apply)
        {
            var row = CreateResetFieldRow();

            var field = new IntegerField(label) { value = Mathf.Clamp(currentValue, min, max) };
            PrepareResetField(field);
            field.RegisterValueChangedCallback(e =>
            {
                var value = Mathf.Clamp(e.newValue, min, max);
                if (value != e.newValue)
                    field.SetValueWithoutNotify(value);
                apply(value);
            });
            row.Add(field);

            var reset = new Button(() =>
            {
                var value = Mathf.Clamp(defaultValue, min, max);
                field.SetValueWithoutNotify(value);
                apply(value);
            })
            { text = "Reset" };
            PrepareResetButton(reset);
            row.Add(reset);

            parent.Add(row);
        }

        private static void AddFloatFieldWithReset(VisualElement parent, string label, float min, float max,
            float currentValue, float defaultValue, Action<float> apply)
        {
            var row = CreateResetFieldRow();

            var field = new FloatField(label) { value = Mathf.Clamp(currentValue, min, max) };
            PrepareResetField(field);
            field.RegisterValueChangedCallback(e =>
            {
                var value = Mathf.Clamp(e.newValue, min, max);
                if (!Mathf.Approximately(value, e.newValue))
                    field.SetValueWithoutNotify(value);
                apply(value);
            });
            row.Add(field);

            var reset = new Button(() =>
            {
                var value = Mathf.Clamp(defaultValue, min, max);
                field.SetValueWithoutNotify(value);
                apply(value);
            })
            { text = "Reset" };
            PrepareResetButton(reset);
            row.Add(reset);

            parent.Add(row);
        }

        private static VisualElement CreateResetFieldRow()
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.marginTop = 2;
            row.style.width = Length.Percent(100);
            row.style.flexGrow = 1f;
            row.style.overflow = Overflow.Hidden;
            return row;
        }

        private static void PrepareResetField(BaseField<int> field)
        {
            PrepareResetField((VisualElement)field);
            PrepareResetFieldLabel(field);
        }

        private static void PrepareResetField(BaseField<float> field)
        {
            PrepareResetField((VisualElement)field);
            PrepareResetFieldLabel(field);
        }

        private static void PrepareResetField(VisualElement field)
        {
            field.style.flexGrow = 1f;
            field.style.flexShrink = 1f;
            field.style.flexBasis = 0;
            field.style.minWidth = 0;
            field.style.marginRight = 6;
        }

        private static void PrepareResetFieldLabel<T>(BaseField<T> field)
        {
            if (field.labelElement == null) return;
            field.labelElement.style.flexShrink = 1f;
            field.labelElement.style.minWidth = 0;
            field.labelElement.style.whiteSpace = WhiteSpace.Normal;
        }

        private static void PrepareResetButton(Button reset)
        {
            reset.AddToClassList("refit-button");
            reset.AddToClassList("refit-button--small");
            reset.style.flexGrow = 0f;
            reset.style.flexShrink = 0f;
            reset.style.width = 64;
            reset.style.minWidth = 64;
            reset.style.maxWidth = 64;
        }

        private void BuildToolSettings()
        {
            Text(content, "Settings", "refit-page-title");
            Text(content, "Every option of the fit, kept for this window until you close it. The defaults suit most clothing.", "refit-help");

            var fitting = SettingsCard("Fitting");
            BuildSettings(fitting);

            if (ReFitRecordIntegration.IsAvailable)
            {
                var tools = SettingsCard("Orbiters tools");
                var recordResults = new Toggle("Link transferred blendshapes to the body")
                {
                    value = ReFitRecordIntegration.Enabled
                };
                recordResults.AddToClassList("refit-field");
                recordResults.RegisterValueChangedCallback(e => ReFitRecordIntegration.Enabled = e.newValue);
                tools.Add(recordResults);
                AddInlineHelp(tools, "Records each result on the refitted mesh: its transferred blendshapes follow every animation of the body's shapes when the avatar is built, MCB keeps it per custom base version, and MCB or My Avatar can restore the original mesh. Enabled by default.");
            }

            var connection = SettingsCard("Connection");
            var devEnvironment = new Toggle("Dev Environment")
            {
                value = ReFitCommissionClient.IsDevEnvironment
            };
            devEnvironment.AddToClassList("refit-field");
            devEnvironment.RegisterValueChangedCallback(e =>
            {
                ReFitCommissionClient.IsDevEnvironment = e.newValue;
                commissionCreators = null;
                commissionError = null;
                commissionCreatorsLoading = false;
                commissionHandoffLoading = false;
            });
            connection.Add(devEnvironment);
            connection.Add(OrbitersNoticeElement.DevelopmentOnly());
            AddInlineHelp(connection, "Uses the local Orbiters API on port 4100. Production is used when disabled. This setting is shared with MCB when MCB is installed.");

            BuildDiagnosticsSettings();

            var debugCard = SettingsCard("Debug");
            var debug = new Toggle("Debug mode") { value = ReFitDebugService.Enabled };
            debug.AddToClassList("refit-field");
            debug.RegisterValueChangedCallback(e => ReFitDebugService.Enabled = e.newValue);
            debugCard.Add(debug);
            AddInlineHelp(debugCard, "When enabled, ReFit logs diagnostics and creates scene copies of the asset after each apply step.");

            var projection = new Toggle("Projection gizmos") { value = ReFitProjectionGizmoService.Enabled };
            projection.AddToClassList("refit-field");
            projection.RegisterValueChangedCallback(e => ReFitProjectionGizmoService.Enabled = e.newValue);
            debugCard.Add(projection);
            AddInlineHelp(debugCard, "When debug mode is enabled, ReFit stores source/target projection lines on debug snapshots. This toggle only shows or hides them in the Scene view; details appear when hovering a line.");

            AddIntFieldWithReset(
                debugCard,
                "Projection display budget",
                ReFitProjectionGizmoService.MinDisplaySampleBudget,
                ReFitProjectionGizmoService.MaxDisplaySampleBudget,
                ReFitProjectionGizmoService.DisplaySampleBudget,
                ReFitProjectionGizmoService.DefaultDisplaySampleBudget,
                ReFitProjectionGizmoService.SetDisplaySampleBudget);
            AddInlineHelp(debugCard, "Limits Scene view drawing cost only; debug mode still captures every projection group. Increase it for small snapshots when you need denser rays.");

            var flush = FlatButton("Remove debug objects from scene", () =>
            {
                var removed = ReFitDebugService.FlushSceneDebugObjects();
                Debug.Log($"[ReFit] Debug flush removed {removed} session(s).");
            }, "refit-button--ghost", "refit-settings__action");
            debugCard.Add(flush);
        }

        // A titled card of the settings page.
        private VisualElement SettingsCard(string title)
        {
            var card = Box(content, "refit-card", "refit-settings-card");
            Text(card, title, "refit-section", "refit-settings-card__title");
            return card;
        }
    }
}
