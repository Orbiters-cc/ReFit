using UnityEngine;

namespace Orbiters.ReFit
{
    /// <summary>Content identities for projection provenance. Call on the main thread while capturing inputs.</summary>
    public static class ReFitCacheIdentity
    {
        /// <summary>
        /// The algorithm's revision: saved transfer data and results cached by the Orbiters tools from an earlier one are
        /// rebuilt (8: the target fitted with the followed shapes it shows, their clothing shapes taking them away; clothing
        /// lined up with the source keeps the source unscaled; 9: fabric sunk into the body draped out the nearer way, a
        /// shoulder's fabric not a sleeve's; 10: clothing the caller says was made for another body covered as such, its
        /// separate pieces carried with the fabric, closed rings following the coverage repair part by part; 11: after the cloth
        /// fit, only what clips pushed out, to the settings' clearance and spread little, over the body and the layers worn
        /// under it; made for another body also when the cloth fit falls back, and in shapes added later; the registration
        /// gate measuring every clothing point near the skin; the cloth fit's counterpart the nearer of the skin beneath and
        /// above; coverage supports on millimetre triangles; 12: after the cloth fit the legs keep the centimetre of room, by
        /// their share of the skin's skinning; 13: that room up to the garment's own over the legs, none over the feet; 15: "Fix
        /// clipping" after the fit, what is left in the body pushed out along its distance field; 16: Fix clipping by triangle
        /// centres too, over fields around what lacks room, with a quality guard, the rest mesh only; 17: distance ties broken by
        /// triangle index, neighbours and solver ranges in a fixed order; a shape frame moving no skin within reach of the
        /// clothing leaves it as fitted; the registration's solves opened by a coarse correction; 18: the target's face normals in
        /// the registration's key, frames reaching the clothing by their moved triangles, coarse nodes split by connectivity;
        /// 19: every hierarchy query is the Toolkit's (one triangle routine, filters run by Burst); 20: the cloth fit solved as one
        /// elastic surface with contacts, resized clothing around its own body first, clothing covering its own body fitted the same way;
        /// 21: that fit from coarse to fine, parts of the body wholly over or under the fabric, shapes draped by it always, the earlier
        /// passes and their settings gone; 24: a body shape leaves the fabric its room by how far the skin moves past it; 25: short
        /// tips still through the first drape go under a second; 26: the skin weights are those of the skin under the clothing as
        /// fitted, every body fitted at a person's size, the room of the clothing by the tightness asked for, the fabric moved where
        /// the skin under it shows with the joints bent).
        /// </summary>
        public const int Revision = 26;

        public static string Renderer(SkinnedMeshRenderer renderer, bool includeShapes)
        {
            if (renderer == null || renderer.sharedMesh == null) return null;
            var hash = Hash128.Compute("ReFit-cache-1");
            var mesh = renderer.sharedMesh;
            hash.Append(mesh.vertices);
            hash.Append(mesh.normals);
            hash.Append(MeshSnapshot.GetAllTriangles(mesh));
            hash.Append(mesh.boneWeights);
            hash.Append(mesh.bindposes);
            var matrix = renderer.transform.localToWorldMatrix;
            hash.Append(ref matrix);
            var bones = renderer.bones;
            hash.Append(bones.Length);
            foreach (var bone in bones)
            {
                hash.Append(bone != null ? 1 : 0);
                if (bone == null) continue;
                hash.Append(bone.name);
                matrix = bone.localToWorldMatrix;
                hash.Append(ref matrix);
            }
            if (includeShapes)
            {
                var deltas = new Vector3[mesh.vertexCount];
                var transfers = renderer.GetComponent<ReFitGeneratedAssetMetadata>()?.data?.transferredShapes;
                hash.Append(mesh.blendShapeCount);
                for (int s = 0; s < mesh.blendShapeCount; s++)
                {
                    string name = mesh.GetBlendShapeName(s);
                    hash.Append(name);
                    bool transferred = false;
                    if (transfers != null)
                        foreach (var shape in transfers)
                            if (shape != null && shape.generatedName == name) { transferred = true; break; }
                    // Transferred sliders do not contribute to the base surface; primary and garment sliders do.
                    if (!transferred) hash.Append(renderer.GetBlendShapeWeight(s));
                    int frames = mesh.GetBlendShapeFrameCount(s);
                    hash.Append(frames);
                    for (int f = 0; f < frames; f++)
                    {
                        hash.Append(mesh.GetBlendShapeFrameWeight(s, f));
                        mesh.GetBlendShapeFrameVertices(s, f, deltas, null, null);
                        hash.Append(deltas);
                    }
                }
            }
            return hash.ToString();
        }

        public static string Shape(Vector3[] deltas) => Hash128.Compute(deltas).ToString();

        public static string BindingSettings(ReFitSettings settings)
        {
            var hash = Hash128.Compute("ReFit-binding-" + Revision);
            hash.Append(settings.coverDifferentBaseBody ? 1 : 0);
            hash.Append(settings.preserveClosedTubes ? 1 : 0);
            hash.Append(settings.maxProjectionDistance);
            hash.Append(settings.falloffStartDistance);
            hash.Append(settings.filterByNormal ? 1 : 0);
            hash.Append(settings.maxNormalAngle);
            hash.Append(settings.filterByBoneRegion ? 1 : 0);
            return hash.ToString();
        }

        public static string Settings(ReFitSettings settings)
        {
            var geometry = settings.Clone();
            // Output choices and an already completed skeleton transfer do not change a shape's deltas.
            geometry.savePrefab = false;
            geometry.captureProjectionDebug = false;
            geometry.maxProjectionDebugGroups = 0;
            geometry.prefixTransferredShapes = true;
            geometry.blendshapeName = "refit";
            geometry.replaceArmature = false;
            geometry.transferWeights = false;
            geometry.proportionWarningThreshold = 0f;
            // Algorithm revisions must not reuse fields generated before them.
            return Hash128.Compute("ReFit-transfer-" + Revision + ":" + JsonUtility.ToJson(geometry)).ToString();
        }
    }
}
