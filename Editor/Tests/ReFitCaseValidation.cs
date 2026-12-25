using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Orbiters.Toolkit.Armature;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;
using Orbiters.Toolkit.Meshes;

namespace Orbiters.ReFit.Editor.Tests
{
    /// <summary>
    /// Opt-in replays of reported refits, from private local assets under <c>Assets/ReFitCases</c>: a jockstrap made for the
    /// Winterpaw base refitted onto an Ultipaw ("made for another avatar base", then "Yes, it was made for it"), and a
    /// Wickerbeast onesie refitted onto a ThiccWiker ("Placed by hand": the different-base coverage). Transforms and
    /// mesh references are copied into a preview scene; the user's scene, selection and avatars are never touched.
    /// Images, CSV and reports go to <see cref="Output"/>.
    /// </summary>
    public static class ReFitCaseValidation
    {
        public const string Output = "Library/ReFitTests/cases/";
        private const string StatusKey = "Orbiters.ReFit.CaseValidation.Status";

        /// <summary>One reported refit: the avatars and the clothing as the user had them, and the wizard's choices.</summary>
        public sealed class Case
        {
            public string name, sourcePath, targetPath, clothingPath;
            /// <summary>The clothing model's renderer to refit (null: its first one).</summary>
            public string clothingName;
            /// <summary>The body renderers' names in the source and target models.</summary>
            public string sourceBodyName = "Body", targetBodyName = "Body";
            /// <summary>Body shapes the outfit's toggle sets while the clothing is worn (both bodies), as its prefab has them.</summary>
            public Dictionary<string, float> wornShapes = new Dictionary<string, float>();
            /// <summary>Target body blendshape weights as set in the user's scene (by name).</summary>
            public Dictionary<string, float> targetWeights = new Dictionary<string, float>();
            /// <summary>Body shapes transferred with the fit (MeshAndBlendshape when any).</summary>
            public List<string> shapes = new List<string>();
            /// <summary>The window's "Placed by hand": the different-base coverage pass.</summary>
            public bool coverDifferentBaseBody;
            /// <summary>Close-ups around the crotch in addition to views framing the whole clothing.</summary>
            public bool fullBody;
            /// <summary>Made for another avatar and placed over this one by hand: refitted onto the same body (source = target).</summary>
            public bool sameBody;
            /// <summary>Refitted as My Avatar asks Orbiters Toolkit to: the clothing keeps its armature, the Toolkit's tightness.</summary>
            public bool myAvatar;
            /// <summary>
            /// Made for another body and put on the target by My Avatar: resized and aligned to its armature (Orbiters Toolkit's
            /// AttachmentFit, when its armature differs), then refitted from the original base, with coverage when My Avatar asks
            /// for it (ClothingCoverage: resized garments). Implies <see cref="myAvatar"/>.
            /// </summary>
            public bool placed;
            /// <summary>
            /// Of a <see cref="placed"/> case: made for the target's original base (My Avatar's fit check), so not made for
            /// another body even when the placement resized it.
            /// </summary>
            public bool madeForOriginal;
            /// <summary>Pieces of the same clothing model worn under this one: fitted first, then kept covered (coverage layers).</summary>
            public List<string> layers = new List<string>();
        }

        public static readonly Case Jockstrap = new Case
        {
            name = "jockstrap",
            sourcePath = "Assets/my custom winterpaw orbit/default_MasculineCanine.v1.5.fbx",
            targetPath = "Assets/my custom winterpaw orbit/ulti paw v2.8.fbx",
            clothingPath = "Assets/ReFitCases/Jockstrap/own - classicJockstrap - wpCanine.fbx",
            shapes = { "orbit muscles" },
        };

        public static readonly Case Onesie = new Case
        {
            name = "onesie",
            sourcePath = "Assets/ReFitCases/Wickerbeast/Wickerbeast Basebody 2.fbx",
            targetPath = "Assets/ReFitCases/Wickerbeast/hinderance.fbx",
            clothingPath = "Assets/ReFitCases/Wickerbeast/WickerOnesie.prefab",
            targetWeights = { { "Claw.short", 100 }, { "VVorthy - normal fix - Reverted", 100 } },
            shapes = { "VVorthy - normal fix - Reverted" },
            coverDifferentBaseBody = true,
            fullBody = true,
        };

        /// <summary>False, with the first missing asset, when the case's private assets are not in this project.</summary>
        public static bool Available(Case setup, out string missing)
        {
            foreach (var path in new[] { setup.sourcePath, setup.targetPath, setup.clothingPath })
                if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null) { missing = path; return false; }
            missing = null;
            return true;
        }

        private const string NovabeastPath = "Assets/Novabeast_V1_2/FBX/Novabeast.fbx";

        /// <summary>Novabeast clothing refitted onto a Novabeast-derived body: the Hypernova (latex set) or the Ultinova (LunaVRC).</summary>
        private static Case Novabeast(string name, string targetPath, string clothingPath, string clothingName)
        {
            var setup = new Case
            {
                name = name, sourcePath = NovabeastPath, targetPath = targetPath, clothingPath = clothingPath, clothingName = clothingName, fullBody = true,
            };
            // The LunaVRC prefabs' VRCFury toggles: what each part sets on the body while it is worn.
            foreach (var shape in clothingName == "Turtle neck" ? new[] { "shrinkChest", "shrinkUpperarms", "hideChestfluff", "hideCollar" }
                     : clothingName == "Sweater" ? new[] { "shrinkUpperarms", "hideChestfluff" }
                     : clothingName == "Dress Pants" || clothingName == "Sweats" ? new[] { "shrinkHips", "shrinkThighs" } : new string[0])
                setup.wornShapes[shape] = 100;
            if (targetPath == Ultinova)
            {
                // As MCB sets up an Ultinova: its default shapes on, its muscle shapes followed.
                foreach (var shape in new[] { "orbit muscles 9", "handsome", "round ears", "goatee", "beard", "hideCollar", "hide blush" })
                    setup.targetWeights[shape] = 100;
                setup.shapes.Add("orbit muscles 9");
                setup.shapes.Add("bodybuilder");
            }
            else
                // The Hypernova's body shapes, followed (all at 100 for the shaped measurements).
                setup.shapes.AddRange(new[] { "Muscular", "Wider Torso", "Bigger Arms", "Bigger Legs", "Bigger Ass" });
            return setup;
        }

        private const string Hypernova = "Assets/ReFitCases/Hypernova/hyperbeastv3_bald.fbx", Latex = "Assets/ReFitCases/Hypernova/Novabeast Latex Cosmetics v1.2.fbx";
        private const string Ultinova = "Assets/MCB/Authoring/Ultinova/Source/ultinova_27.fbx";
        private const string Classy = "Assets/LunaVRC/Classy/FBX/Novabeast Classy.fbx", Comfy = "Assets/LunaVRC/Comfy/FBX/Novabeast Comfy.fbx";

        public static readonly Case[] NovabeastCases =
        {
            Novabeast("latex-catsuit", Hypernova, Latex, "Catsuit"),
            Novabeast("latex-corset", Hypernova, Latex, "Corset"),
            Novabeast("latex-panties", Hypernova, Latex, "Panties"),
            Novabeast("latex-legs", Hypernova, Latex, "Legs"),
            Novabeast("latex-arms", Hypernova, Latex, "Arms"),
            Novabeast("latex-sleevetop", Hypernova, Latex, "Sleevetop"),
            Novabeast("latex-collar", Hypernova, Latex, "Rubber Collar"),
            Novabeast("classy-turtleneck", Ultinova, Classy, "Turtle neck"),
            Novabeast("classy-pants", Ultinova, Classy, "Dress Pants"),
            Novabeast("classy-chain", Ultinova, Classy, "Chain"),
            Novabeast("comfy-sweater", Ultinova, Comfy, "Sweater"),
            Novabeast("comfy-sweats", Ultinova, Comfy, "Sweats"),
            Novabeast("comfy-tanktop", Ultinova, Comfy, "Tank top"),
        };

        /// <summary>The v1 FBX fixture: a sleeve on body A refitted onto the sculpted body B (all in one model).</summary>
        public static readonly Case FbxFixture = new Case
        {
            name = "fbx", sourcePath = "Packages/orbiters.refit/ReFit unit test v1.fbx", targetPath = "Packages/orbiters.refit/ReFit unit test v1.fbx",
            clothingPath = "Packages/orbiters.refit/ReFit unit test v1.fbx", clothingName = "Body Clothing for A", targetBodyName = "Body custom edit", fullBody = true,
        };

        /// <summary>The v1 FBX fixture's authored result on body B, worn by both bodies (its "unfitted" pictures show it on B).</summary>
        public static readonly Case FbxExpected = new Case
        {
            name = "fbx-expected", sourcePath = FbxFixture.sourcePath, targetPath = FbxFixture.targetPath, clothingPath = FbxFixture.clothingPath,
            clothingName = "Body Result Clothing for B", targetBodyName = "Body custom edit", fullBody = true,
        };

        private const string MuscleDruffle = "Assets/Marvii edits/Buffle/Muscle Druffle.prefab", FashionSuit = "Assets/[P.0.E] - FashionSuit/Fbx/[P.0.E] - FashionSuit - Vulper.fbx";

        /// <summary>A FashionSuit part (made for the Vulper) placed by hand over the Muscle Druffle, following its MarvEdit shape.</summary>
        private static Case Suit(string name, string part) => new Case
        {
            name = name, sourcePath = MuscleDruffle, targetPath = MuscleDruffle, clothingPath = FashionSuit, clothingName = part,
            shapes = { "MarvEdit" }, coverDifferentBaseBody = true, sameBody = true, fullBody = true,
        };

        /// <summary>
        /// Outfits from the user's refit folder and the project: the Song Bird jacket made for the Rexouium on the Ultirex V5.1
        /// custom base, the Hoodie made for the Winterpaw on the Ultipaw, the FashionSuit placed over the Muscle Druffle.
        /// </summary>
        public static readonly Case[] OutfitCases =
        {
            new Case
            {
                name = "rex-jacket", sourcePath = "Assets/MCB/Authoring/Ultirex/Originals/RexouiumRig1.5_V264_FthrOptions.fbx",
                targetPath = "Assets/MCB/Authoring/Ultirex/Ultirex V5.1 custom model.prefab", clothingPath = "Assets/Jacket_V2.0_Rex/FBX/Jacket_V1.fbx",
                clothingName = "Jacket_V1_Chest_Up", fullBody = true,
            },
            new Case
            {
                name = "hoodie", sourcePath = "Assets/my custom winterpaw orbit/default_MasculineCanine.v1.5.fbx",
                targetPath = "Assets/my custom winterpaw orbit/ulti paw v2.8.fbx", clothingPath = "Assets/Hoodie/Model/Hoodie.fbx", clothingName = "Hoodie",
                shapes = { "orbit muscles" },
            },
            Suit("suit-jacket", "FashionSuitJacket"),
            Suit("suit-pants", "FashionSuitPants"),
            Suit("suit-vest", "FashionSuitVest"),
            Suit("suit-tie", "FashionSuitTie"),
            Suit("suit-bowtie", "FashionSuitBowtie"),
        };

        private const string Fishing = "Assets/[P.0.E] Assets/[P.0.E] - FishingOutfit/Fbx/[P.0.E] - FishingOutfit - Rex.fbx";

        /// <summary>
        /// The three Orbiters custom bases as MCB sets them up (their default shapes on, the muscles at 100) wearing the
        /// FishingOutfit made for the Rexouium, put on by My Avatar: resized onto the Ultipaw and the Ultinova (made for
        /// another body: coverage), worn as made on the Ultirex (the Rexouium's custom base). The jacket over the shirt.
        /// </summary>
        private static IEnumerable<Case> CustomBase(string name, string sourcePath, string targetPath, bool madeForOriginal, Dictionary<string, float> defaults,
            params string[] shapes)
        {
            foreach (var piece in new[] { "Shirt", "Shorts", "Jacket" })
                yield return new Case
                {
                    name = "fishing-" + name + "-" + piece.ToLowerInvariant(), sourcePath = sourcePath, targetPath = targetPath, clothingPath = Fishing,
                    clothingName = piece, targetWeights = new Dictionary<string, float>(defaults), shapes = shapes.ToList(), placed = true, fullBody = true,
                    madeForOriginal = madeForOriginal, layers = piece == "Jacket" ? new List<string> { "Shirt" } : new List<string>(),
                };
        }

        private const string Canine = "Assets/my custom winterpaw orbit/default_MasculineCanine.v1.5.fbx", Ultipaw = "Assets/my custom winterpaw orbit/ulti paw v2.8.fbx";

