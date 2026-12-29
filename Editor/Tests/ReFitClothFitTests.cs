using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using Orbiters.Toolkit.Meshes;

namespace Orbiters.ReFit.Editor.Tests
{
    /// <summary>
    /// The elastic clothing (<see cref="ReFitElasticCloth"/>) and the fit built on it (<see cref="ReFitClothFit"/>) on spheres:
    /// a shell around a body that grows, around the body it was made for, sunk into it, and following a body shape.
    /// </summary>
    public sealed class ReFitClothFitTests
    {
        private const float Radius = .1f, Room = .003f;

        [Test]
        public void AMoveAskedOfAllTheFabricIsTakenExactly()
        {
            var (cloth, elastic) = Elastic(1f);
            var wish = Enumerable.Repeat(new Vector3(.01f, -.02f, .03f), cloth.GroupCount).ToArray();
            var move = new double[cloth.GroupCount * 3];
            elastic.Solve(move, wish, new List<ReFitElasticCloth.Contact>(), 300);
            for (int g = 0; g < cloth.GroupCount; g++)
                Assert.That((Moved(move, g) - wish[g]).magnitude, Is.LessThan(1e-5f));
        }

        [Test]
        public void OnePushedPointTakesTheFabricAroundItAlong()
        {
            var (cloth, elastic) = Elastic(.5f);
            int pushed = cloth.groupOfVertex[1 + 11 * 48];
            var normal = cloth.worldVertices[cloth.groupRep[pushed]].normalized;
            var contact = new ReFitElasticCloth.Contact
            {
                a = pushed, b = pushed, c = pushed, bary = new Vector3(1f, 0f, 0f), normal = normal, amount = .01f, weight = 1f,
            };
            var move = new double[cloth.GroupCount * 3];
            elastic.Solve(move, new Vector3[cloth.GroupCount], new List<ReFitElasticCloth.Contact> { contact }, 2000, 1e-8);
            Assert.That(Vector3.Dot(Moved(move, pushed), normal), Is.EqualTo(.01f).Within(.0005f), "The point comes out as asked.");
            foreach (int n in cloth.groupAdjacency[pushed])
                Assert.That(Vector3.Dot(Moved(move, n), normal), Is.GreaterThan(.008f), "Its neighbours come along: no spike.");
            int far = Enumerable.Range(0, cloth.GroupCount).OrderBy(g => Vector3.Dot(cloth.worldVertices[cloth.groupRep[g]], normal)).First();
            Assert.That(Moved(move, far).magnitude, Is.LessThan(.002f), "The far side stays.");
        }

        [Test]
        public static void ReusedWorkspaceDiscardsContactsAndResiduals()
        {
            var (cloth, elastic) = Elastic(.4f);
            var wish = new Vector3[cloth.GroupCount];
            wish[0] = Vector3.up * .01f;
            var scratch = new ReFitElasticCloth.Workspace(wish);
            var move = new double[cloth.GroupCount * 3];
            var contacts = new List<ReFitElasticCloth.Contact>();
            for (int i = 0; i < 12; i++)
                contacts.Add(new ReFitElasticCloth.Contact { a = i, b = i, c = i, normal = Vector3.forward,
                    bary = Vector3.right, weight = .7f, amount = .02f });
            foreach (int count in new[] { 12, 3, 0 })
            {
                contacts.RemoveRange(count, contacts.Count - count);
                var fresh = (double[])move.Clone();
                int expected = elastic.Solve(fresh, wish, contacts, 25);
                Assert.AreEqual(expected, elastic.Solve(move, scratch, contacts, 25));
                CollectionAssert.AreEqual(fresh, move);
            }
        }

