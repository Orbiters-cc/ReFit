using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Orbiters.ReFit.Editor.Tests
{
    /// <summary>
    /// What an onlooker would see wrong in a refitted clothing, against the clothing as authored on its own body: fabric that
    /// was in sight and now lies under skin (poke-through), creases that were not there (crumples, spikes, flips), triangles
    /// stretched or squashed. Only what is in sight counts: rays leave each face in 98 directions and one that meets neither
    /// the body nor the clothing sees out. Areas in cm², creases as cm of edge. The worst spots can be drawn close up.
    /// </summary>
    public static class ReFitVisibleFlaws
    {
        // Seen from fewer directions than this share, a face is a fold's inside, nobody's view.
        private const float InSight = .08f;
        // Skin this near over the fabric is skin come through it, not a mane or a tail hanging over it.
        private const float PokeReach = .012f;
        // Areas of skin through the fabric are told as on a body this tall, so that a model of five metres counts no more than a person.
        private const float PersonHeight = 1.8f;
        // A crease: neighbouring faces turned this much more against each other than as authored (degrees).
        private const float Crease = 40f;
        private const float StretchMost = 1.7f, StretchLeast = .45f;
        // Flaws this near each other are one spot.
        private const float SpotSize = .06f;

        public struct Result
        {
            public float pokeCm2, creaseCm, stretchCm2, visibleCm2;
            /// <summary>Fabric with bare skin in sight out in front of it, however far out (<see cref="pokeCm2"/> stops at 12 mm), at a person's size.</summary>
            public float throughCm2;
            /// <summary>One number to rank fits by: poke-through counts most, a crease as a strip 3 mm wide.</summary>
            public float Score => pokeCm2 + creaseCm * .3f + stretchCm2 * .25f;
            public List<(Vector3 at, Vector3 authoredAt, Vector3 from, float weight, string what)> spots;
            public override string ToString() => $"visible flaws: score={Score:F1} poke={pokeCm2:F1}cm2 through={throughCm2:F1}cm2 crease={creaseCm:F1}cm stretch={stretchCm2:F1}cm2 of {visibleCm2:F0}cm2 in sight; " +
                string.Join("; ", spots.Take(6).Select(s => $"{s.what} {s.weight:F1} at {s.at:F3}"));
        }

        /// <param name="placed">The clothing was made for yet another body and only placed on this one: what its skin covers there was
        /// never meant to be covered, so all fabric under skin that is in sight counts.</param>
        public static Result Measure(Mesh sourceBody, Mesh authored, Mesh body, Mesh fitted, bool placed)
        {
            var tris = fitted.triangles;
            var a = authored.vertices;
            var f = fitted.vertices;
            int count = tris.Length / 3;
            Vector3[] seenA = new Vector3[count], seenF = new Vector3[count];
            var openA = Sight(sourceBody, a, tris, seenA, null, null, null);
            var openOver = new float[count];
            var under = new bool[count];
            var through = new float[count];
            var openF = Sight(body, f, tris, seenF, under, openOver, through);
            float size = body.bounds.size.y / PersonHeight;
            Vector3 Normal(Vector3[] v, int t) => Vector3.Cross(v[tris[t * 3 + 1]] - v[tris[t * 3]], v[tris[t * 3 + 2]] - v[tris[t * 3]]);
            Vector3 Centre(Vector3[] v, int t) => (v[tris[t * 3]] + v[tris[t * 3 + 1]] + v[tris[t * 3 + 2]]) / 3f;
            var flaws = new List<(int face, float weight, string what)>();
            var result = new Result();
            for (int t = 0; t < count; t++)
            {
                float area = Normal(f, t).magnitude * .5e4f, was = Normal(a, t).magnitude * .5e4f;
                if (openF[t] >= InSight) result.visibleCm2 += area;
                // Weighed by its authored area: a spike's huge triangles must not count more than the hole they fill.
                if (under[t] && (placed ? openOver[t] : openA[t]) >= InSight) { result.pokeCm2 += was; flaws.Add((t, was, "poke")); }
                if (through[t] >= InSight && (placed || openA[t] >= InSight)) result.throughCm2 += was / (size * size);
                if (openF[t] < InSight || was <= 1e-4f) continue;
                Stretch(a, f, tris, t, out float least, out float most);
                if (most <= StretchMost && least >= StretchLeast) continue;
                float bad = Mathf.Max(area, was);
                result.stretchCm2 += bad; flaws.Add((t, bad * .25f, "stretch"));
            }
            // Edges by welded position: a seam split for its UVs is one edge.
            var weld = new Dictionary<Vector3Int, int>();
            var w = new int[a.Length];
            for (int i = 0; i < a.Length; i++)
            {
                var key = Vector3Int.RoundToInt(a[i] * 100000f);
                if (!weld.TryGetValue(key, out w[i])) weld[key] = w[i] = i;
            }
            var edges = new Dictionary<(int, int), int>();
            for (int t = 0; t < count; t++)
                for (int e = 0; e < 3; e++)
                {
                    int i = w[tris[t * 3 + e]], j = w[tris[t * 3 + (e + 1) % 3]];
                    if (i == j) continue;
                    var key = i < j ? (i, j) : (j, i);
                    if (!edges.TryGetValue(key, out int other)) { edges[key] = t; continue; }
                    if (other == t || openF[t] < InSight && openF[other] < InSight) continue;
                    Vector3 nt = Normal(f, t), no = Normal(f, other), at = Normal(a, t), ao = Normal(a, other);
                    if (nt == Vector3.zero || no == Vector3.zero || at == Vector3.zero || ao == Vector3.zero) continue;
                    if (Vector3.Angle(nt, no) - Vector3.Angle(at, ao) < Crease) continue;
                    float length = (f[i] - f[j]).magnitude * 100f;
                    result.creaseCm += length; flaws.Add((openF[t] >= openF[other] ? t : other, length * .3f, "crease"));
                }
            // Spots: the heaviest flaw first, taking those around it.
            result.spots = new List<(Vector3, Vector3, Vector3, float, string)>();
            var left = flaws.OrderByDescending(x => x.weight).ToList();
            while (left.Count > 0 && result.spots.Count < 400)
            {
                var centre = Centre(f, left[0].face);
                var near = left.Where(x => (Centre(f, x.face) - centre).sqrMagnitude < SpotSize * SpotSize).ToList();
                left.RemoveAll(x => (Centre(f, x.face) - centre).sqrMagnitude < SpotSize * SpotSize);
                float total = near.Sum(x => x.weight);
                Vector3 at = Vector3.zero, authoredAt = Vector3.zero, from = Vector3.zero;
                foreach (var x in near)
                {
                    at += Centre(f, x.face) * x.weight; authoredAt += Centre(a, x.face) * x.weight;
                    // Skin come through hides its fabric: seen from where the fabric was.
                    from += (x.what == "poke" ? (seenA[x.face] != Vector3.zero ? seenA[x.face] : Normal(f, x.face).normalized) : seenF[x.face]) * x.weight;
                }
                result.spots.Add((at / total, authoredAt / total, from.sqrMagnitude > 1e-8f ? from.normalized : Vector3.forward, total,
                    near.GroupBy(x => x.what).OrderByDescending(g => g.Sum(x => x.weight)).First().Key));
            }
            result.spots = result.spots.OrderByDescending(s => s.weight).ToList();
            return result;
        }

        // The share of the directions out of each face's front that see out, and their mean; the faces with skin just over them, and
        // how much of the skin nearest to each face inside the body sees out, however far off.
        private static float[] Sight(Mesh body, Vector3[] cloth, int[] tris, Vector3[] mean, bool[] under, float[] openOver, float[] through)
        {
            var skin = MeshSnapshot.FromWorld(body.vertices, body.triangles, false);
            var skinIndex = MeshSnapshot.BuildIndex(skin);
            var skinNormals = skin.CacheFaceNormals();
            var fabric = MeshSnapshot.BuildIndex(MeshSnapshot.FromWorld(cloth, tris, false));
            var directions = Sphere(196);
            var open = new float[tris.Length / 3];
            float Open(Vector3 from, Vector3 n, out Vector3 toward)
            {
                int tried = 0, clear = 0;
                toward = Vector3.zero;
                foreach (var d in directions)
                {
                    if (Vector3.Dot(d, n) < .15f) continue;
                    tried++;
                    if (skinIndex.Raycast(from, d, 3f).Found || fabric.Raycast(from, d, 3f).Found) continue;
                    clear++; toward += d;
                }
                return tried > 0 ? (float)clear / tried : 0f;
            }
            Parallel.For(0, open.Length, t =>
            {
                Vector3 p0 = cloth[tris[t * 3]], p1 = cloth[tris[t * 3 + 1]], p2 = cloth[tris[t * 3 + 2]];
                var n = Vector3.Cross(p1 - p0, p2 - p0).normalized;
                if (n == Vector3.zero) return;
                var origin = (p0 + p1 + p2) / 3f + n * .0004f;
                if (under != null)
                {
                    // Under skin: the first skin out of the fabric's front, near, is met from its inside.
                    var over = skinIndex.Raycast(origin, n, float.MaxValue);
                    bool inside = over.Found && Vector3.Dot(skinNormals[over.TriangleOrNone], n) > 0f;
                    under[t] = inside && over.Distance <= PokeReach;
                    // The skin that hides it may itself be out of sight (under a mane, between the legs).
                    if (under[t]) openOver[t] = Open(origin + n * (over.Distance + .0004f), n, out _);
                    if (inside)
                    {
                        // A lining's front faces into the body: the skin nearest to it is not over it. Nor is skin bare that has other
                        // fabric straight over it.
                        var nearest = skinIndex.ClosestPoint(origin, float.MaxValue);
                        var outward = skinNormals[nearest.TriangleOrNone];
                        var skinAt = nearest.Position + outward * .0004f;
                        if (Vector3.Dot(outward, n) > 0f && !fabric.Raycast(skinAt, outward, 3f).Found) through[t] = Open(skinAt, outward, out _);
                    }
                }
                open[t] = Open(origin, n, out mean[t]);
            });
            return open;
        }

        private static Vector3[] Sphere(int count)
        {
            var result = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                float y = 1f - 2f * (i + .5f) / count, r = Mathf.Sqrt(1f - y * y), angle = i * 2.39996323f;
                result[i] = new Vector3(Mathf.Cos(angle) * r, y, Mathf.Sin(angle) * r);
            }
            return result;
        }

        // The least and most a triangle's directions grew: the singular values of its flat map from authored to fitted.
        private static void Stretch(Vector3[] a, Vector3[] f, int[] tris, int t, out float least, out float most)
        {
            int i = tris[t * 3], j = tris[t * 3 + 1], k = tris[t * 3 + 2];
            Vector3 u = a[j] - a[i], v = a[k] - a[i], x = f[j] - f[i], y = f[k] - f[i];
            float ux = u.magnitude, vx = Vector3.Dot(v, u) / ux, vy = Vector3.Cross(u, v).magnitude / ux;
            Vector3 c0 = x / ux, c1 = (y - c0 * vx) / vy;
            float p = c0.sqrMagnitude, q = c1.sqrMagnitude, r = Vector3.Dot(c0, c1);
            float root = Mathf.Sqrt((p - q) * (p - q) * .25f + r * r);
            most = Mathf.Sqrt((p + q) * .5f + root);
            least = Mathf.Sqrt(Mathf.Max(0f, (p + q) * .5f - root));
        }

        /// <summary>The worst spots close up in one picture: above as authored on its own body, below as refitted.</summary>
        public static void Draw(string path, Result result, Mesh sourceBody, Mesh authored, Mesh body, Mesh fitted, int most = 6)
        {
            const int size = 420;
            var spots = result.spots.Where(s => s.weight >= .3f).Take(most).ToList();
            if (spots.Count == 0) { File.Delete(path); return; }
            var sheet = new Texture2D(size * spots.Count, size * 2, TextureFormat.RGB24, false);
            var preview = new UnityEditor.PreviewRenderUtility();
            var skin = new Material(Shader.Find("Standard")) { color = new Color(.95f, .55f, .35f) };
            var cloth = new Material(Shader.Find("Standard")) { color = new Color(.35f, .75f, .85f) };
            try
            {
                skin.SetFloat("_Glossiness", .1f); cloth.SetFloat("_Glossiness", .25f);
                preview.camera.orthographic = true; preview.camera.clearFlags = CameraClearFlags.SolidColor;
                preview.camera.backgroundColor = new Color(.11f, .12f, .14f); preview.ambientColor = new Color(.6f, .6f, .6f);
                preview.camera.orthographicSize = .09f; preview.camera.nearClipPlane = .01f; preview.camera.farClipPlane = 6f;
                preview.lights[0].intensity = 1.3f; preview.lights[1].intensity = .5f;
                for (int s = 0; s < spots.Count; s++)
                    for (int row = 0; row < 2; row++)
                    {
                        var at = row == 0 ? spots[s].at : spots[s].authoredAt;
                        preview.camera.transform.position = at + spots[s].from * 3f;
                        preview.camera.transform.LookAt(at, Mathf.Abs(spots[s].from.y) > .9f ? Vector3.forward : Vector3.up);
                        preview.lights[0].transform.rotation = preview.camera.transform.rotation * Quaternion.Euler(35, -40, 0);
                        preview.lights[1].transform.rotation = preview.camera.transform.rotation * Quaternion.Euler(-20, 60, 0);
                        preview.BeginPreview(new Rect(0, 0, size, size), GUIStyle.none);
                        Mesh b = row == 0 ? body : sourceBody, c = row == 0 ? fitted : authored;
                        for (int i = 0; i < b.subMeshCount; i++) preview.DrawMesh(b, Matrix4x4.identity, skin, i);
                        for (int i = 0; i < c.subMeshCount; i++) preview.DrawMesh(c, Matrix4x4.identity, cloth, i);
                        preview.Render(true);
                        var render = (RenderTexture)preview.EndPreview();
                        var previous = RenderTexture.active;
                        RenderTexture.active = render;
                        sheet.ReadPixels(new Rect(0, 0, size, size), size * s, size * row);
                        RenderTexture.active = previous;
                    }
                sheet.Apply();
                File.WriteAllBytes(path, sheet.EncodeToPNG());
            }
            finally { preview.Cleanup(); Object.DestroyImmediate(skin); Object.DestroyImmediate(cloth); Object.DestroyImmediate(sheet); }
        }
    }
}