        // The custom bases' default shapes as MCB sets them up (declared before the cases made from them).
        private static readonly Dictionary<string, float> UltipawDefaults = new Dictionary<string, float>
            { { "orbit muscles", 100 }, { "orbit face", 100 }, { "orbit paws", 100 }, { "jawline", 50 }, { "goatee", 50 } };
        private static readonly Dictionary<string, float> UltinovaDefaults = new Dictionary<string, float>
            { { "orbit muscles 9", 100 }, { "handsome", 100 }, { "round ears", 100 }, { "goatee", 100 }, { "beard", 100 }, { "hideCollar", 100 }, { "hide blush", 100 } };

        public static readonly Case[] CustomBaseCases = CustomBase("ultipaw", Canine, Ultipaw, false, UltipawDefaults, "orbit muscles")
            .Concat(CustomBase("ultinova", NovabeastPath, Ultinova, false, UltinovaDefaults, "orbit muscles 9", "bodybuilder"))
            .Concat(CustomBase("ultirex", "Assets/MCB/Authoring/Ultirex/Originals/RexouiumRig1.5_V264_FthrOptions.fbx",
                "Assets/MCB/Authoring/Ultirex/Ultirex V5.1 custom model.prefab", true,
                new Dictionary<string, float> { { "MuscleOrbit", 100 }, { "bodybuilder", 15 }, { "orbit canine", 100 }, { "jawline", 15 },
                    { "orbit ears wide", 33 }, { "orbit ears floof", 33 }, { "flooooooooof", 100 } },
                "MuscleOrbit", "bodybuilder"))
            .Concat(new[]
            {
                FashionOnUltipaw("Jacket", new List<string> { "FashionSuitVest" }, "orbit muscles", "orbit face", "jawline"),
                FashionOnUltipaw("Pants", new List<string>(), "orbit muscles", "orbit face", "orbit paws"),
                FashionOnUltipaw("Vest", new List<string>(), "orbit muscles", "orbit face", "jawline"),
                Legwear("ultipaw", Canine, Ultipaw, UltipawDefaults, "LatexPants", "orbit muscles", "orbit paws"),
                Legwear("ultipaw", Canine, Ultipaw, UltipawDefaults, "LatexThighHighs", "orbit muscles", "orbit paws"),
                Legwear("ultinova", NovabeastPath, Ultinova, UltinovaDefaults, "LatexPants", "orbit muscles 9", "bodybuilder"),
            })
            .ToArray();

        /// <summary>
        /// A FashionSuit piece (made for the Vulper) put on the Ultipaw by My Avatar as reported (2026-10-19): resized onto it
        /// (made for another body: coverage), following the shapes My Avatar's refit followed. The jacket over the vest.
        /// </summary>
        private static Case FashionOnUltipaw(string piece, List<string> layers, params string[] shapes) => new Case
        {
            name = "fashion-ultipaw-" + piece.ToLowerInvariant(), sourcePath = Canine, targetPath = Ultipaw, clothingPath = FashionSuit,
            clothingName = "FashionSuit" + piece, targetWeights = new Dictionary<string, float>(UltipawDefaults),
            shapes = shapes.ToList(), placed = true, fullBody = true, layers = layers,
        };

        private const string LatexSet = "Assets/Lamiho/RexiLatexClothes/FBX/LatexSet.fbx";

        /// <summary>
        /// Tight legwear made for the Rexouium (Lamiho's latex set, 3.5 mm off its legs and over its feet) put on by My Avatar
        /// like the FishingOutfit: resized onto the Ultipaw or the Ultinova (made for another body: coverage after the cloth fit).
        /// The pants (leggings) get coverage as My Avatar asks for it; the thigh highs, a name My Avatar does not take for
        /// clothing, as the window's "Placed by hand" asks. They must stay close to the legs and get no leg room over the feet.
        /// </summary>
        private static Case Legwear(string name, string sourcePath, string targetPath, Dictionary<string, float> defaults, string piece,
            params string[] shapes) => new Case
        {
            name = "lamiho-" + name + "-" + piece.Substring("Latex".Length).ToLowerInvariant(), sourcePath = sourcePath, targetPath = targetPath,
            clothingPath = LatexSet, clothingName = piece, targetWeights = new Dictionary<string, float>(defaults), shapes = shapes.ToList(),
            placed = true, fullBody = true, coverDifferentBaseBody = piece == "LatexThighHighs",
        };

        /// <summary>Every replayable case, in the order the regression suite runs them.</summary>
        public static IEnumerable<Case> AllCases => NovabeastCases.Concat(OutfitCases).Concat(new[] { Jockstrap, Onesie, FbxFixture }).Concat(CustomBaseCases);

        public static Case Find(string name) => name == FbxExpected.name ? FbxExpected : AllCases.FirstOrDefault(c => c.name == name);

        /// <summary>"queued", "done ..." or "failed ..." of the last <see cref="Queue"/>d run.</summary>
        public static string Status => SessionState.GetString(StatusKey, "");

        /// <summary>
        /// Runs <see cref="Run"/> from the next editor update a step at a time (the refit on ReFit's worker thread), so an
        /// MCP call returns at once and the editor stays responsive meanwhile; poll <see cref="Status"/>.
        /// </summary>
        /// <param name="settings">Optional "field=value;field=value" overrides of <see cref="ReFitSettings"/> for comparisons.</param>
        /// <param name="render">"none", "fit" (refit renders only) or "all" (also baselines and heatmaps).</param>
        public static void Queue(string caseName, string label, bool replaceArmature = true, string render = "all", string settings = null)
        {
            SessionState.SetString(StatusKey, "queued " + label);
            EditorRoutine.Start(RunRoutine(Find(caseName), label, replaceArmature, render, settings,
                    result => SessionState.SetString(StatusKey, "done " + label + "\n" + result.text)),
                e => SessionState.SetString(StatusKey, "failed " + label + "\n" + e));
        }

        /// <summary>Clipping and triangle quality of the refitted clothing in one pose (and shape).</summary>
        public struct Metrics
        {
            public int samples, inside1mm, inside3mm, reversed, stretched;
            /// <summary>The deepest sample the solid angle confirms inside the body: the nearest face alone errs across a fold.</summary>
            public float worstMm;
            public float edgeMax;
            /// <summary>Samples more than 3 mm inside the body's own skin, whatever tuft, feather or horn lies over them there.</summary>
            public int inSkin3mm;
            /// <summary>The area (cm2) of fabric standing more than 10 mm farther off the body than authored, where that was within 40 mm.</summary>
            public float looseCm2;
            /// <summary>At rest: vertices moved more than 5 mm unlike the clothing around them (see <see cref="Spikes"/>), and the worst.</summary>
            public int spikes;
            public float spikeMm;
            /// <summary>Clothing vertices more than 3 mm under the target body, however it was authored (see <see cref="Under"/>).</summary>
            public int under3mm;
            public float underWorstMm;
            /// <summary>What an onlooker sees wrong (<see cref="ReFitVisibleFlaws"/>), where measured.</summary>
            public ReFitVisibleFlaws.Result seen;
        }

        public sealed class Result
        {
            public readonly Dictionary<string, Metrics> metrics = new Dictionary<string, Metrics>();
            /// <summary>Clothing vertices whose skin weight on one bone differs from a neighbor's by more than 0.35.</summary>
            public int weightTears = -1;
            /// <summary>Share of the fitted clothing's leg weight on the leg of the other side than the vertex.</summary>
            public float oppositeLegShare = -1;
            /// <summary>The whole engine run (staging, geometry, bake), and each background phase as the report times it.</summary>
            public long engineMs;
            /// <summary>The refitted clothing in motion, or null when not checked.</summary>
            public ReFitMotionCheck.Result motion;
            public readonly List<(string phase, double ms)> phases = new List<(string, double)>();
            public string text;
        }

        /// <summary>The copies a run works on: source and target avatars, the clothing worn under the target.</summary>
        public sealed class Fixture : IDisposable
        {
            public readonly List<GameObject> roots = new List<GameObject>();
            public SkinnedMeshRenderer source, target, clothing;
            /// <summary>The <see cref="Case.layers"/> worn under the clothing, in order.</summary>
            public readonly List<SkinnedMeshRenderer> layers = new List<SkinnedMeshRenderer>();
            /// <summary>How My Avatar placed the clothing (<see cref="Case.placed"/>), or null.</summary>
            public string placement;
            /// <summary>The clothing as My Avatar put it on (<see cref="Case.placed"/>), or null.</summary>
            public Orbiters.Toolkit.VRChat.OrbitersAttachment attachment;
            public Case setup;
            public UnityEngine.SceneManagement.Scene scene;

            /// <summary>Null when a private asset of the case is missing.</summary>
            public static Fixture Create(Case setup)
            {
                if (!Available(setup, out _)) return null;
                var fixture = new Fixture { setup = setup, scene = EditorSceneManager.NewPreviewScene() };
                try
                {
                    fixture.source = ReFitShortsValidation.CopyModel(setup.sourcePath, setup.sourceBodyName, fixture.roots);
                    fixture.target = ReFitShortsValidation.CopyModel(setup.targetPath, setup.targetBodyName, fixture.roots);
                    fixture.clothing = ReFitShortsValidation.CopyModel(setup.clothingPath, setup.clothingName, fixture.roots);
                    if (setup.placed || setup.layers.Count > 0)
                    {
                        // The whole model, as My Avatar puts it on: its placement measures every piece's armature.
                        var model = AssetDatabase.LoadAssetAtPath<GameObject>(setup.clothingPath);
                        foreach (var piece in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        {
                            if (piece.name == fixture.clothing.name) continue;
                            var copy = CopyRenderer(model.transform, fixture.clothing.transform.root, piece);
                            if (setup.layers.Contains(piece.name)) fixture.layers.Add(copy);
                        }
                        fixture.layers.Sort((a, b) => setup.layers.IndexOf(a.name).CompareTo(setup.layers.IndexOf(b.name)));
                    }
                    foreach (var root in fixture.roots) UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, fixture.scene);
                    // Worn on the avatar it should fit, where its creator placed it (its own armature).
                    fixture.clothing.transform.root.SetParent(fixture.target.transform.root, true);
                    if (setup.placed)
                    {
                        // Resized and aligned to the avatar's armature, as My Avatar does with clothing made for another body.
                        var clothingRoot = fixture.ClothingRoot;
                        var attachment = fixture.attachment = clothingRoot.gameObject.AddComponent<Orbiters.Toolkit.VRChat.OrbitersAttachment>();
                        var measure = Orbiters.Toolkit.Editor.VRChat.Attachments.AttachmentFit.Fit(attachment, fixture.target.transform.root);
                        // Then, asked to refit it from the original base, My Avatar lines it up with the original's armature (the
                        // source copy lies where the original base's preview does: on the target's body).
                        var lineUp = Orbiters.Toolkit.Editor.VRChat.Attachments.AttachmentFit.Fit(attachment, fixture.source.transform.root);
                        string Text(Orbiters.Toolkit.Editor.VRChat.Attachments.AttachmentFit.Measure m) => m == null ? "left as it was"
                            : $"scaled to {m.Scale:F3} over {m.Segments} segments, moved {m.Offset * 100f:F1} % of the height, turned up to {m.PoseAngle:F0} degrees";
                        fixture.placement = $"placement: on the avatar {Text(measure)}; lined up with the original base {Text(lineUp)}";
                        foreach (var t in clothingRoot.GetComponentsInChildren<Transform>(true)) Undo.ClearUndo(t);
                        Undo.ClearUndo(attachment);
                    }
                    var mesh = fixture.target.sharedMesh;
                    foreach (var pair in setup.targetWeights)
                    {
                        int index = mesh.GetBlendShapeIndex(pair.Key);
                        if (index >= 0) fixture.target.SetBlendShapeWeight(index, pair.Value);
                    }
                    // Both bodies as the clothing is worn.
                    foreach (var body in new[] { fixture.source, fixture.target })
                        foreach (var pair in setup.wornShapes)
                        {
                            int index = body.sharedMesh.GetBlendShapeIndex(pair.Key);
                            if (index >= 0) body.SetBlendShapeWeight(index, pair.Value);
                        }
                    return fixture;
                }
                catch { fixture.Dispose(); throw; }
            }

            public Transform ClothingRoot => TopUnder(clothing.transform, target.transform.root);