        [Test]
        public void TheSolveGivesTheSameBitsEveryTime()
        {
            var body = Shell(Vector3.zero, Radius, 24, 48);
            var target = Shell(Vector3.zero, Radius * 1.3f, 24, 48);
            var first = Fit(body, Shell(Vector3.zero, Radius + Room, 32, 64), target, false, out _);
            var second = Fit(body, Shell(Vector3.zero, Radius + Room, 32, 64), target, false, out _);
            for (int g = 0; g < first.Length; g++)
                Assert.That(first[g].x == second[g].x && first[g].y == second[g].y && first[g].z == second[g].z, $"Group {g} differs between two runs.");
        }

        [Test]
        public void OnTheBodyItWasMadeForItStaysAsMade()
        {
            var body = Shell(Vector3.zero, Radius, 24, 48);
            // Its -x side presses 2 mm into the body, as made.
            var cloth = Shell(new Vector3(.004f, 0f, 0f), Radius + .002f, 32, 64);
            var fit = Fit(body, cloth, body, false, out _);
            Assert.That(fit.Max(m => m.magnitude), Is.LessThan(1e-5f));
        }

        [Test]
        public void AShapeCarriesClothingAlreadyOnTheBody()
        {
            var body = Shell(Vector3.zero, Radius, 24, 48);
            // Its -x side presses 2 mm into the body, as worn.
            var cloth = Shell(new Vector3(.004f, 0f, 0f), Radius + .002f, 32, 64);
            var index = MeshSnapshot.BuildIndex(body);
            var rest = new ReFitClothFit(cloth, Bindings(cloth, body), body, null, CancellationToken.None);
            rest.Rest(null, body, null, index, null, null);
            rest.PrepareShapes(null, body, null);
            Assert.That(rest.Shape(body, new Vector3[body.worldVertices.Length], null, null, "still").Max(m => m.magnitude), Is.LessThan(1e-5f),
                "A shape moving nothing leaves it as worn.");
            var grown = body.worldVertices.Select(v => v * .3f).ToArray();
            var shaped = rest.Shape(body, grown, null, null, "grown");
            for (int g = 0; g < shaped.Length; g++)
            {
                var at = cloth.worldVertices[cloth.groupRep[g]];
                // The skin around each point is averaged, and lies denser towards the poles.
                Assert.That((shaped[g] - at.normalized * (Radius * .3f)).magnitude, Is.LessThan(.005f), "It moves with the skin.");
                // To the millimetre the solve counts as met.
                float worn = at.magnitude - Radius, height = (at + shaped[g]).magnitude - Radius * 1.3f;
                Assert.That(height, Is.GreaterThan(Mathf.Min(0f, worn) - .001f), "No part of it goes deeper than worn.");
                Assert.That(height, Is.LessThan(Mathf.Max(0f, worn) + .001f), "Where it was worn in the skin it comes out onto it at most.");
            }
        }

        [Test]
        public void OverALargerBodyItKeepsItsRoom()
        {
            var body = Shell(Vector3.zero, Radius, 24, 48);
            var target = Shell(Vector3.zero, Radius * 1.3f, 24, 48);
            var cloth = Shell(Vector3.zero, Radius + Room, 32, 64);
            var radii = Fitted(cloth, Fit(body, cloth, target, false, out _)).Select(p => p.magnitude).ToArray();
            Assert.That(radii.Min(), Is.GreaterThan(Radius * 1.3f + Room - .001f));
            Assert.That(radii.Max(), Is.LessThan(Radius * 1.3f + Room + .002f));
        }

        [Test]
        public void OverASmallerBodyItKeepsNoMoreThanItsRoom()
        {
            var body = Shell(Vector3.zero, Radius, 24, 48);
            var target = Shell(Vector3.zero, Radius * .7f, 24, 48);
            var cloth = Shell(Vector3.zero, Radius + Room, 32, 64);
            var radii = Fitted(cloth, Fit(body, cloth, target, false, out _)).Select(p => p.magnitude).ToArray();
            Assert.That(radii.Min(), Is.GreaterThan(Radius * .7f));
            Assert.That(radii.Max(), Is.LessThan(Radius * .7f + Room + .003f), "It stands no farther off the smaller body.");
        }

