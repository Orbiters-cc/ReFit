using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Orbiters.Toolkit.Editor;
using UnityEditor;
using UnityEngine.UIElements;

namespace Orbiters.ReFit.Editor
{
    public partial class ReFitWizard
    {
        // Settings card: the switch of the diagnostics sent to Orbiters by the Toolkit's shared reporter (on until turned
        // off), with what sharing sends.
        private void BuildDiagnosticsSettings()
        {
            var reporter = ReFitIssueReporter.Reporter;
            var card = SettingsCard("Diagnostics");
            var share = new Toggle("Share ReFit diagnostics") { value = reporter.ShareIssueLogs };
            share.AddToClassList("refit-field");
            card.Add(share);

            var levelRow = SetupRow(card, "Send from");
            var level = new SegmentedControl(OrbitersIssueReporter.LevelNames, index => reporter.MinSeverityLevel = index + 1);
            level.AddToClassList("refit-setup__control");
            level.SetIndex(reporter.MinSeverityLevel - 1);
            levelRow.Add(level);
            levelRow.SetEnabled(share.value);
            share.RegisterValueChangedCallback(e =>
            {
                reporter.ShareIssueLogs = e.newValue;
                levelRow.SetEnabled(e.newValue);
            });
            AddInlineHelp(card, reporter.ConsentText);
        }

        // When the run started, for the note its end sends.
        [NonSerialized] private double executionStarted;

        // A run ended (done, failed or cancelled): ReFit's diagnostics get a note of it, with counts, the report's codes and
        // the time it took, never asset, avatar or base names (the report's texts hold them; its errors and warnings were
        // logged as they came and go with their own text, masked).
        private void RecordFitEvent()
        {
            try
            {
                var results = outfitResults.Count > 0 ? outfitResults.Select(r => r.result).ToList() : new List<ReFitResult> { lastResult };
                int parts = results.Count, fitted = results.Count(r => r != null && r.success);
                var messages = results.Where(r => r != null).SelectMany(r => r.report.messages).Where(m => m != null).ToList();
                bool cancelled = messages.Any(m => m.code == "refit-cancelled");
                string outcome = cancelled ? "cancelled" : fitted == parts ? "done" : fitted == 0 ? "failed" : "partly done";
                double seconds = executionStarted > 0 ? EditorApplication.timeSinceStartup - executionStarted : 0;
                string mode = lastRequest != null ? lastRequest.mode.ToString() : "unknown";
                string warnings = Codes(messages, ReFitSeverity.Warning, "warning");
                ReFitIssueReporter.Reporter.Event(string.Format(CultureInfo.InvariantCulture,
                    "Fit {0}: {1} of {2} part{3} fitted, mode {4}, made for {5}{6}; {7}{8}; {9:0.0} s",
                    outcome, fitted, parts, parts == 1 ? "" : "s", mode, madeFor, refitOutfit && parts > 1 ? ", whole outfit" : "",
                    Codes(messages, ReFitSeverity.Error, "error"), warnings.Length > 0 ? ", " + warnings : "", seconds));
            }
            catch (Exception)
            {
                // A note that cannot be made is not a failed fit.
            }
        }

        // "2 errors (original-base-missing, refit-exception)": the report's codes only, which name no asset.
        private static string Codes(List<ReFitMessage> messages, ReFitSeverity severity, string noun)
        {
            var codes = messages.Where(m => m.severity == severity).Select(m => m.code).Where(c => !string.IsNullOrEmpty(c)).ToList();
            if (severity == ReFitSeverity.Warning && codes.Count == 0) return string.Empty;
            string text = codes.Count + " " + noun + (codes.Count == 1 ? "" : "s");
            return codes.Count == 0 ? text : text + " (" + string.Join(", ", codes.Distinct().Take(8)) + ")";
        }
    }
}