            /// <summary>
            /// The wizard's request: source base given, default settings, the wizard's default tightness. A
            /// <see cref="Case.myAvatar"/> case asks as Orbiters Toolkit does for My Avatar (the armature kept, the Toolkit's
            /// default tightness). <paramref name="renderer"/>: another piece than the clothing (a layer).
            /// </summary>
            public ReFitRequest Request(bool replaceArmature, SkinnedMeshRenderer renderer = null)
            {
                bool toolkit = setup.myAvatar || setup.placed;
                if (toolkit) replaceArmature = false;
                var request = new ReFitRequest
                {
                    mode = setup.shapes.Count > 0 ? ReFitMode.MeshAndBlendshape : ReFitMode.MeshToMesh, assetRenderer = renderer ?? clothing,
                    sourceAvatar = (setup.sameBody ? target : source).transform.root.gameObject, targetAvatar = target.transform.root.gameObject,
                    sourceBodyRenderer = toolkit ? source : null, targetBodyRenderer = toolkit ? target : null,
                    targetBlendshapes = setup.shapes.Count > 0 ? new List<string>(setup.shapes) : null,
                    settings = new ReFitSettings { replaceArmature = replaceArmature, savePrefab = false,
                        prefixTransferredShapes = !toolkit, captureProjectionDebug = true, maxProjectionDebugGroups = 0,
                        coverDifferentBaseBody = setup.coverDifferentBaseBody ||
                                                 Orbiters.Toolkit.Editor.VRChat.Refit.ClothingCoverage.Eligible(attachment, renderer ?? clothing) },
                    wornBodyShapes = new Dictionary<string, float>(setup.wornShapes)
                };
                // As My Avatar tells it: resized from another body, not made for the original base.
                request.settings.madeForAnotherBody = request.settings.coverDifferentBaseBody && setup.placed && !setup.madeForOriginal &&
                                                      Orbiters.Toolkit.Editor.VRChat.Refit.ClothingCoverage.Resized(attachment);
                return request;
            }

            public void Dispose()
            {
                foreach (var root in roots) if (root != null) Object.DestroyImmediate(root);
                roots.Clear();
                if (scene.IsValid()) EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        /// <summary>
        /// Throws unless at least half of the clothing lies near the body's skin (within a twentieth of the body's height): beside
        /// its body it would touch nothing, and every measure of a flaw would read a perfect 0. How many body points its bounds
        /// hold does not tell: a jacket a metre away still holds an arm.
        /// </summary>
        internal static void RequireWorn(string name, Mesh body, Mesh clothing)
        {
            var skin = MeshSnapshot.BuildIndex(body.vertices, body.triangles);
            var fabric = clothing.vertices;
            float near = fabric.Count(p => skin.ClosestPoint(p, body.bounds.size.y / 20f).Found) / (float)fabric.Length;
            if (!(near >= .5f)) throw new InvalidOperationException($"{name}: body and clothing are not in the same place ({near:P0} of the clothing is near the body).");
        }

        public static Result Run(Case setup, string label, bool replaceArmature = true, string render = "all", string settings = null)
        {
            Result result = null;
            EditorRoutine.Drain(RunRoutine(setup, label, replaceArmature, render, settings, r => result = r));
            return result;
        }

        /// <summary><see cref="Run"/> as a coroutine for <see cref="EditorRoutine"/>: the refits compute on ReFit's worker thread.</summary>
        internal static IEnumerator RunRoutine(Case setup, string label, bool replaceArmature, string render, string settings, Action<Result> done)
        {
            if (setup == null) throw new ArgumentException("Unknown ReFit case.");
            var owned = new List<Object>();
            var lines = new List<string>();
            var result = new Result();
            Directory.CreateDirectory(Output);
            bool fits = render == "fit" || render == "all", all = render == "all";
            label = setup.name + "-" + label;
            using (var fixture = Fixture.Create(setup))
            {
                if (fixture == null) throw new InvalidOperationException("Missing private fixture assets of case " + setup.name + ".");
                try
                {
                    if (fixture.placement != null) lines.Add(fixture.placement);
                    var request = fixture.Request(replaceArmature);
                    Override(request.settings, settings);
                    // The pieces worn under it first, fitted the same way and worn fitted (as Orbiters Toolkit orders a batch).
                    foreach (var layer in fixture.layers)
                    {
                        var layerRequest = fixture.Request(replaceArmature, layer);
                        Override(layerRequest.settings, settings);
                        ReFitComputation layerComp = null;
                        yield return new ReFitEngine().RunCoroutine(layerRequest, null, c => layerComp = c);
                        if (!layerComp.success) throw new InvalidOperationException(layer.name + ": " + string.Join("\n", layerComp.report.messages));
                        owned.Add(layerComp.mesh);
                        if (layerComp.armatureReplaced) throw new InvalidOperationException("Layers are worn on their own armature: " + layer.name);
                        layer.sharedMesh = layerComp.mesh;
                        layer.gameObject.AddComponent<ReFitGeneratedAssetMetadata>().data = layerComp.generatedMetadata;
                        var layerWeights = Mirrored(layerComp, Weights(fixture.target), null);
                        for (int i = 0; i < layerComp.mesh.blendShapeCount; i++)
                            layer.SetBlendShapeWeight(i, layerWeights.TryGetValue(layerComp.mesh.GetBlendShapeName(i), out float w) ? w : 0f);
                        lines.Add($"layer {layer.name}: " + string.Join(" | ", layerComp.report.messages.Where(m => m.code.StartsWith("cloth-fit") ||
                            m.code.Contains("drape") || m.code.Contains("registration-used") || m.code.Contains("coverage")).Select(m => m.ToString())));
                        request.coverageLayers.Add(layer);
                    }
                    bool[] coveredSkin = null, unmatchedSkin = null;
                    ReFitClothFit.CoverageCaptured = debug => { coveredSkin = debug.covered; unmatchedSkin = debug.unmatched; };
                    Vector3[] registeredSkin = null; int[] registeredTriangles = null;
                    ReFitBodyRegistration.Captured = (registration, target) =>
                    {
                        registeredSkin = (Vector3[])registration.registered.Clone();
                        registeredTriangles = (int[])registration.source.triangles.Clone();
                        // How far the registration moved the source skin, by height band (feet, shins, thighs, torso).
                        var original = registration.source.worldVertices;
                        var bands = new[] { (0f, .15f, "feet"), (.15f, .5f, "shins"), (.5f, .95f, "thighs"), (.95f, 1.5f, "torso") };
                        var parts = new List<string>();
                        foreach (var (low, high, name) in bands)
                        {
                            var moves = Enumerable.Range(0, original.Length).Where(i => original[i].y >= low && original[i].y < high)
                                .Select(i => (registeredSkin[i] - original[i]).magnitude).OrderBy(d => d).ToList();
                            if (moves.Count > 0) parts.Add($"{name} p50={moves[moves.Count / 2] * 1000:F0}mm p90={moves[(int)(moves.Count * .9f)] * 1000:F0}mm");
                        }
                        lines.Add("registration moves: " + string.Join(", ", parts) + $"; lies within p50 {registration.medianGap * 1000:F1}mm p95 {registration.p95Gap * 1000:F1}mm");
                    };
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    ReFitComputation comp = null;
                    try { yield return new ReFitEngine().RunCoroutine(request, null, c => comp = c); }
                    finally { ReFitClothFit.CoverageCaptured = null; ReFitBodyRegistration.Captured = null; }
                    watch.Stop();
                    if (!comp.success) throw new InvalidOperationException(string.Join("\n", comp.report.messages));
                    owned.Add(comp.mesh);
                    result.engineMs = watch.ElapsedMilliseconds;
                    foreach (var message in comp.report.messages.Where(m => m.code == "phase-timing"))
                    {
                        int colon = message.text.LastIndexOf(':');
                        if (colon > 0 && double.TryParse(message.text.Substring(colon + 1).Replace("ms", "").Trim(), System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out double ms))
                            result.phases.Add((message.text.Substring(0, colon), ms));
                    }
                    lines.Add($"label={label}, replaceArmature={replaceArmature}, cover={request.settings.coverDifferentBaseBody}, settings={settings}, engineMs={watch.ElapsedMilliseconds}");
                    lines.AddRange(comp.report.messages.Where(m => m.severity != ReFitSeverity.Info || m.code.Contains("spread") ||
                        m.code.Contains("star") || m.code.Contains("weights") || m.code.Contains("enclosed") || m.code.Contains("drape") || m.code.StartsWith("cloth-fit") || m.code == "surface-coverage" ||
                        m.code.Contains("registration") || m.code.Contains("retarget") || m.code.Contains("armature-kept")).Select(m => m.ToString()));

                    var outputBones = OutputBones(comp, fixture);
                    lines.Add(Bindings(comp, fixture.clothing));
                    lines.Add("authored " + WeightSides(fixture.clothing.sharedMesh, fixture.clothing.bones, fixture.clothing, out _, out _));
                    lines.Add("fitted " + WeightSides(comp.mesh, outputBones, fixture.clothing, out result.weightTears, out result.oppositeLegShare));
                    lines.Add(BodyCorrespondence(fixture));
                    lines.Add("target " + Enclosed(fixture.target) + "; source " + Enclosed(fixture.source));
                    var shapeName = comp.secondaryShapeNames?.FirstOrDefault();
                    if (fits && coveredSkin != null)
                    {
                        // The target skin the fit keeps covered (green) and skin without a source counterpart (red), at rest.
                        var skin = Bake(fixture.target, fixture.target.sharedMesh, fixture.target.bones, setup.wornShapes); owned.Add(skin);
                        var colors = new Color[skin.vertexCount];
                        for (int i = 0; i < colors.Length; i++)
                            colors[i] = i < coveredSkin.Length && coveredSkin[i] ? new Color(.2f, .75f, .3f) : i < unmatchedSkin.Length && unmatchedSkin[i] ? new Color(.9f, .2f, .15f) : new Color(.45f, .4f, .38f);
                        var empty = new Mesh(); owned.Add(empty);
                        if (registeredSkin != null)
                        {
                            // The source body laid onto the target (blue) over the target body.
                            var laid = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 }; owned.Add(laid);
                            laid.vertices = registeredSkin; laid.triangles = registeredTriangles; laid.RecalculateNormals();
                            var bodyBounds = skin.bounds;
                            RenderViews(label + "-registration", skin, laid, false, bodyBounds.center, bodyBounds.extents.y * 1.05f, "front", "side", "back");
                        }
                        var bounds = fixture.clothing.bounds;
                        RenderViews(label + "-coverage", empty, Colored(skin, colors, owned), true, bounds.center, Mathf.Max(bounds.extents.y, bounds.extents.x * .9f) * 1.15f,
                            "front", "side", "back");
                    }

                    if (MotionCheck)
                    {
                        // The refit worn by the copy (its mesh on its new bones), posed.
                        var savedMesh = fixture.clothing.sharedMesh;
                        var savedBones = fixture.clothing.bones;
                        try
                        {
                            fixture.clothing.sharedMesh = comp.mesh;
                            fixture.clothing.bones = outputBones;
                            // Its blendshapes as the body's own are set (the refit shape on), by name: indices are the old mesh's.
                            var shapeWeights = Mirrored(comp, Weights(fixture.target), null);
                            for (int i = 0; i < comp.mesh.blendShapeCount; i++)
                                fixture.clothing.SetBlendShapeWeight(i, shapeWeights.TryGetValue(comp.mesh.GetBlendShapeName(i), out float w) ? w : 0f);
                            var motionWatch = System.Diagnostics.Stopwatch.StartNew();
                            result.motion = ReFitMotionCheck.Run(fixture.target.transform.root.gameObject, fixture.target, fixture.clothing);
                            lines.Add(result.motion + $" ({motionWatch.ElapsedMilliseconds} ms)");
                        }
                        catch (Exception e) { lines.Add("motion check failed: " + e.Message); }
                        finally
                        {
                            fixture.clothing.sharedMesh = savedMesh;
                            fixture.clothing.bones = savedBones;
                        }
                    }

                    var links = FollowAtRest(fixture);
                    foreach (string pose in new[] { "rest", "spread", "crouch", "bent" })
                    {
                        // Spread and crouched, clothing not put on by My Avatar turns with its own rig, as it was always measured.
                        bool follows = pose == "bent" || pose != "rest" && fixture.setup.placed;
                        yield return null;
                        var restore = Pose(pose, fixture);
                        try
                        {
                            var none = new Dictionary<string, float>();
                            var bodyWeights = Weights(fixture.target);
                            var body = Bake(fixture.target, fixture.target.sharedMesh, fixture.target.bones, bodyWeights); owned.Add(body);
                            var sourceBody = Bake(fixture.source, fixture.source.sharedMesh, fixture.source.bones, setup.wornShapes); owned.Add(sourceBody);
                            var original = Bake(fixture.clothing, fixture.clothing.sharedMesh, fixture.clothing.bones, none); owned.Add(original);
                            if (pose == "rest") RequireWorn(setup.name + " as made", sourceBody, original);
                            // The clothing as made turns with its own rig, over the body it was made for; refitted, it follows the avatar.
                            if (follows) foreach (var link in links) link.Apply();
                            var fitted = Bake(fixture.clothing, comp.mesh, outputBones, Mirrored(comp, bodyWeights, null)); owned.Add(fitted);
                            if (pose == "rest") RequireWorn(setup.name + " refitted", body, fitted);
                            var metrics = Measure(sourceBody, original, body, fitted, out string text);
                            metrics.under3mm = Under(body, fitted, out metrics.underWorstMm);
                            text += $"; under the body>3mm={metrics.under3mm} (worst {metrics.underWorstMm:F1}mm)";
                            // At rest the clothing moves only by the refit; posed, its own and the transferred skinning differ too.
                            if (pose == "rest")
                            {
                                metrics.seen = ReFitVisibleFlaws.Measure(sourceBody, original, body, fitted, setup.placed);
                                lines.Add("rest " + metrics.seen);
                                if (render != "none") ReFitVisibleFlaws.Draw(Output + label + "-flaws.png", metrics.seen, sourceBody, original, body, fitted);
                                metrics.spikes = Spikes(original, fitted, SpikeThreshold, out metrics.spikeMm, out string spikeText);
                                lines.Add(Clusters(sourceBody, original, body, fitted));
                                lines.Add("authored " + Exposed(sourceBody, original));
                                lines.Add("refit " + Exposed(body, fitted));
                                lines.Add($"{pose} spikes: {spikeText}");
                                lines.Add($"{pose} " + ReFitEaseProbe.Measure(sourceBody, original, body, fitted, fixture.target));
                            }
                            result.metrics[pose] = metrics;
                            lines.Add($"{pose} refit: {text}");
                            if (pose != "rest")
                            {
                                Measure(sourceBody, original, sourceBody, original, out string authored);
                                Measure(sourceBody, original, body, original, out string unfitted);
                                lines.Add($"{pose} authored on source: {authored}");
                                lines.Add($"{pose} unfitted on target: {unfitted}");
                            }
                            else
                            {
                                Measure(sourceBody, original, body, original, out string unfitted);
                                lines.Add($"rest unfitted on target: {unfitted}");
                            }
                            if (all)
                            {
                                Render(label + "-authored-" + pose, sourceBody, original, fixture, setup);
                                Render(label + "-unfitted-" + pose, body, original, fixture, setup);
                            }
                            if (fits) Render(label + "-refit-" + pose, body, fitted, fixture, setup);
                            if (pose == "rest" && setup.targetWeights.Count > 0)
                            {
                                // Without the shapes the clothing follows (the muscles): the fit itself, on the body as it shows otherwise.
                                var bareWeights = setup.targetWeights.Where(p => !setup.shapes.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value);
                                foreach (var pair in setup.wornShapes) bareWeights[pair.Key] = pair.Value;
                                var bareBody = Bake(fixture.target, fixture.target.sharedMesh, fixture.target.bones, bareWeights); owned.Add(bareBody);
                                var bare = Bake(fixture.clothing, comp.mesh, outputBones, Mirrored(comp, bareWeights, null)); owned.Add(bare);
                                var bareMetrics = Measure(sourceBody, original, bareBody, bare, out string bareText);
                                bareMetrics.under3mm = Under(bareBody, bare, out bareMetrics.underWorstMm);
                                bareMetrics.seen = ReFitVisibleFlaws.Measure(sourceBody, original, bareBody, bare, setup.placed);
                                lines.Add("rest without the followed shapes " + bareMetrics.seen);
                                if (render != "none") ReFitVisibleFlaws.Draw(Output + label + "-flaws-bare.png", bareMetrics.seen, sourceBody, original, bareBody, bare);
                                result.metrics["rest-bare"] = bareMetrics;
                                lines.Add($"rest without the followed shapes: {bareText}; under the body>3mm={bareMetrics.under3mm} (worst {bareMetrics.underWorstMm:F1}mm)");
                                if (fits) Render(label + "-bare-rest", bareBody, bare, fixture, setup);
                            }
                            if (pose == "rest" && fixture.layers.Count > 0)
                            {
                                // The outfit together: the pieces under it as fitted, each over the body and under this one.
                                var parts = new List<CombineInstance> { new CombineInstance { mesh = fitted, transform = Matrix4x4.identity } };
                                foreach (var layer in fixture.layers)
                                {
                                    var worn = Bake(layer, layer.sharedMesh, layer.bones, Weights(layer)); owned.Add(worn);
                                    lines.Add($"layer {layer.name} under the body>3mm={Under(body, worn, out float layerWorst)} (worst {layerWorst:F1}mm); " +
                                              $"{fixture.clothing.name} under {layer.name}>3mm={Under(worn, fitted, out float overWorst)} (worst {overWorst:F1}mm)");
                                    parts.Add(new CombineInstance { mesh = worn, transform = Matrix4x4.identity });
                                }
                                var outfit = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 }; owned.Add(outfit);
                                outfit.CombineMeshes(parts.ToArray(), true, false);
                                if (fits) Render(label + "-outfit-rest", body, outfit, fixture, setup);
                            }
                            if (pose == "rest")
                            {
                                Dump(label, fixture, comp, original, fitted);
                                if (ExportFit) ExportSkinned(label, fixture, comp, outputBones, fitted);
                                if (all)
                                {
                                    Render(label + "-heat-displacement", body, Colored(fitted, Displacement(original, fitted, .03f), owned), fixture, setup, true);
                                    Render(label + "-heat-authored-weights", sourceBody, Colored(original, WeightColors(fixture.clothing.sharedMesh, fixture.clothing.bones, fixture.target.transform.root), owned), fixture, setup, true);
                                    if (comp.armatureReplaced)
                                        Render(label + "-heat-fitted-weights", body, Colored(fitted, WeightColors(comp.mesh, outputBones, fixture.target.transform.root), owned), fixture, setup, true);
                                }
                            }
                            if (shapeName != null && (pose == "rest" || pose == "crouch") && setup.shapes.Any(n => !bodyWeights.ContainsKey(n)))
                            {
                                var shapedWeights = Weights(fixture.target);
                                foreach (var shape in setup.shapes) shapedWeights[shape] = 100;
                                var shapedBody = Bake(fixture.target, fixture.target.sharedMesh, fixture.target.bones, shapedWeights); owned.Add(shapedBody);
                                var shaped = Bake(fixture.clothing, comp.mesh, outputBones, Mirrored(comp, shapedWeights, null)); owned.Add(shaped);
                                var shapedMetrics = Measure(sourceBody, original, shapedBody, shaped, out string shapedText);
                                shapedMetrics.under3mm = Under(shapedBody, shaped, out shapedMetrics.underWorstMm);
                                shapedText += $"; under the body>3mm={shapedMetrics.under3mm} (worst {shapedMetrics.underWorstMm:F1}mm)";
                                if (pose == "rest")
                                {
                                    shapedMetrics.seen = ReFitVisibleFlaws.Measure(sourceBody, original, shapedBody, shaped, setup.placed);
                                    lines.Add("rest shaped " + shapedMetrics.seen);
                                    if (render != "none") ReFitVisibleFlaws.Draw(Output + label + "-flaws-shape.png", shapedMetrics.seen, sourceBody, original, shapedBody, shaped);
                                }
                                result.metrics[pose + "-shape"] = shapedMetrics;
                                lines.Add($"{pose} {string.Join("+", setup.shapes)}: {shapedText}");
                                var fittedRest = Bake(fixture.clothing, comp.mesh, outputBones, Mirrored(comp, bodyWeights, null)); owned.Add(fittedRest);
                                lines.Add($"{pose} {string.Join("+", setup.shapes)} lag: " + ShapeLag(body, shapedBody, fittedRest, shaped));
                                if (fits) Render(label + "-shape-" + pose, shapedBody, shaped, fixture, setup);
                            }
                        }
                        finally
                        {
                            foreach (var pair in restore) pair.Key.localRotation = pair.Value;
                            if (pose != "rest") foreach (var link in links) link.Apply();
                        }
                    }
                }
                finally { foreach (var o in owned) if (o != null) Object.DestroyImmediate(o); }
            }
            result.text = string.Join("\n", lines);
            File.WriteAllLines(Output + label + ".txt", lines);
            done?.Invoke(result);
        }