        [Test]
        public void TightnessTakesTheFabricInOrOutOnly()
        {
            var body = Shell(Vector3.zero, Radius, 24, 48);
            var target = Shell(Vector3.zero, Radius * 1.3f, 24, 48);
            Vector3[] At(float room, float? tightness)
            {
                var cloth = Shell(Vector3.zero, Radius + room, 32, 64);
                var fit = new ReFitClothFit(cloth, Bindings(cloth, body), body, null, CancellationToken.None);
                if (tightness.HasValue) fit.tightness = tightness.Value;
                return Fitted(cloth, fit.Fit(body, null, Laid(body, target), target, target.Index(), null, null, null, null));
            }
            float Room(float room, float tightness)
            {
                var rooms = At(room, tightness).Select(p => p.magnitude - Radius * 1.3f).OrderBy(r => r).ToArray();
                Assert.That(rooms[0], Is.GreaterThan(0f), "Never through the skin.");
                Assert.That(rooms[rooms.Length - 1] - rooms[0], Is.LessThan(.004f), "Evenly all around.");
                return rooms[rooms.Length / 2];
            }
            CollectionAssert.AreEqual(At(.012f, null), At(.012f, .5f), "Balanced is the fit as made, bit for bit.");
            foreach (float made in new[] { Radius * .03f, .012f, .03f })
            {
                float loose = Room(made, 0f), balanced = Room(made, .5f), snug = Room(made, .9f), snuggest = Room(made, 1f);
                Assert.That(loose, Is.GreaterThan(balanced + .003f));
                Assert.That(snug, Is.LessThan(made < .01f ? balanced + .0005f : balanced - .003f));
                Assert.That(snuggest, Is.LessThan(snug + .0005f));
            }
            Assert.That(Room(.03f, 1f), Is.GreaterThan(Room(.012f, 1f)), "What lay over other fabric still does.");
        }

        [Test]
        public void ClothingResizedIntoTheBodyGoesAroundIt()
        {
            var body = Shell(Vector3.zero, Radius, 24, 48);
            // Its -x side lies 8 mm in the body, its +x side 8 mm out.
            var cloth = Shell(new Vector3(.008f, 0f, 0f), Radius, 32, 64);
            var fitted = Fitted(cloth, Fit(body, cloth, body, true, out _));
            Assert.That(fitted.Min(p => p.magnitude), Is.GreaterThan(Radius), "Nothing is left in the body.");
            for (int g = 0; g < cloth.GroupCount; g++)
                foreach (int n in cloth.groupAdjacency[g])
                {
                    float was = (cloth.worldVertices[cloth.groupRep[g]] - cloth.worldVertices[cloth.groupRep[n]]).magnitude;
                    Assert.That((fitted[g] - fitted[n]).magnitude / was, Is.LessThan(1.25f), "The fabric is not stretched at the edge of the part pushed out.");
                }
        }

        [Test]
        public void ABodyShapeLiftsTheFabricOverItOnly()
        {
            var body = Shell(Vector3.zero, Radius, 32, 64);
            var cloth = Shell(Vector3.zero, Radius + Room, 32, 64);
            var fit = Fit(body, cloth, body, false, out var cloths);
            cloths.PrepareShapes(fit, body, null);
            // A bump of 2 cm on the +x side.
            var shape = body.worldVertices.Select(p => p.normalized * (.02f * Mathf.Clamp01((p.x / Radius - .5f) * 2f))).ToArray();
            var move = cloths.Shape(body, shape, null, null, "bump");
            for (int g = 0; g < cloth.GroupCount; g++)
            {
                var p = cloth.worldVertices[cloth.groupRep[g]];
                float bump = .02f * Mathf.Clamp01((p.normalized.x - .5f) * 2f);
                Assert.That((p + move[g]).magnitude, Is.GreaterThan(Radius + bump), "The fabric lies over the bump.");
                if (p.normalized.x < 0f) Assert.That(move[g].magnitude, Is.LessThan(.003f), "The far side stays.");
            }
        }

