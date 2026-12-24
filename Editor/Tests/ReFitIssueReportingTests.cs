using NUnit.Framework;
using UnityEngine;

namespace Orbiters.ReFit.Editor.Tests
{
    /// <summary>
    /// ReFit's use of Orbiters Toolkit's shared issue reporter (masking, queueing, sending, the trail, events and the
    /// on-by-default setting are the Toolkit's, tested there): which logs are ReFit's and what its switch says.
    /// </summary>
    public sealed class ReFitIssueReportingTests
    {
        [Test]
        public void TheReporterIsReFits()
        {
            Assert.AreEqual("ReFit", ReFitIssueReporter.Reporter.ToolName);
            Assert.AreEqual("ReFit", ReFitIssueReporter.Options().SettingsKey, "The choice is kept where it always was.");
            Assert.AreEqual("orbiters.refit", ReFitIssueReporter.Options().PackageName, "Reports say its version.");
        }

        [Test]
        public void OnlyReFitsOwnLogsAreReported()
        {
            var reporter = ReFitIssueReporter.Reporter;
            const string own = "UnityEngine.Debug:LogWarning (object)\nOrbiters.ReFit.Editor.ReFitEngine:Run () (at Packages/orbiters.refit/Editor/ReFitEngine.cs:12)";
            const string throughMyAvatar = "Orbiters.ReFit.Editor.ReFitEngine.Run () (at Packages/orbiters.refit/Editor/ReFitEngine.cs:40)\nOrbiters.MyAvatar.Editor.Clothing.Fit ()";
            const string myAvatarThrows = "Orbiters.MyAvatar.Editor.Clothing.Fit ()\nOrbiters.ReFit.Editor.ReFitWizard.Run ()";
            const string test = "UnityEngine.Debug:LogError (object)\nOrbiters.ReFit.Editor.ReFitEngine:Run ()\nOrbiters.ReFit.Editor.Tests.ReFitSyntheticTests:Run ()";
            Assert.True(reporter.IsOwnLog(own, LogType.Warning));
            Assert.True(reporter.IsOwnLog(throughMyAvatar, LogType.Exception), "Thrown in ReFit, whoever called it.");
            Assert.False(reporter.IsOwnLog(myAvatarThrows, LogType.Exception), "Thrown in My Avatar: My Avatar's.");
            Assert.False(reporter.IsOwnLog(test, LogType.Error), "A test's deliberate failure.");
        }

        // What a fit measured is in its report and in the note it ends with; one fit logged up to one a blendshape, and each
        // was a report (production reports, 2026-12).
        [Test]
        public void MeasuredOutcomesAreNotReports()
        {
            var reporter = ReFitIssueReporter.Reporter;
            const string stack = "UnityEngine.Debug:LogWarning (object)\nOrbiters.ReFit.ReFitReport:Add (Orbiters.ReFit.ReFitSeverity,string,string) (at Packages/orbiters.refit/Runtime/ReFitTypes.cs:306)";
            foreach (string code in new[] { "surface-coverage-limited", "cloth-fit-limited", "proportions-mismatch", "proportions-unmeasured", "no-humanoid-rig", "armature-match-weak", "armature-match-none" })
                Assert.False(reporter.IsOwnLog("[ReFit] " + code + ": 12.5mm", stack, LogType.Warning), code);
            foreach (string message in new[] { "[ReFit] record-failed: x", "[ReFit] cloth-fit-limited-by-a-fault: x", "cloth-fit-limited: x", "[ReFit] refit-cancelled: x" })
                Assert.True(reporter.IsOwnLog(message, stack, LogType.Warning), message);
            Assert.True(reporter.IsOwnLog("[ReFit] cloth-fit-limited: x", stack, LogType.Error), "Only as the warning it is.");
        }

        [Test]
        public void OnlyADeepResidualIsReportedOnceAFit()
        {
            var report = new ReFitReport();
            Assert.IsNull(ReFitIssueReporter.Residual(report));
            for (int shape = 0; shape < 10; shape++) report.Limited("surface-coverage-limited", "shape " + shape + ": clothing remains", .0205f);
            report.Limited("surface-coverage-limited", "clear of it, but close", -.001f);
            report.Warn("proportions-mismatch", "The avatars differ.");
            Assert.IsNull(ReFitIssueReporter.Residual(report), "Under 40 mm");
            report.Limited("cloth-fit-limited", "Jacket on Fox: 3 skin vertices", .0931f);
            report.Limited("surface-coverage-limited", "Jacket on Fox", .04f);
            string text = ReFitIssueReporter.Residual(report);
            StringAssert.Contains("93.1 mm", text);
            StringAssert.Contains("cloth-fit-limited, 12 of", text);
            StringAssert.DoesNotContain("Jacket", text, "No name goes with it.");
        }

        [Test]
        public void TheSwitchSaysWhatIsSent()
        {
            string text = ReFitIssueReporter.Reporter.ConsentText;
            StringAssert.Contains("On until you turn it off", text);
            StringAssert.Contains("latest log lines", text);
            StringAssert.Contains("ReFit", text);
            StringAssert.Contains("stack traces", text);
            StringAssert.Contains("every Unity project on this computer", text);
            StringAssert.Contains("Orbiters account", text);
        }

        // Sent until the person turns it off; the notice at the bottom of its page (the Toolkit's, which keeps anything from
        // leaving before it showed, tested there) stays until it is answered.
        [Test]
        public void DiagnosticsAreSentByDefaultAndTheNoticeStaysUntilAnswered()
        {
            var reporter = ReFitIssueReporter.Reporter;
            const string share = "ReFit_ShareIssueLogs", shown = "ReFit_DiagnosticsNoticeShown";
            bool hadShare = UnityEditor.EditorPrefs.HasKey(share), wasShare = UnityEditor.EditorPrefs.GetBool(share, false);
            bool hadShown = UnityEditor.EditorPrefs.HasKey(shown), wasShown = UnityEditor.EditorPrefs.GetBool(shown, false);
            try
            {
                UnityEditor.EditorPrefs.DeleteKey(share);
                UnityEditor.EditorPrefs.DeleteKey(shown);
                Assert.True(reporter.ShareIssueLogs, "On until turned off.");
                Assert.True(reporter.NoticeNeeded);
                Assert.False(reporter.NoticeShown);
                reporter.NoticeShown = true;
                Assert.True(reporter.NoticeNeeded, "The notice stays until it is answered.");
                reporter.ShareIssueLogs = false;
                Assert.False(reporter.ShareIssueLogs, "The person's choice is kept.");
                Assert.False(reporter.NoticeNeeded);
            }
            finally
            {
                if (hadShare) UnityEditor.EditorPrefs.SetBool(share, wasShare); else UnityEditor.EditorPrefs.DeleteKey(share);
                if (hadShown) UnityEditor.EditorPrefs.SetBool(shown, wasShown); else UnityEditor.EditorPrefs.DeleteKey(shown);
                reporter.Refresh();
            }
        }
    }
}