        /// <summary>
        /// Why the cloth fit of a case leaves target skin in a box uncovered: per vertex, covered, without a source counterpart,
        /// or with an uncovered counterpart, and for those what lies along the counterpart's normal on the authored clothing
        /// (straight out and straight in, any facing): distance and the fabric's facing.
        /// </summary>
        public static string ProbeClothCoverage(string caseName, Vector3 min, Vector3 max)
        {
            var setup = Find(caseName);
            using (var fixture = Fixture.Create(setup))
            {
                var request = fixture.Request(true);
                ReFitClothFit.CoverageDebug debug = null;
                ReFitClothFit.CoverageCaptured = d => debug = d;
                try { new ReFitEngine().Run(request); }
                finally { ReFitClothFit.CoverageCaptured = null; }
                if (debug == null) return "no cloth fit";
                var index = MeshSnapshot.BuildIndex(debug.authored);
                var bounds = new Bounds(); bounds.SetMinMax(min, max);
                int inside = 0, covered = 0, unmatched = 0, open = 0, outHit = 0, inHit = 0, neither = 0;
                var samples = new List<string>();
                for (int t = 0; t < debug.target.worldVertices.Length; t++)
                {
                    if (!bounds.Contains(debug.target.worldVertices[t])) continue;
                    inside++;
                    if (debug.covered[t]) { covered++; continue; }
                    if (debug.unmatched[t]) { unmatched++; continue; }
                    open++;
                    var sp = debug.counterpartPoint[t]; var sn = debug.counterpartNormal[t];
                    var outward = index.Raycast(sp + sn * .0005f, sn, .1f);
                    var inward = index.Raycast(sp - sn * .0005f, -sn, .1f);
                    if (outward.Found) outHit++; else if (inward.Found) inHit++; else neither++;
                    if (samples.Count < 12 && t % 7 == 0)
                        samples.Add($"t{t} at={debug.target.worldVertices[t]:F3} src={sp:F3} n={sn:F2} out=" +
                                    (outward.Found ? $"{outward.Distance * 1000:F0}mm facing {Vector3.Dot(debug.authored.FaceNormal(outward.TriangleOrNone), sn):F2}" : "-") +
                                    " in=" + (inward.Found ? $"{inward.Distance * 1000:F0}mm facing {Vector3.Dot(debug.authored.FaceNormal(inward.TriangleOrNone), sn):F2}" : "-"));
                }
                return $"in box {inside}: covered {covered}, unmatched {unmatched}, uncovered {open} (fabric out along the counterpart's normal {outHit}, " +
                       $"only in {inHit}, neither {neither})\n" + string.Join("\n", samples);
            }
        }

        /// <summary>When set, a run also writes the refitted clothing at rest (skinned, world space) to <see cref="Output"/> as JSON.</summary>
        public static bool ExportFit;

        /// <summary>When set, a run also checks the refitted clothing in motion (<see cref="ReFitMotionCheck"/>).</summary>
        public static bool MotionCheck = true;