        [Test]
        public void ABodyShapeSinkingTheSkinTakesTheFabricAlong()
        {
            var body = Shell(Vector3.zero, Radius, 32, 64);
            var cloth = Shell(Vector3.zero, Radius + Room, 32, 64);
            var cloths = new ReFitClothFit(cloth, Bindings(cloth, body), body, null, CancellationToken.None);
            cloths.Rest(null, body, null, body.Index(), null, null);
            cloths.PrepareShapes(null, body, null);
            // A dent of 2 cm on the +x side.
            float Dent(Vector3 p) => .02f * Mathf.Exp(-(p.y * p.y + p.z * p.z) / .004f) * Mathf.Clamp01(p.x / Radius * 2f);
            var move = cloths.Shape(body, body.worldVertices.Select(p => p.normalized * -Dent(p)).ToArray(), null, null, "dent");
            for (int g = 0; g < cloth.GroupCount; g++)
            {
                var p = cloth.worldVertices[cloth.groupRep[g]];
                Assert.That((p + move[g]).magnitude - (Radius - Dent(p.normalized * Radius)), Is.LessThan(Room + .006f), "The fabric lies in the dent.");
            }
        }

        [Test]
        public void AStripHangingOffTheClothingFollowsItIntoABodyShape()
        {
            var body = Shell(Vector3.zero, Radius, 32, 64);
            var under = Sphere(Vector3.zero, Radius + Room, 32, 64);
            var strip = Sphere(Vector3.zero, Radius + .07f, 32, 64);
            // Of the outer sphere, the triangles around the +x side only, 4 cm wide.
            var hanging = Enumerable.Range(0, strip.triangles.Length / 3).Select(t => strip.triangles.Skip(t * 3).Take(3).ToArray())
                .Where(t => t.All(v => strip.vertices[v].x > .08f && Mathf.Abs(strip.vertices[v].z) < .02f)).SelectMany(t => t);
            var cloth = MeshSnapshot.FromWorld(under.vertices.Concat(strip.vertices).ToArray(), under.triangles.Concat(hanging.Select(v => v + under.vertices.Length)).ToArray(), true);
            var cloths = new ReFitClothFit(cloth, Bindings(cloth, body), body, null, CancellationToken.None);
            cloths.Rest(null, body, null, body.Index(), null, null);
            cloths.PrepareShapes(null, body, null);
            var move = cloths.Shape(body, body.worldVertices.Select(p => p.y > 0f ? Vector3.right * .05f : Vector3.zero).ToArray(), null, null, "step");
            for (int v = 0; v < strip.vertices.Length; v++)
            {
                if (!(strip.vertices[v].x > .085f && Mathf.Abs(strip.vertices[v].z) < .015f)) continue;
                var off = move[cloth.groupOfVertex[under.vertices.Length + v]] - move[cloth.groupOfVertex[v]];
                Assert.That(off.magnitude, Is.LessThan(.009f), "The strip goes with the clothing under it.");
            }
        }

        [Test]
        public void ANarrowBodyShapeStaysUnderCoarseFabric()
        {
            foreach (float size in new[] { 1f, 1.7f }) NarrowBodyShapeStaysUnder(Sized(Sheet(33, 0f), size), Sized(Sheet(7, .005f), size), size);
        }

        private static MeshSnapshot Sized(MeshSnapshot sheet, float size) => MeshSnapshot.FromWorld(sheet.worldVertices.Select(p => p * size).ToArray(), sheet.triangles, true);

