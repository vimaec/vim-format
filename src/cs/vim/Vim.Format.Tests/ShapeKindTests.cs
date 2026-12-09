using System.IO;
using System.Linq;
using NUnit.Framework;
using Vim.Format.ObjectModel;
using Vim.Format.SceneBuilder;
using Vim.LinqArray;
using Vim.Math3d;
using Vim.Util.Tests;

namespace Vim.Format.Tests
{
    /// <summary>
    /// Object model 5.8.0: Shape.Kind (what a polyline draws) round-trips through a VIM file,
    /// and the polyline points stay in the G3D shape buffers in Shape row order.
    /// </summary>
    [TestFixture]
    public static class ShapeKindTests
    {
        [Test]
        public static void TestShapeKindRoundTrip()
        {
            var ctx = new CallerTestContext();
            var dir = ctx.PrepareDirectory();

            var store = new ObjectModelStore();
            var omb = store.ObjectModelBuilder;

            var bimDocument = new BimDocument { Name = "Model lines", Title = "Model lines" };
            var bimDocumentElement = omb.ElementBuilder.Add(bimDocument.CreateParameterHolderElement()).Entity;
            bimDocument._Element.Index = bimDocumentElement.Index;
            omb.BimDocumentBuilder.Add(bimDocument);

            // A chair drawn only with model lines: no triangles, two polylines.
            var chair = omb.ElementBuilder.Add(new Element { Id = 30, Name = "Chair (lines only)", UniqueId = "chair" }).Entity;

            store.Shapes.Add(new DocumentBuilder.Shape { Vertices = new[] { new Vector3(0, 0, 0), new Vector3(2, 0, 0), new Vector3(2, 2, 0), new Vector3(0, 2, 0), new Vector3(0, 0, 0) }.ToList(), Color = new Vector4(0, 0, 0, 1), Width = 1 });
            omb.ShapeBuilder.AddUntracked(new Shape { _Element = { Index = chair.Index }, Kind = (int) ShapeKind.ModelCurve });
            store.Shapes.Add(new DocumentBuilder.Shape { Vertices = new[] { new Vector3(0, 2, 0), new Vector3(0, 2, 3) }.ToList(), Color = new Vector4(0, 0, 0, 1), Width = 1 });
            omb.ShapeBuilder.AddUntracked(new Shape { _Element = { Index = chair.Index }, Kind = (int) ShapeKind.ModelCurve });

            var path = Path.Combine(dir, "model-lines.vim");
            store.ToDocumentBuilder(nameof(ShapeKindTests), "0.0.0").Write(path);

            var vim = VimScene.LoadVim(path);
            vim.Validate();
            var dm = vim.DocumentModel;

            Assert.AreEqual(SchemaVersion.Current.ToString(), vim.Document.Header.Schema.ToString());
            Assert.AreEqual(2, dm.NumShape);
            Assert.AreEqual(ShapeKind.ModelCurve, dm.GetShape(0).GetKind());
            Assert.AreEqual(ShapeKind.ModelCurve, dm.GetShape(1).GetKind());
            Assert.AreEqual("chair", dm.GetShape(1).Element.UniqueId);

            var g = vim.Document.Geometry;
            Assert.AreEqual(2, g.ShapeVertexOffsets.Count);
            Assert.AreEqual(7, g.ShapeVertices.Count);
            Assert.AreEqual(5, g.ShapeVertexOffsets[1]);
            Assert.AreEqual(new Vector3(0, 2, 3), g.ShapeVertices[6]);
        }
    }
}