        /// <summary>
        /// The refitted clothing as plain JSON for an external FBX writer: baked world vertices at rest, UVs, submeshes with
        /// material names, the used bones (world pose and parent, ancestors up to the avatar root included) and skin weights.
        /// </summary>
        private static void ExportSkinned(string label, Fixture fixture, ReFitComputation comp, Transform[] bones, Mesh fitted)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string F(float v) => v.ToString("R", inv);
            var list = new List<Transform>();
            var index = new Dictionary<Transform, int>();
            void Add(Transform t)
            {
                if (t == null || index.ContainsKey(t)) return;
                var parent = t.parent;
                bool inRig = parent != null && parent != fixture.target.transform.root && parent != fixture.roots[0].transform;
                if (inRig && parent != null) Add(parent);
                index[t] = list.Count; list.Add(t);
            }
            foreach (var b in bones) Add(b);
            var weights = comp.mesh.boneWeights;
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"name\":\"").Append(label).Append("\",\"bones\":[");
            for (int i = 0; i < list.Count; i++)
            {
                var t = list[i];
                int parent = t.parent != null && index.TryGetValue(t.parent, out int pi) ? pi : -1;
                var p = t.position; var r = t.rotation;
                sb.Append(i > 0 ? "," : "").Append("{\"n\":\"").Append(t.name).Append("\",\"p\":").Append(parent)
                  .Append(",\"t\":[").Append(F(p.x)).Append(',').Append(F(p.y)).Append(',').Append(F(p.z))
                  .Append("],\"r\":[").Append(F(r.x)).Append(',').Append(F(r.y)).Append(',').Append(F(r.z)).Append(',').Append(F(r.w)).Append("]}");
            }
            sb.Append("],\"v\":[");
            var v = fitted.vertices;
            for (int i = 0; i < v.Length; i++) sb.Append(i > 0 ? "," : "").Append(F(v[i].x)).Append(',').Append(F(v[i].y)).Append(',').Append(F(v[i].z));
            sb.Append("],\"uv\":[");
            var uv = fitted.uv;
            for (int i = 0; i < uv.Length; i++) sb.Append(i > 0 ? "," : "").Append(F(uv[i].x)).Append(',').Append(F(uv[i].y));
            sb.Append("],\"sub\":[");
            var materials = fixture.clothing.sharedMaterials;
            for (int s = 0; s < fitted.subMeshCount; s++)
            {
                sb.Append(s > 0 ? "," : "").Append("{\"mat\":\"").Append(s < materials.Length && materials[s] != null ? materials[s].name : "mat" + s).Append("\",\"tris\":[")
                  .Append(string.Join(",", fitted.GetTriangles(s))).Append("]}");
            }
            sb.Append("],\"w\":[");
            for (int i = 0; i < weights.Length; i++)
            {
                var w = weights[i];
                var parts = new List<string>();
                void Part(int bi, float bw) { if (bw > 0f && bi >= 0 && bi < bones.Length && bones[bi] != null) parts.Add("[" + index[bones[bi]] + "," + F(bw) + "]"); }
                Part(w.boneIndex0, w.weight0); Part(w.boneIndex1, w.weight1); Part(w.boneIndex2, w.weight2); Part(w.boneIndex3, w.weight3);
                sb.Append(i > 0 ? "," : "").Append('[').Append(string.Join(",", parts)).Append(']');
            }
            sb.Append("]}");
            File.WriteAllText(Output + label + "-skinned.json", sb.ToString());
        }

        /// <summary>
        /// Clothing vertices more than 1 mm under the target body, in connected clusters (largest first): size, worst depth,
        /// centre, and how many of them were already under the authored body (authored clipping kept by the fit).
        /// </summary>
        internal static string Clusters(Mesh authoredBody, Mesh authored, Mesh body, Mesh clothing)
        {
            var a = new MeshSnapshot { worldVertices = authoredBody.vertices, triangles = authoredBody.triangles };
            var b = new MeshSnapshot { worldVertices = body.vertices, triangles = body.triangles };
            var ia = MeshSnapshot.BuildIndex(a); var ib = MeshSnapshot.BuildIndex(b);
            var p = authored.vertices; var q = clothing.vertices; var tris = clothing.triangles;
            var depth = new float[q.Length]; var before = new float[q.Length];
            for (int i = 0; i < q.Length; i++)
            {
                var hb = ib.ClosestPoint(q[i], .1f); var ha = ia.ClosestPoint(p[i], .1f);
                depth[i] = hb.Found ? -Vector3.Dot(q[i] - hb.Position, b.FaceNormal(hb.TriangleOrNone)) : 0;
                before[i] = ha.Found ? -Vector3.Dot(p[i] - ha.Position, a.FaceNormal(ha.TriangleOrNone)) : 0;
            }
            var key = new Dictionary<Vector3Int, int>(); var weld = new int[q.Length];
            for (int i = 0; i < q.Length; i++) { var k = Vector3Int.RoundToInt(p[i] * 100000f); if (!key.TryGetValue(k, out int w)) key[k] = w = i; weld[i] = w; }
            var parent = Enumerable.Range(0, q.Length).ToArray();
            int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
            for (int i = 0; i < q.Length; i++) if (depth[i] > .001f) parent[Find(i)] = Find(weld[i]);
            for (int t = 0; t < tris.Length; t += 3)
                for (int e = 0; e < 3; e++)
                {
                    int u = tris[t + e], v = tris[t + (e + 1) % 3];
                    if (depth[u] > .001f && depth[v] > .001f) parent[Find(u)] = Find(v);
                }
            var clusters = Enumerable.Range(0, q.Length).Where(i => depth[i] > .001f).GroupBy(Find).OrderByDescending(g => g.Count()).Take(12);
            return "clusters under target body: " + string.Join("; ", clusters.Select(g =>
            {
                var c = g.Aggregate(Vector3.zero, (s, i) => s + q[i]) / g.Count();
                return $"n={g.Count()} worst={g.Max(i => depth[i]) * 1000:F0}mm at={c:F3} authoredUnder={g.Count(i => before[i] > .001f)} authoredWorst={g.Max(i => before[i]) * 1000:F0}mm";
            }));
        }

        /// <summary>Skin enclosed in another part of the body at rest, body shapes at zero: count and bounds per submesh.</summary>
        internal static string Enclosed(SkinnedMeshRenderer body)
        {
            var mesh = body.sharedMesh;
            var snapshot = MeshSnapshot.Capture(body, false, Enumerable.Range(0, mesh.blendShapeCount).ToDictionary(i => i, i => 0f), null);
            int count = snapshot.HideEnclosedSkin();
            var parts = new List<string>();
            int offset = 0;
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                int n = mesh.GetSubMesh(s).indexCount / 3, hidden = 0;
                var bounds = new Bounds(); bool any = false;
                for (int t = offset; t < offset + n; t++)
                    if (snapshot.hiddenTriangles != null && snapshot.hiddenTriangles[t])
                    {
                        hidden++;
                        var c = snapshot.BaryPoint(t, Vector3.one / 3f);
                        if (!any) { bounds = new Bounds(c, Vector3.zero); any = true; } else bounds.Encapsulate(c);
                    }
                if (hidden > 0) parts.Add($"sub{s}={hidden}/{n} [{bounds.min:F2}..{bounds.max:F2}]");
                offset += n;
            }
            return $"enclosed skin: {count} triangles " + string.Join(" ", parts);
        }

        /// <summary>
        /// Skin seen in front of the refitted clothing at rest along view rays (direction <paramref name="view"/>) through a
        /// grid between <paramref name="min"/> and <paramref name="max"/>: the body vertex seen and the clothing groups behind it.
        /// </summary>
        public static string Probe(Case setup, Vector3 min, Vector3 max, Vector3 view, float step = .005f)
        {
            var owned = new List<Object>();
            var lines = new List<string>();
            using (var fixture = Fixture.Create(setup))
                try
                {
                    var comp = new ReFitEngine().Run(fixture.Request(true)); owned.Add(comp.mesh);
                    var bodyWeights = Weights(fixture.target);
                    var body = Bake(fixture.target, fixture.target.sharedMesh, fixture.target.bones, bodyWeights); owned.Add(body);
                    var fitted = Bake(fixture.clothing, comp.mesh, OutputBones(comp, fixture), Mirrored(comp, bodyWeights, null)); owned.Add(fitted);
                    var b = new MeshSnapshot { worldVertices = body.vertices, triangles = body.triangles };
                    var c = new MeshSnapshot { worldVertices = fitted.vertices, triangles = fitted.triangles };
                    var ib = MeshSnapshot.BuildIndex(b); var ic = MeshSnapshot.BuildIndex(c);
                    var groups = MeshSnapshot.Capture(fixture.clothing, true, null, null).groupOfVertex;
                    var seen = new HashSet<int>();
                    var axis = Mathf.Abs(view.x) > .5f ? 0 : Mathf.Abs(view.y) > .5f ? 1 : 2;
                    for (float u = min[(axis + 1) % 3]; u <= max[(axis + 1) % 3]; u += step)
                        for (float w = min[(axis + 2) % 3]; w <= max[(axis + 2) % 3]; w += step)
                        {
                            var origin = Vector3.zero; origin[(axis + 1) % 3] = u; origin[(axis + 2) % 3] = w; origin[axis] = view[axis] > 0 ? -3 : 3;
                            var hb = ib.Raycast(origin, view, 6); var hc = ic.Raycast(origin, view, 6);
                            if (!hb.Found || (hc.Found && hc.Distance <= hb.Distance)) continue;
                            int t3 = hb.TriangleOrNone * 3;
                            int vertex = b.triangles[t3 + (hb.Bary.x >= hb.Bary.y && hb.Bary.x >= hb.Bary.z ? 0 : hb.Bary.y >= hb.Bary.z ? 1 : 2)];
                            if (!seen.Add(vertex) || lines.Count > 40) continue;
                            string cloth = "none";
                            if (hc.Found)
                            {
                                int c3 = hc.TriangleOrNone * 3;
                                cloth = $"behind {(hc.Distance - hb.Distance) * 1000:F0}mm groups " +
                                        string.Join(",", Enumerable.Range(0, 3).Select(k => groups[c.triangles[c3 + k]]));
                            }
                            lines.Add($"skin v{vertex} at {hb.Position:F3} n={body.normals[vertex]:F2} | {cloth}");
                        }
                }
                finally { foreach (var o in owned) if (o != null) Object.DestroyImmediate(o); }
            return string.Join("\n", lines);
        }

        /// <summary>The body of a model at rest, body shapes at zero, its enclosed skin in red: front, side and back renders.</summary>
        /// <param name="vertexMask">Instead of the enclosed skin, the triangles touching these vertices in red.</param>
        public static void RenderEnclosed(string modelPath, string label, bool[] vertexMask = null)
        {
            var go = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(modelPath));
            go.hideFlags = HideFlags.HideAndDontSave;
            var owned = new List<Object>();
            try
            {
                var renderer = go.GetComponentsInChildren<SkinnedMeshRenderer>(true).First(r => r.name == "Body");
                var baked = Bake(renderer, renderer.sharedMesh, renderer.bones, new Dictionary<string, float>()); owned.Add(baked);
                var snapshot = new MeshSnapshot { worldVertices = baked.vertices, triangles = baked.triangles };
                snapshot.HideEnclosedSkin();
                // Lit skin, hidden triangles in flat red: red seen from outside is skin wrongly taken as enclosed.
                var all = baked.triangles;
                var hidden = vertexMask != null
                    ? Enumerable.Range(0, all.Length / 3).Select(t => vertexMask[all[t * 3]] || vertexMask[all[t * 3 + 1]] || vertexMask[all[t * 3 + 2]]).ToArray()
                    : snapshot.hiddenTriangles ?? new bool[all.Length / 3];
                var visible = Object.Instantiate(baked); owned.Add(visible);
                visible.subMeshCount = 1; visible.SetTriangles(Enumerable.Range(0, all.Length).Where(i => !hidden[i / 3]).Select(i => all[i]).ToArray(), 0);
                var enclosed = Object.Instantiate(baked); owned.Add(enclosed);
                enclosed.subMeshCount = 1; enclosed.SetTriangles(Enumerable.Range(0, all.Length).Where(i => hidden[i / 3]).Select(i => all[i]).ToArray(), 0);
                enclosed.colors = Enumerable.Repeat(new Color(.95f, .15f, .1f), baked.vertexCount).ToArray();
                var bounds = baked.bounds;
                RenderViews(label, visible, enclosed, true, bounds.center, bounds.extents.y * 1.05f, "front", "side", "back");
                RenderViews(label + "-chest", visible, enclosed, true, new Vector3(0, 1.36f, 0), .22f, "front", "side", "back");
                RenderViews(label + "-hips", visible, enclosed, true, new Vector3(0, .85f, 0), .4f, "front", "side", "back");
            }
            finally { foreach (var o in owned) Object.DestroyImmediate(o); Object.DestroyImmediate(go); }
        }

        /// <summary>
        /// Skin showing through the clothing: body vertices with clothing facing the same way straight beneath them (within
        /// 15 cm), in connected clusters (largest first) with the deepest. Openings the body passes through (neck, cuffs) and
        /// skin authored outside the clothing (fluff) count on the authored body too.
        /// </summary>
        internal static string Exposed(Mesh body, Mesh clothing)
        {
            var cloth = new MeshSnapshot { worldVertices = clothing.vertices, triangles = clothing.triangles };
            var index = MeshSnapshot.BuildIndex(cloth);
            var v = body.vertices; var n = body.normals; var tris = body.triangles;
            var depth = new float[v.Length];
            System.Threading.Tasks.Parallel.For(0, v.Length, i =>
            {
                var normal = n[i];
                var hit = index.Raycast(v[i] - normal * .0005f, -normal, .15f, true, TriangleRule.All.Facing(cloth.KnownFaceNormals(), normal, .35f));
                if (hit.Found) depth[i] = hit.Distance;
            });
            var key = new Dictionary<Vector3Int, int>(); var parent = Enumerable.Range(0, v.Length).ToArray();
            int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
            for (int i = 0; i < v.Length; i++) { var k = Vector3Int.RoundToInt(v[i] * 100000f); if (!key.TryGetValue(k, out int w)) key[k] = i; else if (depth[i] > 0 && depth[w] > 0) parent[Find(i)] = Find(w); }
            for (int t = 0; t < tris.Length; t += 3)
                for (int e = 0; e < 3; e++)
                {
                    int a = tris[t + e], b = tris[t + (e + 1) % 3];
                    if (depth[a] > 0 && depth[b] > 0) parent[Find(a)] = Find(b);
                }
            var exposed = Enumerable.Range(0, v.Length).Where(i => depth[i] > .001f).ToList();
            var clusters = exposed.GroupBy(Find).OrderByDescending(g => g.Count()).Take(10);
            return $"exposed skin: vertices={exposed.Count}, over5mm={exposed.Count(i => depth[i] > .005f)}; " + string.Join("; ", clusters.Select(g =>
                $"n={g.Count()} deepest={g.Max(i => depth[i]) * 1000:F0}mm at={g.Aggregate(Vector3.zero, (s, i) => s + v[i]) / g.Count():F3}"));
        }

        /// <summary>
        /// Clothing vertices more than 3 mm under <paramref name="surface"/> (the body, or a piece worn under the clothing), by
        /// the nearest face within 5 cm, whether or not they were under the body they were made on: clothing made for another
        /// body shows its clipping here and not in <see cref="Measure"/>.
        /// </summary>
        internal static int Under(Mesh surface, Mesh clothing, out float worstMm)
        {
            var b = new MeshSnapshot { worldVertices = surface.vertices, triangles = surface.triangles };
            b.CacheFaceNormals();
            var index = MeshSnapshot.BuildIndex(b);
            var q = clothing.vertices;
            var depth = new float[q.Length];
            System.Threading.Tasks.Parallel.For(0, q.Length, i =>
            {
                var hit = index.ClosestPoint(q[i], .05f);
                if (hit.Found) depth[i] = -Vector3.Dot(q[i] - hit.Position, b.FaceNormal(hit.TriangleOrNone));
            });
            worstMm = Mathf.Max(0f, depth.Length > 0 ? depth.Max() * 1000f : 0f);
            return depth.Count(d => d > .003f);
        }

        /// <summary>How far a vertex may move unlike the clothing around it before it counts as a spike (metres).</summary>
        internal const float SpikeThreshold = 0.005f;

        /// <summary>
        /// Vertices whose move from <paramref name="original"/> to <paramref name="fitted"/> differs from the mean move of
        /// their neighbours by more than <paramref name="threshold"/>: single vertices pulled out of the surface (spikes, tents),
        /// which clipping counts miss. Coincident vertices (UV and normal seams) are welded first.
        /// </summary>
        internal static int Spikes(Mesh original, Mesh fitted, float threshold, out float worstMm, out string text)
        {
            var before = original.vertices;
            var after = fitted.vertices;
            var triangles = fitted.triangles;
            var weld = new int[before.Length];
            var first = new Dictionary<Vector3Int, int>();
            for (int i = 0; i < before.Length; i++)
            {
                var key = Vector3Int.RoundToInt(before[i] * 100000f);
                if (!first.TryGetValue(key, out int w)) first[key] = w = i;
                weld[i] = w;
            }
            var neighbours = new HashSet<int>[before.Length];
            for (int t = 0; t + 2 < triangles.Length; t += 3)
                for (int e = 0; e < 3; e++)
                {
                    int a = weld[triangles[t + e]], b = weld[triangles[t + (e + 1) % 3]];
                    if (a == b) continue;
                    (neighbours[a] ??= new HashSet<int>()).Add(b);
                    (neighbours[b] ??= new HashSet<int>()).Add(a);
                }
            int count = 0;
            float worst = 0f;
            var worstAt = Vector3.zero;
            for (int i = 0; i < before.Length; i++)
            {
                if (weld[i] != i || neighbours[i] == null) continue;
                var mean = Vector3.zero;
                foreach (int n in neighbours[i]) mean += after[n] - before[n];
                mean /= neighbours[i].Count;
                float deviation = (after[i] - before[i] - mean).magnitude;
                if (deviation > threshold) count++;
                if (deviation > worst) { worst = deviation; worstAt = after[i]; }
            }
            worstMm = worst * 1000f;
            text = $"over{threshold * 1000f:0}mm={count}, worst={worstMm:F1}mm@({worstAt.x:F3}, {worstAt.y:F3}, {worstAt.z:F3})";
            return count;
        }

        /// <summary>The refit shape at 100 and each transferred shape at the weight of the body shape it follows.</summary>
        private static Dictionary<string, float> Mirrored(ReFitComputation comp, Dictionary<string, float> bodyWeights, string unused)
        {
            var weights = new Dictionary<string, float> { { comp.primaryShapeName ?? "refit", 100 } };
            if (comp.secondaryShapeNames != null)
                for (int i = 0; i < comp.secondaryShapeNames.Length; i++)
                    if (bodyWeights.TryGetValue(comp.secondarySourceShapeNames[i], out float weight)) weights[comp.secondaryShapeNames[i]] = weight;
            return weights;
        }

        private static Dictionary<string, float> Weights(SkinnedMeshRenderer renderer)
        {
            var weights = new Dictionary<string, float>();
            var mesh = renderer.sharedMesh;
            for (int i = 0; i < mesh.blendShapeCount; i++)
                if (renderer.GetBlendShapeWeight(i) != 0) weights[mesh.GetBlendShapeName(i)] = renderer.GetBlendShapeWeight(i);
            return weights;
        }

        /// <summary>Applies "field=value;field=value" to public <see cref="ReFitSettings"/> fields (bool, int, float).</summary>
        internal static void Override(ReFitSettings settings, string spec)
        {
            if (string.IsNullOrEmpty(spec)) return;
            foreach (var pair in spec.Split(';').Where(p => p.Contains("=")))
            {
                var parts = pair.Split('=');
                var field = typeof(ReFitSettings).GetField(parts[0].Trim());
                if (field == null) throw new ArgumentException("Unknown ReFit setting " + parts[0]);
                field.SetValue(settings, Convert.ChangeType(parts[1].Trim(), field.FieldType, System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        private static Transform TopUnder(Transform t, Transform root)
        {
            while (t.parent != null && t.parent != root) t = t.parent;
            return t;
        }

        // Another renderer of a model copied by ReFitShortsValidation.CopyModel: at the same place, on the copy's bones.
        private static SkinnedMeshRenderer CopyRenderer(Transform model, Transform copy, SkinnedMeshRenderer source)
        {
            Transform Map(Transform t) => t == null ? null : ReFitUtility.ResolvePath(copy, ReFitUtility.IndexPath(t, model));
            var renderer = Map(source.transform).gameObject.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = source.sharedMesh;
            renderer.bones = source.bones.Select(Map).ToArray();
            renderer.rootBone = Map(source.rootBone);
            return renderer;
        }

        /// <summary>The bones the result is skinned to, resolved on the copies.</summary>
        internal static Transform[] OutputBones(ReFitComputation comp, Fixture fixture)
        {
            if (!comp.armatureReplaced) return fixture.clothing.bones;
            var avatar = fixture.target.transform.root;
            var own = comp.bones.Select(b => b == null ? null : ReFitUtility.ResolvePath(b.origin == ReFitBoneOrigin.Target ? avatar
                : b.origin == ReFitBoneOrigin.Asset ? fixture.ClothingRoot : fixture.source.transform.root, b.path)).ToArray();
            var made = new Transform[own.Length];
            return own.Select((bone, i) => bone == null || comp.bones[i].origin == ReFitBoneOrigin.Target ? bone : Kept(i)).ToArray();

            // Bones only the clothing has hang on the avatar's, where the fit put them.
            Transform Kept(int i)
            {
                if (made[i] != null) return made[i];
                var kept = made[i] = new GameObject(own[i].name).transform;
                var placed = Array.Find(comp.keptPlacements, p => p.boneIndex == i);
                kept.SetParent(placed != null ? ReFitUtility.ResolvePath(avatar, placed.targetParentPath) : Kept(Array.IndexOf(own, own[i].parent)), false);
                kept.SetLocalPositionAndRotation(placed?.localPosition ?? own[i].localPosition, placed?.localRotation ?? own[i].localRotation);
                kept.localScale = placed?.localScale ?? own[i].localScale;
                return kept;
            }
        }

        /// <summary>
        /// Thighs turned out ("spread"), raised and turned out with bent knees ("crouch"), or half raised with half-bent knees and
        /// the forearms brought forward ("bent"), on every copied rig: the bones named like humanoid thighs, shins and forearms,
        /// each turned once, parents first.
        /// </summary>
        internal static Dictionary<Transform, Quaternion> Pose(string pose, Fixture fixture)
        {
            var restore = new Dictionary<Transform, Quaternion>();
            if (pose == "rest") return restore;
            var root = fixture.target.transform.root;
            var visited = new HashSet<Transform>();
            foreach (var rig in fixture.roots.Select(r => r.transform.root).Distinct())
                foreach (var t in rig.GetComponentsInChildren<Transform>(true))
                {
                    if (!visited.Add(t) || !BoneNames.TryInferHumanoid(t.name, out var bone)) continue;
                    bool thigh = bone == HumanBodyBones.LeftUpperLeg || bone == HumanBodyBones.RightUpperLeg;
                    bool shin = bone == HumanBodyBones.LeftLowerLeg || bone == HumanBodyBones.RightLowerLeg;
                    bool forearm = pose == "bent" && (bone == HumanBodyBones.LeftLowerArm || bone == HumanBodyBones.RightLowerArm);
                    if (!thigh && !forearm && !(shin && pose != "spread")) continue;
                    restore[t] = t.localRotation;
                    float side = Mathf.Sign(Vector3.Dot(t.position - root.position, root.right));
                    if (forearm) t.rotation = Quaternion.AngleAxis(-side * 90f, root.up) * t.rotation;
                    else if (pose == "bent") t.rotation = Quaternion.AngleAxis(thigh ? -37f : 50f, root.right) * t.rotation;
                    else if (thigh)
                    {
                        var rotation = Quaternion.AngleAxis(side * (pose == "spread" ? 35f : 25f), root.forward);
                        if (pose == "crouch") rotation = rotation * Quaternion.AngleAxis(-75f, root.right);
                        t.rotation = rotation * t.rotation;
                    }
                    else t.rotation = Quaternion.AngleAxis(100f, root.right) * t.rotation;
                }
            return restore;
        }

        // How the bones of clothing My Avatar put on follow the avatar's (the build's links), each held where it lies at rest,
        // parents first. Resized, its joints do not stand at the avatar's: turned there, thighs came through whole trousers that
        // never do so in play. The other cases have no links; their bones follow the avatar's of the same name.
        private static List<Orbiters.Toolkit.Editor.VRChat.Attachments.FollowLink> FollowAtRest(Fixture fixture)
        {
            int Depth(Transform t) { int d = 0; for (; t != null; t = t.parent) d++; return d; }
            IEnumerable<Orbiters.Toolkit.Editor.VRChat.Attachments.FollowLink> all;
            if (fixture.setup.placed) all = Orbiters.Toolkit.Editor.VRChat.Attachments.AttachmentFollow.Links(fixture.target.transform.root);
            else
            {
                var bones = new Dictionary<HumanBodyBones, Transform>();
                foreach (var t in fixture.target.transform.root.GetComponentsInChildren<Transform>(true))
                    if (!t.IsChildOf(fixture.ClothingRoot) && BoneNames.TryInferHumanoid(t.name, out var bone)) bones.TryAdd(bone, t);
                all = fixture.ClothingRoot.GetComponentsInChildren<Transform>(true).Select(t => new Orbiters.Toolkit.Editor.VRChat.Attachments.FollowLink
                {
                    Follower = t, Target = BoneNames.TryInferHumanoid(t.name, out var bone) && bones.TryGetValue(bone, out var on) ? on : null,
                });
            }
            return all.Where(l => l.Follower != null && l.Target != null && l.Follower.IsChildOf(fixture.ClothingRoot)).OrderBy(l => Depth(l.Follower))
                .Select(l => { l.Offset = Orbiters.Toolkit.Editor.VRChat.Attachments.AttachmentFollow.Current(l.Follower, l.Target); l.Scale = null; l.Blend = null; return l; })
                .ToList();
        }

        internal static Mesh Bake(SkinnedMeshRenderer source, Mesh mesh, Transform[] bones, Dictionary<string, float> weights)
        {
            var go = new GameObject("__ReFitCaseBake") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                go.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
                go.transform.localScale = source.transform.lossyScale;
                var renderer = go.AddComponent<SkinnedMeshRenderer>(); renderer.sharedMesh = mesh;
                renderer.bones = bones;
                var overrides = Enumerable.Range(0, mesh.blendShapeCount).ToDictionary(i => i, i => weights.TryGetValue(mesh.GetBlendShapeName(i), out float w) ? w / 100f : 0f);
                var snapshot = MeshSnapshot.Capture(renderer, false, overrides, null);
                // A new mesh, never a copy: a copy of a body with hundreds of blendshapes (the Ultirex's 488 over 129k vertices,
                // over 2 GB of shape data) overflowed Unity's allocation and killed the editor.
                var baked = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32, name = mesh.name + " baked" };
                baked.vertices = snapshot.worldVertices;
                baked.normals = snapshot.worldNormals;
                baked.uv = mesh.uv;
                baked.subMeshCount = mesh.subMeshCount;
                for (int s = 0; s < mesh.subMeshCount; s++) baked.SetTriangles(mesh.GetTriangles(s), s, false);
                baked.RecalculateBounds();
                return baked;
            }
            finally { Object.DestroyImmediate(go); }
        }

        /// <summary>
        /// Clothing samples (vertices, triangle centers) outside the body they were authored on, now under the body surface,
        /// with edge stretch and orientation reversals against the authored clothing in the same pose. Nearest-face signs are
        /// cross-checked with the solid-angle winding of the body for the deepest ones, down to the first it confirms (the worst).
        /// </summary>
        internal static Metrics Measure(Mesh authoredBody, Mesh authored, Mesh body, Mesh clothing, out string text)
        {
            var a = new MeshSnapshot { worldVertices = authoredBody.vertices, triangles = authoredBody.triangles };
            var b = new MeshSnapshot { worldVertices = body.vertices, triangles = body.triangles };
            var ia = MeshSnapshot.BuildIndex(a); var ib = MeshSnapshot.BuildIndex(b);
            var main = b.MainSurface(); var bodyTriangles = b.triangles;
            var skin = MeshSnapshot.BuildIndex(b, Enumerable.Range(0, bodyTriangles.Length / 3).Select(t => main[bodyTriangles[t * 3]]).ToArray());
            var p = authored.vertices; var q = clothing.vertices; var tris = clothing.triangles;
            var metrics = new Metrics();
            var deepest = new List<(float depth, Vector3 at)>();
            for (int s = 0; s < p.Length + tris.Length / 3; s++)
            {
                int t = (s - p.Length) * 3;
                var x = s < p.Length ? p[s] : (p[tris[t]] + p[tris[t + 1]] + p[tris[t + 2]]) / 3f;
                var y = s < p.Length ? q[s] : (q[tris[t]] + q[tris[t + 1]] + q[tris[t + 2]]) / 3f;
                var ha = ia.ClosestPoint(x, .1f); var hb = ib.ClosestPoint(y, .1f);
                if (t >= 0 && ha.Found && ha.Distance < .04f && (hb.Found ? hb.Distance : .1f) > ha.Distance + .01f)
                    metrics.looseCm2 += Vector3.Cross(p[tris[t + 1]] - p[tris[t]], p[tris[t + 2]] - p[tris[t]]).magnitude * 5000f;
                if (!ha.Found || !hb.Found) continue;
                if (Vector3.Dot(x - ha.Position, a.FaceNormal(ha.TriangleOrNone)) < 0) continue;
                metrics.samples++;
                float gap = Vector3.Dot(y - hb.Position, b.FaceNormal(hb.TriangleOrNone));
                if (gap < -.001f) { metrics.inside1mm++; deepest.Add((-gap, y)); }
                if (gap < -.003f) metrics.inside3mm++;
                var hs = skin.ClosestPoint(y, .1f);
                if (hs.Found && Vector3.Dot(y - hs.Position, b.FaceNormal(hs.TriangleOrNone)) < -.003f) metrics.inSkin3mm++;
            }
            deepest = deepest.OrderByDescending(d => d.depth).ToList();
            bool Confirmed((float depth, Vector3 at) sample) => Math.Abs(ReFitMeshIntersectionChecks.Winding(b, sample.at)) > .5;
            int confirmed = deepest.Take(24).Count(Confirmed);
            metrics.worstMm = deepest.Where(Confirmed).Select(d => d.depth * 1000f).FirstOrDefault();
            var where = deepest.Take(3).Select(d => $"{d.depth * 1000:F1}mm@{d.at:F3}");

            var ratios = new List<float>();
            var reversedAt = new List<Vector3>();
            for (int t = 0; t < tris.Length; t += 3)
            {
                bool bad = false;
                for (int j = 0; j < 3; j++)
                {
                    int u = tris[t + j], v = tris[t + (j + 1) % 3]; float length = (p[u] - p[v]).magnitude;
                    if (length < 1e-6f) continue;
                    float ratio = (q[u] - q[v]).magnitude / length; ratios.Add(ratio);
                    if (ratio > 2 || ratio < .5f) bad = true;
                }
                if (bad) metrics.stretched++;
                int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                if (Vector3.Dot(Vector3.Cross(p[i1] - p[i0], p[i2] - p[i0]), Vector3.Cross(q[i1] - q[i0], q[i2] - q[i0])) < 0)
                {
                    metrics.reversed++;
                    if (reversedAt.Count < 4) reversedAt.Add((q[i0] + q[i1] + q[i2]) / 3);
                }
            }
            ratios.Sort();
            metrics.edgeMax = ratios.Count > 0 ? ratios.Last() : 1;
            text = $"samples={metrics.samples}, inside>1mm={metrics.inside1mm}, inside>3mm={metrics.inside3mm}, inSkin>3mm={metrics.inSkin3mm}, loose={metrics.looseCm2:F0}cm2, worst={metrics.worstMm:F1}mm, " +
                   $"windingConfirmedOfTop24={confirmed}, deepest=[{string.Join(" ", where)}]; " +
                   (ratios.Count > 0 ? $"edgeP05={ratios[(int)(ratios.Count * .05)]:F3}, edgeP95={ratios[(int)(ratios.Count * .95)]:F3}, " : "") +
                   $"max={metrics.edgeMax:F3}, trianglesOutside0.5-2x={metrics.stretched}, reversed={metrics.reversed} [{string.Join(" ", reversedAt.Select(r => r.ToString("F3")))}]";
            return metrics;
        }

        /// <summary>
        /// How the clothing follows a body shape: for clothing vertices within 2 cm of the body, the body's motion at the
        /// nearest point along its normal minus the clothing's own motion along it (positive: the body overtakes the clothing).
        /// </summary>
        internal static string ShapeLag(Mesh body, Mesh shapedBody, Mesh clothing, Mesh shapedClothing)
        {
            var b = new MeshSnapshot { worldVertices = body.vertices, triangles = body.triangles };
            var index = MeshSnapshot.BuildIndex(b);
            var bodyDelta = shapedBody.vertices.Select((v, i) => v - b.worldVertices[i]).ToArray();
            var p = clothing.vertices; var q = shapedClothing.vertices;
            int near = 0, lagging = 0; float worst = 0;
            var worstAt = new List<(float lag, Vector3 at)>();
            for (int i = 0; i < p.Length; i++)
            {
                var hit = index.ClosestPoint(p[i], .02f);
                if (!hit.Found) continue;
                near++;
                int t = hit.TriangleOrNone * 3;
                var d = bodyDelta[b.triangles[t]] * hit.Bary.x + bodyDelta[b.triangles[t + 1]] * hit.Bary.y + bodyDelta[b.triangles[t + 2]] * hit.Bary.z;
                var n = b.FaceNormal(hit.TriangleOrNone);
                float lag = Vector3.Dot(d - (q[i] - p[i]), n);
                if (lag > .003f) { lagging++; worstAt.Add((lag, p[i])); }
                worst = Mathf.Max(worst, lag);
            }
            return $"nearVertices={near}, lagging>3mm={lagging}, worst={worst * 1000:F1}mm, at=[{string.Join(" ", worstAt.OrderByDescending(w => w.lag).Take(4).Select(w => $"{w.lag * 1000:F0}mm@{w.at:F3}"))}]";
        }

        /// <summary>Source/transfer hits on the other side of the body's midline than the clothing point they bind, and far bindings.</summary>
        internal static string Bindings(ReFitComputation comp, SkinnedMeshRenderer clothing)
        {
            var points = comp.projectionDebug?.points;
            if (points == null) return "bindings: no projection debug";
            var m = clothing.transform.localToWorldMatrix;
            float mid = clothing.transform.root.position.x;
            int sourceCross = 0, targetCross = 0, relaxed = 0, invalid = 0, over2 = 0, over5 = 0, transferOver2 = 0;
            var examples = new List<string>();
            foreach (var p in points)
            {
                if (!p.sourceValid || !p.targetValid) { invalid++; continue; }
                var at = m.MultiplyPoint3x4(p.assetLocalPoint); var s = m.MultiplyPoint3x4(p.sourceHitLocalPoint); var t = m.MultiplyPoint3x4(p.targetHitLocalPoint);
                bool sideA = at.x - mid > .004f, sideB = at.x - mid < -.004f;
                bool sc = (sideA && s.x - mid < -.002f) || (sideB && s.x - mid > .002f);
                bool tc = (sideA && t.x - mid < -.002f) || (sideB && t.x - mid > .002f);
                if (sc) sourceCross++;
                if (tc) targetCross++;
                if (p.sourceUsedRelaxedFallback || p.targetUsedRelaxedFallback) relaxed++;
                if (p.sourceDistance > .02f) over2++;
                if (p.sourceDistance > .05f) over5++;
                if (p.targetDistance > .02f) transferOver2++;
                if ((sc || tc || p.sourceDistance > .05f) && examples.Count < 8)
                    examples.Add($"g{p.groupIndex} at={at:F3} src={s:F3}({p.sourceHitRegion}) tgt={t:F3}({p.targetHitRegion}) region={p.assetRegion} d={p.sourceDistance * 1000:F0}mm");
            }
            return $"bindings: groups={points.Length}, invalid={invalid}, sourceCrossesMidline={sourceCross}, transferCrossesMidline={targetCross}, relaxed={relaxed}, " +
                   $"sourceDistance>2cm={over2}, >5cm={over5}, transferDistance>2cm={transferOver2}\n  " + string.Join("\n  ", examples);
        }

        /// <summary>
        /// Skin weight on the opposite leg (by bone side) for clothing vertices clearly on one side, per-bone totals, and
        /// tears: welded neighbors whose weight on one bone differs by more than 0.35 (they separate when that bone moves).
        /// </summary>
        internal static string WeightSides(Mesh mesh, Transform[] bones, SkinnedMeshRenderer clothing, out int tears, out float oppositeShare)
        {
            var root = clothing.transform.root;
            var vertices = mesh.vertices; var weights = mesh.boneWeights;
            var m = clothing.transform.localToWorldMatrix;
            float mid = root.position.x;
            float opposite = 0, legTotal = 0; int contaminated = 0;
            var used = new Dictionary<string, float>();
            for (int i = 0; i < vertices.Length; i++)
            {
                float x = m.MultiplyPoint3x4(vertices[i]).x - mid;
                foreach (var (index, value) in Influences(weights[i]))
                {
                    if (value <= 0 || index < 0 || index >= bones.Length || bones[index] == null) continue;
                    string name = bones[index].name;
                    used[name] = (used.TryGetValue(name, out float total) ? total : 0) + value;
                    float boneSide = Vector3.Dot(bones[index].position - root.position, root.right);
                    if (Mathf.Abs(boneSide) < .02f || Mathf.Abs(x) < .01f) continue;
                    legTotal += value;
                    if (Mathf.Sign(boneSide) != Mathf.Sign(x)) { opposite += value; if (value > .1f) contaminated++; }
                }
            }
            tears = 0;
            var triangles = mesh.triangles;
            var torn = new HashSet<int>();
            for (int t = 0; t < triangles.Length; t += 3)
                for (int j = 0; j < 3; j++)
                {
                    int u = triangles[t + j], v = triangles[t + (j + 1) % 3];
                    foreach (var (index, value) in Influences(weights[u]).Concat(Influences(weights[v])))
                        if (value > 0 && Mathf.Abs(WeightOf(weights[u], index) - WeightOf(weights[v], index)) > .35f) { torn.Add(u); torn.Add(v); break; }
                }
            tears = torn.Count;
            oppositeShare = legTotal > 0 ? opposite / legTotal : 0;
            return $"weights: oppositeSideWeight={opposite:F2}/{legTotal:F2}, verticesOver0.1Opposite={contaminated}, tornVertices={tears}, " +
                   $"bones=[{string.Join(", ", used.OrderByDescending(p => p.Value).Select(p => $"{p.Key}:{p.Value:F0}"))}]";
        }

        private static IEnumerable<(int index, float value)> Influences(BoneWeight w)
        {
            yield return (w.boneIndex0, w.weight0);
            yield return (w.boneIndex1, w.weight1);
            yield return (w.boneIndex2, w.weight2);
            yield return (w.boneIndex3, w.weight3);
        }

        private static float WeightOf(BoneWeight w, int bone) =>
            (w.boneIndex0 == bone ? w.weight0 : 0) + (w.boneIndex1 == bone ? w.weight1 : 0) + (w.boneIndex2 == bone ? w.weight2 : 0) + (w.boneIndex3 == bone ? w.weight3 : 0);

        /// <summary>
        /// Where the bodies disagree around the clothing: source body points near the clothing, their nearest target point,
        /// and whether the dominant-weight regions of both triangles agree.
        /// </summary>
        internal static string BodyCorrespondence(Fixture fixture)
        {
            var source = MeshSnapshot.Capture(fixture.source, false, null, null);
            var target = MeshSnapshot.Capture(fixture.target, false, null, null);
            var clothing = MeshSnapshot.Capture(fixture.clothing, false, null, null);
            var sourceRegions = TriangleRegions(source, fixture.source.transform.root.gameObject);
            var targetRegions = TriangleRegions(target, fixture.target.transform.root.gameObject);
            var bounds = new Bounds(clothing.worldVertices[0], Vector3.zero);
            foreach (var v in clothing.worldVertices) bounds.Encapsulate(v);
            bounds.Expand(.03f);
            var targetIndex = MeshSnapshot.BuildIndex(target);
            var distances = new List<float>(); int mismatch = 0;
            var counts = new Dictionary<string, int>();
            for (int t = 0; t < source.triangles.Length / 3; t++)
            {
                var c = (source.worldVertices[source.triangles[t * 3]] + source.worldVertices[source.triangles[t * 3 + 1]] + source.worldVertices[source.triangles[t * 3 + 2]]) / 3;
                if (!bounds.Contains(c)) continue;
                var hit = targetIndex.ClosestPoint(c, .1f);
                if (!hit.Found) continue;
                distances.Add(hit.Distance);
                string key = sourceRegions[t] + "->" + targetRegions[hit.TriangleOrNone];
                counts[key] = (counts.TryGetValue(key, out int n) ? n : 0) + 1;
                if (sourceRegions[t] != targetRegions[hit.TriangleOrNone]) mismatch++;
            }
            if (distances.Count == 0) return "body: no source triangle near the clothing";
            distances.Sort();
            return $"body: sourceTrianglesNearClothing={distances.Count}, nearestTargetMm p50={distances[distances.Count / 2] * 1000:F1} " +
                   $"p95={distances[(int)(distances.Count * .95f)] * 1000:F1} max={distances.Last() * 1000:F1}, regionMismatch={mismatch} " +
                   $"[{string.Join(", ", counts.OrderByDescending(p => p.Value).Take(8).Select(p => p.Key + ":" + p.Value))}]";
        }

        private static BodyRegion[] TriangleRegions(MeshSnapshot body, GameObject root)
        {
            var map = HumanoidBoneMapper.GetHumanoidMap(root, null);
            var boneRegions = HumanoidBoneMapper.ClassifyBones(root, map);
            var perBone = body.bones.Select(b => b != null && boneRegions.TryGetValue(b, out var r) ? r : BodyRegion.Unknown).ToArray();
            var result = new BodyRegion[body.triangles.Length / 3];
            for (int t = 0; t < result.Length; t++)
            {
                var votes = new float[7];
                for (int k = 0; k < 3; k++)
                {
                    float best = 0; var region = BodyRegion.Unknown;
                    foreach (var (index, value) in Influences(body.boneWeights[body.triangles[t * 3 + k]]))
                        if (value > best && index >= 0 && index < perBone.Length && perBone[index] != BodyRegion.Unknown) { best = value; region = perBone[index]; }
                    votes[(int)region + 1] += 1;
                }
                int pick = 0;
                for (int r = 1; r < votes.Length; r++) if (votes[r] > votes[pick]) pick = r;
                result[t] = (BodyRegion)(pick - 1);
            }
            return result;
        }

        /// <summary>Per vertex: authored and fitted world positions (rest), binding diagnostics of its group, as CSV.</summary>
        private static void Dump(string label, Fixture fixture, ReFitComputation comp, Mesh original, Mesh fitted)
        {
            var asset = MeshSnapshot.Capture(fixture.clothing, true, null, null);
            var byGroup = new Dictionary<int, ReFitProjectionDebugPoint>();
            if (comp.projectionDebug?.points != null) foreach (var p in comp.projectionDebug.points) byGroup[p.groupIndex] = p;
            var m = fixture.clothing.transform.localToWorldMatrix;
            var a = original.vertices; var b = fitted.vertices;
            var csv = new List<string> { "v,group,ax,ay,az,fx,fy,fz,region,srcHitX,srcHitY,srcHitZ,srcDist,srcRegion,tgtHitX,tgtHitY,tgtHitZ,tgtDist,tgtRegion,falloff,decision,chainX,chainY,chainZ,refitX,refitY,refitZ" };
            var refit = new Vector3[comp.mesh.vertexCount];
            int refitIndex = comp.primaryShapeName != null ? comp.mesh.GetBlendShapeIndex(comp.primaryShapeName) : -1;
            if (refitIndex >= 0) comp.mesh.GetBlendShapeFrameVertices(refitIndex, 0, refit, null, null);
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            for (int i = 0; i < a.Length; i++)
            {
                int g = asset.groupOfVertex[i];
                byGroup.TryGetValue(g, out var p);
                var s = p != null ? m.MultiplyPoint3x4(p.sourceHitLocalPoint) : Vector3.zero;
                var t = p != null ? m.MultiplyPoint3x4(p.targetHitLocalPoint) : Vector3.zero;
                var c = p != null && p.chainedTargetValid ? m.MultiplyPoint3x4(p.chainedTargetLocalPoint) : Vector3.zero;
                var d = m.MultiplyVector(refit[i]);
                csv.Add(string.Join(",", new object[] { i, g, a[i].x, a[i].y, a[i].z, b[i].x, b[i].y, b[i].z, p?.assetRegion, s.x, s.y, s.z, p?.sourceDistance, p?.sourceHitRegion, t.x, t.y, t.z, p?.targetDistance, p?.targetHitRegion, p?.falloff, p?.weightDecision, c.x, c.y, c.z, d.x, d.y, d.z }
                    .Select(o => o is float f ? f.ToString("F5", inv) : Convert.ToString(o, inv))));
            }
            File.WriteAllLines(Output + label + "-vertices.csv", csv);
        }

        private static Color[] Displacement(Mesh before, Mesh after, float full)
        {
            var a = before.vertices; var b = after.vertices;
            return a.Select((v, i) => Heat((b[i] - v).magnitude / full)).ToArray();
        }

        private static Color Heat(float t)
        {
            t = Mathf.Clamp01(t);
            return t < .5f ? Color.Lerp(new Color(.1f, .25f, .9f), new Color(.1f, .9f, .3f), t * 2) : Color.Lerp(new Color(.1f, .9f, .3f), new Color(.95f, .15f, .1f), t * 2 - 1);
        }

        /// <summary>Red: bones on the avatar's left of the midline, green: right, blue: centered bones (hips, spine).</summary>
        private static Color[] WeightColors(Mesh mesh, Transform[] bones, Transform root)
        {
            var side = bones.Select(b => b == null ? 0f : Vector3.Dot(b.position - root.position, root.right)).ToArray();
            return mesh.boneWeights.Select(w =>
            {
                var c = new Color(0, 0, 0, 1);
                foreach (var (index, value) in Influences(w))
                {
                    if (value <= 0 || index < 0 || index >= side.Length) continue;
                    if (side[index] < -.02f) c.r += value; else if (side[index] > .02f) c.g += value; else c.b += value;
                }
                return c;
            }).ToArray();
        }

        private static Mesh Colored(Mesh mesh, Color[] colors, List<Object> owned)
        {
            var copy = Object.Instantiate(mesh);
            copy.colors = colors;
            owned.Add(copy);
            return copy;
        }

        private static readonly string[] ViewNames = { "front", "side", "low-quarter", "below", "back" };
        private static readonly Vector3[] ViewDirections =
        {
            Vector3.forward, Vector3.right, new Vector3(.7f, -.55f, .8f).normalized, new Vector3(0, -1, .25f).normalized, Vector3.back
        };

        /// <summary>
        /// Crotch close-ups (centered between the target's thighs) from five directions; for full-body clothing also front,
        /// side and back views framing the whole clothing. Vertex-colored clothing is drawn unlit.
        /// </summary>
        internal static void Render(string label, Mesh body, Mesh clothing, Fixture fixture, Case setup, bool colored = false)
        {
            var map = HumanoidBoneMapper.GetHumanoidMap(fixture.target.transform.root.gameObject, null);
            Vector3 crotch = clothing.bounds.center;
            float size = Mathf.Max(clothing.bounds.extents.x, clothing.bounds.extents.y, clothing.bounds.extents.z) * 1.25f;
            if (setup.fullBody && map.TryGetValue(HumanBodyBones.LeftUpperLeg, out var left) && map.TryGetValue(HumanBodyBones.RightUpperLeg, out var right))
            {
                crotch = (left.position + right.position) / 2 + Vector3.down * .1f;
                size = .34f;
            }
            RenderViews(label, body, clothing, colored, crotch, size, ViewNames);
            if (setup.fullBody)
                RenderViews(label + "-full", body, clothing, colored, clothing.bounds.center, Mathf.Max(clothing.bounds.extents.y, clothing.bounds.extents.x * .9f) * 1.15f,
                    "front", "side", "back");
            if (setup.fullBody && map.TryGetValue(HumanBodyBones.LeftLowerLeg, out var leftKnee) && map.TryGetValue(HumanBodyBones.RightLowerLeg, out var rightKnee))
                RenderViews(label + "-knees", body, clothing, colored, (leftKnee.position + rightKnee.position) / 2 + Vector3.up * .15f, .32f, "front", "side", "back");
            if (setup.fullBody && map.TryGetValue(HumanBodyBones.Chest, out var chest))
                RenderViews(label + "-chest", body, clothing, colored, chest.position + Vector3.up * .05f, .3f, "front", "side", "back");
            if (setup.fullBody && map.TryGetValue(HumanBodyBones.LeftLowerArm, out var elbow) && clothing.bounds.Contains(elbow.position))
                RenderViews(label + "-arm", body, clothing, colored, elbow.position, .25f, "front", "back", "below");
        }

        internal static void RenderViews(string label, Mesh body, Mesh clothing, bool colored, Vector3 center, float size, params string[] views)
        {
            var preview = new PreviewRenderUtility();
            var skin = new Material(Shader.Find("Standard")) { color = new Color(.62f, .5f, .45f) };
            var cloth = colored ? new Material(Shader.Find("Sprites/Default")) : new Material(Shader.Find("Standard")) { color = new Color(.12f, .62f, .72f) };
            try
            {
                preview.camera.orthographic = true; preview.camera.clearFlags = CameraClearFlags.SolidColor;
                preview.camera.backgroundColor = new Color(.11f, .12f, .14f); preview.ambientColor = new Color(.55f, .55f, .55f);
                preview.lights[0].intensity = 1.15f; preview.lights[1].intensity = .7f;
                for (int view = 0; view < ViewNames.Length; view++)
                {
                    if (!views.Contains(ViewNames[view])) continue;
                    preview.camera.transform.position = center + ViewDirections[view] * 4;
                    preview.camera.transform.LookAt(center, Mathf.Abs(ViewDirections[view].y) > .9f ? Vector3.forward : Vector3.up);
                    preview.camera.orthographicSize = size;
                    preview.camera.nearClipPlane = .01f; preview.camera.farClipPlane = 20;
                    preview.lights[0].transform.rotation = preview.camera.transform.rotation * Quaternion.Euler(25, -30, 0);
                    preview.lights[1].transform.rotation = preview.camera.transform.rotation * Quaternion.Euler(0, 140, 0);
                    preview.BeginPreview(new Rect(0, 0, 900, 900), GUIStyle.none);
                    for (int i = 0; i < body.subMeshCount; i++) preview.DrawMesh(body, Matrix4x4.identity, skin, i);
                    for (int i = 0; i < clothing.subMeshCount; i++) preview.DrawMesh(clothing, Matrix4x4.identity, cloth, i);
                    preview.Render(true);
                    var render = (RenderTexture)preview.EndPreview();
                    var previous = RenderTexture.active; var image = new Texture2D(900, 900, TextureFormat.RGB24, false);
                    try
                    {
                        RenderTexture.active = render; image.ReadPixels(new Rect(0, 0, 900, 900), 0, 0); image.Apply();
                        File.WriteAllBytes(Output + label + "-" + ViewNames[view] + ".png", image.EncodeToPNG());
                    }
                    finally { RenderTexture.active = previous; Object.DestroyImmediate(image); }
                }
            }
            finally { preview.Cleanup(); Object.DestroyImmediate(skin); Object.DestroyImmediate(cloth); }
        }
    }
}