        private static void NarrowBodyShapeStaysUnder(MeshSnapshot body, MeshSnapshot cloth, float size)
        {
            var cloths = new ReFitClothFit(cloth, Bindings(cloth, body), body, null, CancellationToken.None);
            cloths.Rest(null, body, null, body.Index(), null, null);
            cloths.PrepareShapes(null, body, null);
            // A peak of 28 mm between the fabric's points, 5 cm apart.
            var shape = body.worldVertices.Select(p => Vector3.forward * size * Peak(p / size, .028f)).ToArray();
            var move = cloths.Shape(body, shape, null, null, "peak");
            foreach (float weight in new[] { .25f, .5f, 1f, 2f })
                Assert.That(LeastRoomOver(body.worldVertices.Select((p, v) => p + shape[v] * weight), Fitted(cloth, move.Select(m => m * weight).ToArray()), cloth),
                    Is.GreaterThan(.0005f), $"At {weight} it stays under the fabric, {size} times the size.");
        }

        [Test]
        public void ResizedClothingGoesOverANarrowPeakThroughIt()
        {
            var flat = Sheet(33, 0f);
            var body = MeshSnapshot.FromWorld(flat.worldVertices.Select(p => p + Vector3.forward * Peak(p, .025f)).ToArray(), flat.triangles, true);
            var cloth = Sheet(7, .005f);
            Assert.That(LeastRoomOver(body.worldVertices, Fitted(cloth, Fit(body, cloth, body, true, out _)), cloth), Is.GreaterThan(-.0001f));
        }

        [Test]
        public void AShortSpikeGoesUnderTheFabricALongOneThroughIt()
        {
            var flat = Sheet(65, 0f);
            var cloth = Sheet(7, .005f);
            float Out(float height)
            {
                var body = MeshSnapshot.FromWorld(flat.worldVertices.Select(p => p + Vector3.forward * Peak(p, height, .000032f)).ToArray(), flat.triangles, true);
                return -LeastRoomOver(body.worldVertices, Fitted(cloth, Fit(flat, cloth, body, false, out _)), cloth);
            }
            Assert.That(Out(.02f), Is.LessThan(.0015f), "It goes over a short one, which it was not made over.");
            Assert.That(Out(.06f), Is.GreaterThan(.04f), "A long one comes through whole.");
        }

        // Production report (ReFit 0.9.0): one vertex of 56,999 measured 67 mm through the clothing, and the fit was reported.
        [Test]
        public void OneOrTwoVerticesThroughTheFabricAreNotSkinShowing()
        {
            Assert.That(ReFitClothFit.ShownDepth(new[] { 0f, .067f, 0f, 0f }), Is.Zero, "one");
            Assert.That(ReFitClothFit.ShownDepth(new[] { 0f, .067f, .06f, .002f }), Is.Zero, "two, and one as deep as is never counted");
            Assert.That(ReFitClothFit.ShownDepth(new[] { .045f, .067f, .06f, .01f }), Is.EqualTo(.045f), "as deep as three are");
        }

        [Test]
        public void SkinABodyShapePushesThroughTheFabricIsStillReported()
        {
            var flat = Sheet(65, 0f);
            var cloth = Sheet(7, .005f);
            var fit = new ReFitClothFit(cloth, Bindings(cloth, flat), flat, null, CancellationToken.None);
            fit.PrepareShapes(fit.Fit(flat, null, Laid(flat, flat), flat, flat.Index(), null, null, null, null), flat, null);
            // Too steep for so coarse a fabric: dozens of points of skin come through it, up to 23 mm.
            var report = new ReFitReport();
            fit.Shape(flat, flat.worldVertices.Select(p => Vector3.forward * Peak(p, .05f, .0005f)).ToArray(), null, report, "Peak");
            Assert.That(report.messages.Single(m => m.code == "cloth-fit-limited").inside, Is.GreaterThan(.02f));
        }

