using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Orbiters.ReFit.Editor.Tests
{
    /// <summary>
    /// ReFit's style sheet loads without warnings: Unity's style sheets have no :first-child or :last-child, and each
    /// rule using one said "Unknown pseudo class" in the person's console whenever ReFit's window opened.
    /// </summary>
    public sealed class ReFitProductionIssueTests
    {
        private const string Path = "Packages/orbiters.refit/Editor/UI/refit.uss";

        // Unity's style sheets have no :first-child or :last-child: each rule using one said "Unknown pseudo class" in the
        // person's console whenever ReFit's window opened.
        [Test]
        public void TheStyleSheetUsesOnlyWhatUnityUnderstands()
        {
            var said = new List<string>();
            void Listen(string message, string stack, LogType type) { if (type != LogType.Log) said.Add(message); }
            Application.logMessageReceived += Listen;
            try
            {
                AssetDatabase.ImportAsset(Path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<StyleSheet>(Path));
            }
            finally { Application.logMessageReceived -= Listen; }
            CollectionAssert.IsEmpty(said);
        }

        // "Rebuilt armature has 2 skinned root branch(es)" stopped the fit without a word on what to change.
        [Test]
        public void ClothingWithSeveralBoneTreesIsToldWhatToChange()
        {
            string message = ReFitAssetPipeline.MultipleRootBranchesMessage("Jacket/Armature", 2, "Hips, Tail");
            StringAssert.Contains("Hips, Tail", message);
            StringAssert.Contains("Made for", message);
            StringAssert.Contains("fit again", message);
            StringAssert.Contains("fit again", ReFitAssetPipeline.MultipleRootBranchesMessage("Jacket/Armature", 0, ""));
        }
    }
}
