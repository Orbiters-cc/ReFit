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
            var (cloth, elastic) = Elastic(.02f);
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

        private static Vector3[] Fit(MeshSnapshot source, MeshSnapshot cloth, MeshSnapshot target, bool resized, out ReFitClothFit fit)
        {
            var index = source.Index();
            var bindings = new SurfaceBinding[cloth.GroupCount];
            for (int g = 0; g < bindings.Length; g++)
            {
                var hit = index.ClosestPoint(cloth.worldVertices[cloth.groupRep[g]], .1f);
                bindings[g] = new SurfaceBinding { valid = true, triangle = hit.TriangleOrNone, bary = hit.Bary, point = hit.Position, distance = hit.Distance };
            }
            fit = new ReFitClothFit(cloth, bindings, source, null, CancellationToken.None) { resized = resized };
            // The spheres share their triangles: each source vertex lies on the target's own.
            var registration = source == target ? ReFitBodyRegistration.OntoItself(source)
                : ReFitBodyRegistration.OntoItself(source).Carried(source, index, target.worldVertices.Select((p, v) => p - source.worldVertices[v]).ToArray(), target);
            return fit.Fit(source, null, registration, target, target.Index(), null, null, null, null);
        }

        private static (MeshSnapshot cloth, ReFitElasticCloth elastic) Elastic(float trust)
        {
            var cloth = Shell(Vector3.zero, Radius, 24, 48);
            var triangles = cloth.triangles.Select(v => cloth.groupOfVertex[v]).ToArray();
            return (cloth, new ReFitElasticCloth(Fitted(cloth, new Vector3[cloth.GroupCount]), triangles, cloth.groupAdjacency,
                Enumerable.Repeat(trust, cloth.GroupCount).ToArray(), new List<ReFitElasticCloth.Tie>()));
        }

        private static Vector3 Moved(double[] move, int g) => new Vector3((float)move[3 * g], (float)move[3 * g + 1], (float)move[3 * g + 2]);

        private static Vector3[] Fitted(MeshSnapshot cloth, Vector3[] deltas) =>
            Enumerable.Range(0, cloth.GroupCount).Select(g => cloth.worldVertices[cloth.groupRep[g]] + deltas[g]).ToArray();

        private static MeshSnapshot Shell(Vector3 center, float radius, int rings, int segments)
        {
            var (vertices, triangles) = ReFitDeclipTests.Sphere(center, radius, rings, segments);
            return MeshSnapshot.FromWorld(vertices, triangles, true);
        }
    }
}