        [Test]
        public void ALowTipOfAPartLyingOverTheFabricGoesUnderIt()
        {
            // A mane lies over the fabric but for a hand's width, where it lies on the skin under it; there the target's has a tip.
            var middle = new Vector3(.025f, .425f, 0f);
            float Off(Vector3 p) => new Vector2(p.x - middle.x, p.y - middle.y).magnitude;
            var body = Sheet(97, 0f);
            MeshSnapshot Maned(float tip)
            {
                var mane = Sheet(65, 0f).worldVertices.Select(p => middle + (p - new Vector3(0f, .45f, 0f)) * .7f).Select(p => p + Vector3.forward * (Mathf.Lerp(.0005f, .02f, (Off(p) - .045f) / .02f) + Peak(p, tip, .00006f)));
                return MeshSnapshot.FromWorld(body.worldVertices.Concat(mane).ToArray(), body.triangles.Concat(Sheet(65, 0f).triangles.Select(v => v + body.worldVertices.Length)).ToArray(), true);
            }
            var (source, target) = (Maned(0f), Maned(.012f));
            var cloth = Sheet(33, .005f);
            var fitted = Fitted(cloth, Fit(source, cloth, target, true, out _));
            Assert.That(LeastRoomOver(target.worldVertices.Skip(body.worldVertices.Length).Where(p => Off(p) < .02f), fitted, cloth), Is.GreaterThan(-.0005f), "The tip is under the fabric.");
            Assert.That(fitted.Where(p => Off(p) > .075f && Off(p) < .1f).Max(p => p.z), Is.LessThan(.02f), "The rest of the mane still lies over it.");
        }

        [Test]
        public void ASmallPartLyingOnTheFabricStaysOverIt()
        {
            var body = Sheet(97, 0f);
            var tuft = Sheet(17, 0f);
            // 5 cm wide, 7 mm over the fabric all over.
            var worn = MeshSnapshot.FromWorld(body.worldVertices.Concat(tuft.worldVertices.Select(p => new Vector3(.025f, .425f, .012f) + (p - new Vector3(0f, .45f, 0f)) * .17f)).ToArray(),
                body.triangles.Concat(tuft.triangles.Select(v => v + body.worldVertices.Length)).ToArray(), true);
            var cloth = Sheet(33, .005f);
            var fitted = Fitted(cloth, Fit(worn, cloth, worn, true, out _));
            Assert.That(fitted.Max(p => p.z), Is.LessThan(.0115f));
        }

        private static float Peak(Vector3 p, float height, float width = .00018f) => height * Mathf.Exp(-((p.x - .025f) * (p.x - .025f) + (p.y - .425f) * (p.y - .425f)) / width);

        private static float LeastRoomOver(IEnumerable<Vector3> skin, Vector3[] fitted, MeshSnapshot cloth)
        {
            var surface = MeshSnapshot.FromWorld(fitted, cloth.triangles.Select(v => cloth.groupOfVertex[v]).ToArray(), false);
            surface.CacheFaceNormals();
            var index = MeshSnapshot.BuildIndex(surface);
            return skin.Min(p =>
            {
                var hit = index.ClosestPoint(p, .1f);
                return Vector3.Dot(hit.Position - p, surface.FaceNormal(hit.TriangleOrNone));
            });
        }

        // A flat sheet of 30 cm facing +z, count points a side.
        private static MeshSnapshot Sheet(int count, float z)
        {
            var triangles = new List<int>();
            for (int y = 0; y + 1 < count; y++)
                for (int x = 0, i = y * count; x + 1 < count; x++, i++) triangles.AddRange(new[] { i, i + 1, i + count, i + 1, i + count + 1, i + count });
            return MeshSnapshot.FromWorld(Enumerable.Range(0, count * count).Select(i => new Vector3(-.15f + .3f * (i % count) / (count - 1), .3f + .3f * (i / count) / (count - 1), z)).ToArray(),
                triangles.ToArray(), true);
        }

        private static Vector3[] Fit(MeshSnapshot source, MeshSnapshot cloth, MeshSnapshot target, bool resized, out ReFitClothFit fit)
        {
            fit = new ReFitClothFit(cloth, Bindings(cloth, source), source, null, CancellationToken.None) { resized = resized };
            return fit.Fit(source, null, Laid(source, target), target, target.Index(), null, null, null, null);
        }

