using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Orbiters.Toolkit.Meshes;
using Unity.Burst;
using UnityEngine;

namespace Orbiters.ReFit
{
    internal sealed partial class ReFitClothFit
    {
        // Store occupied (x,y) columns with samples in ascending z-cell and insertion order.
        // This is the original grid walk order. It matters for the sums below MaxSamples.
        [BurstCompile]
        private static unsafe class SkinGrid
        {
            private struct Column { public int x, y, start, end; }
            private struct Entry { public int z, point; }
            private struct Sample { public int index; public float weight; }
            private struct Grid
            {
                public Column* table;
                public int mask;
                public Entry* entries;
                public Vector3* position, normal;
                public int* masks;
                public bool* under;
            }

            /// <summary>The compiled entry once, on this thread (see <see cref="ReFitRegistrationLoops.WarmUp"/>).</summary>
            public static void WarmUp() => SearchCompiled(default, default, 0, 0, 0, 0, null);

            private static int Hash(int x, int y) => unchecked(x * 73856093 ^ y * 19349663);

            public static void Gather(BodyPoints body, Vector3[] points, MeshBvh index, BodyRegion[] regions, int[][] ids, float[][] weights)
            {
                var columns = new Dictionary<(int, int), List<Entry>>();
                foreach (int k in body.visiblePoints)
                {
                    var cell = Vector3Int.FloorToInt(body.position[k] / BodyPoints.Cell);
                    var key = (cell.x, cell.y);
                    if (!columns.TryGetValue(key, out var list)) columns[key] = list = new List<Entry>();
                    list.Add(new Entry { point = k, z = cell.z });
                }
                var table = new Column[Mathf.NextPowerOfTwo(2 * columns.Count + 1)];
                var entries = new Entry[body.position.Length];
                int mask = table.Length - 1, start = 0;
                foreach (var column in columns)
                {
                    var (x, y) = column.Key;
                    int slot = Hash(x, y) & mask;
                    while (table[slot].end != 0) slot = (slot + 1) & mask;
                    var list = column.Value;
                    list.Sort((a, b) => a.z == b.z ? a.point.CompareTo(b.point) : a.z.CompareTo(b.z));
                    list.CopyTo(entries, start);
                    table[slot] = new Column { x = x, y = y, start = start, end = start + list.Count };
                    start += list.Count;
                }
                bool compiled = MeshBvh.QueriesCompiled;
                fixed (Column* t = table)
                fixed (Entry* e = entries)
                fixed (int* masks = body.mask)
                fixed (bool* under = body.under)
                fixed (Vector3* p = body.position, n = body.normal)
                {
                    var grid = new Grid { table = t, mask = mask, entries = e, masks = masks, under = under, position = p, normal = n };
                    if (compiled) SearchCompiled(grid, default, 0, 0, 0, 0, null);
                    Parallel.For(0, points.Length, g =>
                    {
                        var nearest = index.ClosestPoint(points[g], MaxReach);
                        float distance = nearest.Found ? nearest.Distance : MaxReach;
                        float spread = Mathf.Max(MinSpread, distance * SpreadPerDistance);
                        float reach = Mathf.Min(MaxReach, distance + spread * 2.5f);
                        int region = SurfaceBindingSolver.RegionMask(regions != null ? regions[g] : BodyRegion.Unknown);
                        Sample* found = stackalloc Sample[MaxSamples];
                        int count = compiled ? SearchCompiled(grid, points[g], distance, spread, reach, region, found)
                                             : Search(grid, points[g], distance, spread, reach, region, found);
                        if (count == 0 && nearest.Found)
                        {
                            int corner = body.NearestCorner(nearest.TriangleOrNone, nearest.Bary);
                            if (corner >= 0) found[count++] = new Sample { index = corner, weight = 1f };
                        }
                        float total = 0;
                        for (int k = 0; k < count; k++) total += found[k].weight;
                        var s = ids[g] = new int[count];
                        var w = weights[g] = new float[count];
                        for (int k = 0; k < count; k++)
                        {
                            s[k] = found[k].index;
                            w[k] = total > 0 ? found[k].weight / total : 0f;
                        }
                    });
                }
            }

            [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.Standard, CompileSynchronously = true)]
            private static int SearchCompiled(in Grid grid, in Vector3 point, float distance, float spread, float reach, int region, Sample* found) =>
                Search(grid, point, distance, spread, reach, region, found);

            private static int Search(in Grid grid, Vector3 point, float distance, float spread, float reach, int region, Sample* found)
            {
                if (found == null) return 0; // Synchronous compilation before the workers start.
                for (float radius = Mathf.Min(reach, distance + FirstShell); ; radius = Mathf.Min(reach, (float)(radius + ((double)radius - distance))))
                {
                    var min = Vector3Int.FloorToInt((point - Vector3.one * radius) / BodyPoints.Cell);
                    var max = Vector3Int.FloorToInt((point + Vector3.one * radius) / BodyPoints.Cell);
                    int count = 0;
                    bool covered = false;
                    for (int x = min.x; x <= max.x; x++)
                        for (int y = min.y; y <= max.y; y++)
                        {
                            int slot = Hash(x, y) & grid.mask;
                            var c = grid.table[slot];
                            while (c.end != 0 && (c.x != x || c.y != y)) c = grid.table[slot = (slot + 1) & grid.mask];
                            for (int j = c.start; j < c.end; j++)
                            {
                                var entry = grid.entries[j];
                                if (entry.z < min.z) continue;
                                if (entry.z > max.z) break;
                                int k = entry.point;
                                bool under = grid.under[k];
                                // Only covered skin can end an early shell. The final shell also accepts
                                // uncovered skin until the first covered sample supersedes all of it.
                                if (!under && (covered || radius < reach)) continue;
                                int mask = grid.masks[k];
                                if (region != 0 && mask != 0 && (region & mask) == 0) continue;
                                var offset = point - grid.position[k];
                                float d = ReFitSolverMath.Length(offset);
                                if (d > radius || ReFitSolverMath.Dot(grid.normal[k], offset) < -.25 * d) continue;
                                if (under && !covered) { count = 0; covered = true; }
                                float u = (float)(((double)d - distance) / spread);
                                var item = new Sample { index = k, weight = (float)Math.Exp((float)(-u * (double)u)) };
                                if (count < MaxSamples)
                                {
                                    found[count++] = item;
                                    if (count == MaxSamples)
                                        for (int i = 1; i < count; i++) Insert(found, i, found[i]);
                                }
                                else if (Before(item, found[count - 1])) Insert(found, count - 1, item);
                            }
                        }
                    if (!(radius < reach) || count == MaxSamples) return count; // A distance that is no number ends it too.
                }
            }

            private static bool Before(Sample a, Sample b) => a.weight == b.weight ? a.index < b.index : a.weight > b.weight;

            private static void Insert(Sample* found, int i, Sample item)
            {
                while (i > 0 && Before(item, found[i - 1])) { found[i] = found[i - 1]; i--; }
                found[i] = item;
            }
        }
    }
}
