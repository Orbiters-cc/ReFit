using Orbiters.Toolkit.Editor;
using UnityEditor;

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
            TestNamespaces = new[] { "Orbiters.ReFit.Editor.Tests" }
        };

        // Registered as the editor loads, so what ReFit logs while it starts is not missed.
        internal static readonly OrbitersIssueReporter Reporter = OrbitersIssueReporter.Register(Options());

        static ReFitIssueReporter()
        {
        }
    }
}
