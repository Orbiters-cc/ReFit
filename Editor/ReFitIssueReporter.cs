using System;
using System.Globalization;
using Orbiters.Toolkit.Editor;
using UnityEditor;
using UnityEngine;

namespace Orbiters.ReFit.Editor
{
    /// <summary>
    /// ReFit's diagnostics, sent until the person turns them off (Enzo, 2026-12-02: opt-in brought no report at all): its
    /// own warnings and errors, a note when a fit ends (<see cref="OrbitersIssueReporter.Event"/>) and, with each report,
    /// its latest log lines, sent by Orbiters Toolkit's shared reporter, which masks them and bounds what is sent. Nothing
    /// leaves before the wizard showed the Toolkit's notice (DiagnosticsNotice, under its page) once on this computer. Its
    /// switch is in the wizard's settings (ReFitWizard.Diagnostics).
    /// </summary>
    [InitializeOnLoad]
    internal static class ReFitIssueReporter
    {
        internal const string ToolName = "ReFit";

        internal static IssueReporterOptions Options() => new IssueReporterOptions
        {
            ToolName = ToolName,
            SettingsKey = "ReFit",
            PackageName = "orbiters.refit",
            Namespaces = new[] { "Orbiters.ReFit." },
            TestNamespaces = new[] { "Orbiters.ReFit.Editor.Tests" },
            IsOutcome = (message, type) => type == LogType.Warning && IsOutcome(message)
        };

        // What a fit measured, and notes about the avatars it was given: the wizard shows them, and the note a fit ends with
        // counts their codes. One fit logs up to one a blendshape, so they never are reports of their own (Residual is).
        private static readonly string[] Outcomes =
        {
            "surface-coverage-limited", "cloth-fit-limited", "proportions-mismatch", "proportions-unmeasured",
            "no-humanoid-rig", "armature-match-weak", "armature-match-none"
        };

        internal static bool IsOutcome(string message)
        {
            const string prefix = "[ReFit] ";
            if (message == null || !message.StartsWith(prefix, StringComparison.Ordinal)) return false;
            foreach (string code in Outcomes)
                if (string.CompareOrdinal(message, prefix.Length, code, 0, code.Length) == 0 &&
                    message.Length > prefix.Length + code.Length && message[prefix.Length + code.Length] == ':') return true;
            return false;
        }

        /// <summary>How deep in the body clothing must be left for the fit to be ReFit's to look at, in metres on a body of a person's size.</summary>
        internal const float ReportedResidual = .04f;

        /// <summary>
        /// What to report of a fit that left clothing <see cref="ReportedResidual"/> or deeper in what it covers: one line for
        /// the whole fit, from its worst place, without any name. Null when it did not.
        /// </summary>
        internal static string Residual(ReFitReport report)
        {
            ReFitMessage worst = null;
            int limited = 0;
            foreach (var message in report.messages)
            {
                if (message == null || message.inside <= 0f) continue;
                limited++;
                if (worst == null || message.inside > worst.inside) worst = message;
            }
            if (worst == null || worst.inside < ReportedResidual) return null;
            return string.Format(CultureInfo.InvariantCulture, "The fit left clothing {0:0.0} mm deep ({1}, {2} of its shapes and stages)",
                worst.inside * 1000f, worst.code, limited);
        }

        /// <summary>Called once as a fit ends.</summary>
        internal static void ReportResidual(ReFitReport report)
        {
            string text = Residual(report);
            if (text != null) Reporter.Shown(text);
        }

        // Registered as the editor loads, so what ReFit logs while it starts is not missed.
        internal static readonly OrbitersIssueReporter Reporter = OrbitersIssueReporter.Register(Options());

        static ReFitIssueReporter()
        {
        }
    }
}