        // The bodies share their triangles: each source vertex lies on the target's own.
        internal static ReFitBodyRegistration Laid(MeshSnapshot source, MeshSnapshot target) => source == target ? ReFitBodyRegistration.OntoItself(source)
            : ReFitBodyRegistration.OntoItself(source).Carried(source, source.Index(), target.worldVertices.Select((p, v) => p - source.worldVertices[v]).ToArray(), target);

        internal static SurfaceBinding[] Bindings(MeshSnapshot cloth, MeshSnapshot body)
        {
            var index = body.Index();
            return Enumerable.Range(0, cloth.GroupCount).Select(g =>
            {
                var hit = index.ClosestPoint(cloth.worldVertices[cloth.groupRep[g]], .1f);
                return new SurfaceBinding { valid = true, triangle = hit.TriangleOrNone, bary = hit.Bary, point = hit.Position, distance = hit.Distance };
            }).ToArray();
        }

        private static (MeshSnapshot cloth, ReFitElasticCloth elastic) Elastic(float trust)
        {
            var cloth = Shell(Vector3.zero, Radius, 24, 48);
            var triangles = cloth.triangles.Select(v => cloth.groupOfVertex[v]).ToArray();
            return (cloth, new ReFitElasticCloth(Fitted(cloth, new Vector3[cloth.GroupCount]), triangles, cloth.groupAdjacency,
                Enumerable.Repeat(trust, cloth.GroupCount).ToArray(), new List<ReFitElasticCloth.Tie>(), .03));
        }

        private static Vector3 Moved(double[] move, int g) => new Vector3((float)move[3 * g], (float)move[3 * g + 1], (float)move[3 * g + 2]);

        private static Vector3[] Fitted(MeshSnapshot cloth, Vector3[] deltas) =>
            Enumerable.Range(0, cloth.GroupCount).Select(g => cloth.worldVertices[cloth.groupRep[g]] + deltas[g]).ToArray();

        private static MeshSnapshot Shell(Vector3 center, float radius, int rings, int segments)
        {
            var (vertices, triangles) = Sphere(center, radius, rings, segments);
            return MeshSnapshot.FromWorld(vertices, triangles, true);
        }

        // A closed UV sphere, its poles and seam shared, its faces turned outwards.
        private static (Vector3[] vertices, int[] triangles) Sphere(Vector3 center, float radius, int rings, int segments)
        {
            var vertices = new List<Vector3> { center + Vector3.up * radius };
            for (int r = 1; r < rings; r++)
            {
                float theta = Mathf.PI * r / rings;
                for (int s = 0; s < segments; s++)
                {
                    float phi = 2f * Mathf.PI * s / segments;
                    vertices.Add(center + radius * new Vector3(Mathf.Sin(theta) * Mathf.Cos(phi), Mathf.Cos(theta), Mathf.Sin(theta) * Mathf.Sin(phi)));
                }
            }
            vertices.Add(center + Vector3.down * radius);
            int south = vertices.Count - 1;
            int Ring(int r, int s) => 1 + (r - 1) * segments + (s % segments);
            var triangles = new List<int>();
            void Face(int a, int b, int c)
            {
                var middle = (vertices[a] + vertices[b] + vertices[c]) / 3f - center;
                bool outward = Vector3.Dot(Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]), middle) > 0f;
                triangles.AddRange(outward ? new[] { a, b, c } : new[] { a, c, b });
            }
            for (int s = 0; s < segments; s++)
            {
                Face(0, Ring(1, s), Ring(1, s + 1));
                Face(south, Ring(rings - 1, s), Ring(rings - 1, s + 1));
                for (int r = 1; r < rings - 1; r++)
                {
                    Face(Ring(r, s), Ring(r + 1, s), Ring(r + 1, s + 1));
                    Face(Ring(r, s), Ring(r + 1, s + 1), Ring(r, s + 1));
                }
            }
            return (vertices.ToArray(), triangles.ToArray());
        }
    }
}
