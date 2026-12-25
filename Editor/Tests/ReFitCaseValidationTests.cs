using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Orbiters.ReFit.Editor.Tests
{
    /// <summary>The replays' own guard: clothing measured beside its body touches nothing, which once read as five perfect fits.</summary>
    public sealed class ReFitCaseValidationTests
    {
        private static Mesh Tube(float radius, float bottom, float top, Vector3 at)
        {
            var (vertices, triangles) = ReFitWeightTransferTests.Tube(radius, bottom, top, 40);
            var mesh = new Mesh { vertices = vertices.Select(p => p + at).ToArray(), triangles = triangles };
            mesh.RecalculateBounds();
            return mesh;
        }

        [Test]
        public void ClothingAwayFromItsBodyIsRefused()
        {
            var body = Tube(.1f, 0f, 1.8f, Vector3.zero);
            // Worn; a metre beside it; and one that touches it with its lower end only.
            var worn = Tube(.12f, .5f, 1.3f, Vector3.zero);
            var beside = Tube(.12f, .5f, 1.3f, Vector3.left);
            var touching = Tube(.12f, 1.7f, 2.5f, Vector3.zero);
            try
            {
                Assert.DoesNotThrow(() => ReFitCaseValidation.RequireWorn("worn", body, worn));
                foreach (var away in new[] { beside, touching })
                    Assert.That(Assert.Throws<InvalidOperationException>(() => ReFitCaseValidation.RequireWorn("away", body, away)).Message,
                        Does.Contain("not in the same place"));
            }
            finally { foreach (var mesh in new[] { body, worn, beside, touching }) Object.DestroyImmediate(mesh); }
        }
    }
}
