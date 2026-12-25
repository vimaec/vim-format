using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Vim.Format.Merge;
using Vim.Format.ObjectModel;
using Vim.Format.SceneBuilder;
using Vim.LinqArray;
using Vim.Math3d;
using Vim.Util.Tests;

namespace Vim.Format.Tests
{
    /// <summary>
    /// Object model 5.26.0: the shapes of the design options the exported 3D view does not show. Their instances have no mesh;
    /// DesignOptionShape names it, and every step which drops, merges or renumbers meshes keeps it on the same triangles.
    /// </summary>
    [TestFixture]
    public static class DesignOptionShapeTests
    {
        private const string Wall = "wall", Precast = "precast", Concrete = "concrete", Wood = "wood";

        /// <summary>The width of the triangle of each mesh, by which a test recognises it.</summary>
        private const float WallMesh = 1, OrphanMesh = 2, PanelMesh = 3, WoodMesh = 4;

        /// <summary>
        /// A wall of the main model and a precast panel (primary option), then - with the shapes - a concrete panel which shares the
        /// precast one's mesh and a wood one with its own. A mesh nothing uses sits before them, so the clean-up renumbers.
        /// </summary>
        private static string WriteModel(string dir, string name, bool withShapes)
        {
            var store = new ObjectModelStore();
            var omb = store.ObjectModelBuilder;

            var bimDocument = new BimDocument { Name = name, Title = name };
            bimDocument._Element.Index = omb.ElementBuilder.Add(bimDocument.CreateParameterHolderElement()).Entity.Index;
            omb.BimDocumentBuilder.Add(bimDocument);

            int AddElement(string uid, int option = -1)
                => omb.ElementBuilder.Add(new Element { Name = uid, UniqueId = uid, _BimDocument = { Index = 0 }, _DesignOption = { Index = option } }).Entity.Index;

            int AddMesh(float width, int material)
            {
                store.Meshes.Add(new DocumentBuilder.Mesh(
                    new List<Vector3> { new Vector3(0, 0, 0), new Vector3(width, 0, 0), new Vector3(0, 1, 0) },
                    new List<int> { 0, 1, 2 },
                    new List<int> { material }));
                return store.Meshes.Count - 1;
            }

            void AddInstance(int element, float x, int mesh)
            {
                omb.NodeBuilder.AddUntracked(new Node { _Element = { Index = element } });
                store.Instances.Add(new DocumentBuilder.Instance { Transform = Matrix4x4.CreateTranslation(x, 0, 0), MeshIndex = mesh, ParentIndex = -1 });
            }

            int AddMaterial(string uid)
                => omb.MaterialBuilder.AddUntracked(new Material { Name = uid, _Element = { Index = AddElement(uid) } }).Index;

            var set = omb.DesignOptionSetBuilder.AddUntracked(new DesignOptionSet { _Element = { Index = AddElement("Facade") } });
            int AddOption(string optionName, bool isPrimary)
                => omb.DesignOptionBuilder.AddUntracked(new DesignOption { IsPrimary = isPrimary, _DesignOptionSet = { Index = set.Index }, _Element = { Index = AddElement(optionName) } }).Index;

            var primary = AddOption("Precast option", true);
            var concrete = AddOption("Concrete option", false);
            var wood = AddOption("Wood option", false);
            var grey = AddMaterial("grey");
            var brown = AddMaterial("brown");

            var wallMesh = AddMesh(WallMesh, grey);
            AddMesh(OrphanMesh, grey);
            var panelMesh = AddMesh(PanelMesh, grey);
            AddInstance(AddElement(Wall), 0, wallMesh);
            AddInstance(AddElement(Precast, primary), 10, panelMesh);
            if (withShapes)
            {
                store.AddDesignOptionShape(AddElement(Concrete, concrete), concrete, Matrix4x4.CreateTranslation(20, 0, 0), panelMesh);
                store.AddDesignOptionShape(AddElement(Wood, wood), wood, Matrix4x4.CreateTranslation(30, 0, 0), AddMesh(WoodMesh, brown));
            }

            // As the exporter does: once before the rows per submesh, once before the document builder.
            store.TrimOrphanMeshes();
            var path = Path.Combine(dir, name + ".vim");
            store.TrimOrphanMeshes().ToDocumentBuilder(nameof(DesignOptionShapeTests), "0.0.0").Write(path);
            return path;
        }

        private static VimScene Load(string path)
        {
            var vim = VimScene.LoadVim(path);
            vim.Validate();
            return vim;
        }

        private static float WidthOf(VimScene vim, int mesh)
            => vim.Meshes[mesh].Vertices.ToEnumerable().Max(v => v.X);

        private static string MaterialOf(VimScene vim, int mesh)
            => vim.DocumentModel.GetMaterial(vim.Meshes[mesh].SubmeshMaterials[0]).Name;

        /// <summary>Every option still names its set.</summary>
        private static void AssertOptionsHaveTheirSet(VimScene vim, int options)
        {
            var list = vim.DocumentModel.DesignOptionList.ToEnumerable().ToArray();
            Assert.AreEqual(options, list.Length);
            Assert.IsTrue(list.All(o => o.DesignOptionSet?.Element?.Name == "Facade"));
        }

        /// <summary>The element, option, place, triangles and material of each shape of an option.</summary>
        private static string[] ShapesOf(VimScene vim)
        {
            var dm = vim.DocumentModel;
            return dm.DesignOptionShapeList.ToEnumerable().Select(s =>
            {
                var node = vim.VimNodes[s.Node.Index];
                Assert.AreEqual(-1, node.MeshIndex, "the instance of an option's shape has no mesh");
                Assert.AreEqual(0, (int)node.InstanceFlags, "and is not marked hidden");
                Assert.AreEqual(s.DesignOption.Index, s.Node.Element.DesignOption.Index);
                return $"{s.Node.Element.UniqueId}|{s.DesignOption.Element.Name}|{node.Transform.Translation.X}|{WidthOf(vim, s.MeshIndex)}|{MaterialOf(vim, s.MeshIndex)}";
            }).ToArray();
        }

        /// <summary>The element, place and triangles of what every reader draws.</summary>
        private static string[] DrawnIn(VimScene vim)
            => vim.VimNodes.ToEnumerable().Where(n => n.MeshIndex >= 0)
                .Select(n => $"{vim.DocumentModel.GetNode(n.NodeIndex).Element.UniqueId}|{n.Transform.Translation.X}|{WidthOf(vim, n.MeshIndex)}")
                .ToArray();

        private static readonly string[] ExpectedDrawn = { "wall|0|1", "precast|10|3" };
        private static readonly string[] ExpectedShapes = { "concrete|Concrete option|20|3|grey", "wood|Wood option|30|4|brown" };

        [Test]
        public static void TestShapesOfOptionsAreWrittenButNotDrawn()
        {
            var dir = new CallerTestContext().PrepareDirectory();
            var path = WriteModel(dir, "on", true);
            var on = Load(path);

            CollectionAssert.AreEqual(ExpectedDrawn, DrawnIn(on));
            CollectionAssert.AreEqual(ExpectedShapes, ShapesOf(on));
            Assert.AreEqual(3, on.Meshes.Count, "the mesh nothing uses is gone, the shared one is written once");
            CollectionAssert.AreEqual(new[] { 1, 2 }, on.DocumentModel.DesignOptionShapeList.ToEnumerable().Select(s => s.MeshIndex));

            // The options and their set.
            var dm = on.DocumentModel;
            Assert.AreEqual("Facade", dm.DesignOptionSetList.ToEnumerable().Single().Element.Name);
            AssertOptionsHaveTheirSet(on, 3);

            // An element of another option has no faces, as for any reader of the instances.
            var faces = new ElementGeometryMap(new FileInfo(path));
            foreach (var e in dm.ElementList.ToEnumerable())
                Assert.AreEqual(e.UniqueId == Wall || e.UniqueId == Precast ? 1 : 0, faces[e.Index].FaceCount, e.UniqueId);
        }

        [Test]
        public static void TestWithoutShapesTheFileIsAsBefore()
        {
            var dir = new CallerTestContext().PrepareDirectory();
            var off = Load(WriteModel(dir, "off", false));
            var on = Load(WriteModel(dir, "on", true));

            Assert.AreEqual(0, off.DocumentModel.NumDesignOptionShape);
            Assert.AreEqual(1, off.DocumentModel.NumDesignOptionSet);
            Assert.AreEqual(2, off.VimNodes.Count);
            Assert.AreEqual(2, off.Meshes.Count);
            CollectionAssert.AreEqual(ExpectedDrawn, DrawnIn(off));

            // The option only adds: the ordinary instances and meshes come first and keep their indices.
            var g0 = off.Document.Geometry;
            var g1 = on.Document.Geometry;
            CollectionAssert.AreEqual(g0.InstanceMeshes.ToArray(), g1.InstanceMeshes.ToArray().Take(2));
            CollectionAssert.AreEqual(g0.InstanceTransforms.ToArray(), g1.InstanceTransforms.ToArray().Take(2));
            CollectionAssert.AreEqual(g0.InstanceFlags.ToArray(), g1.InstanceFlags.ToArray().Take(2));
            CollectionAssert.AreEqual(g0.Vertices.ToArray(), g1.Vertices.ToArray().Take(g0.Vertices.Count));
            CollectionAssert.AreEqual(g0.Indices.ToArray(), g1.Indices.ToArray().Take(g0.Indices.Count));
        }

        [Test]
        public static void TestMergeKeepsTheShapesOfBothFiles()
        {
            var dir = new CallerTestContext().PrepareDirectory();
            var vims = new[] { "off", "first", "second" }.Select(n => Load(WriteModel(dir, n, n != "off"))).ToArray();

            var path = Path.Combine(dir, "merged.vim");
            MergeService.MergeVimScenes(new MergeConfigVimScenes(vims)).Write(path);
            var merged = Load(path);

            CollectionAssert.AreEqual(ExpectedDrawn.Concat(ExpectedDrawn).Concat(ExpectedDrawn), DrawnIn(merged));
            CollectionAssert.AreEqual(ExpectedShapes.Concat(ExpectedShapes), ShapesOf(merged));
            AssertOptionsHaveTheirSet(merged, 9);
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void TestTransformKeepsTheShapes(bool deduplicate)
        {
            var dir = new CallerTestContext(subDirComponents: deduplicate.ToString()).PrepareDirectory();
            var vim = Load(WriteModel(dir, "on", true));
            var service = new TransformService(nameof(DesignOptionShapeTests), "0.0.0");

            var allPath = Path.Combine(dir, "all.vim");
            service.Filter(vim, _ => true, deduplicate).Write(allPath);
            CollectionAssert.AreEqual(ExpectedDrawn, DrawnIn(Load(allPath)));
            CollectionAssert.AreEqual(ExpectedShapes, ShapesOf(Load(allPath)));

            // Without the wall and the concrete panel: their meshes move, their rows go.
            var dm = vim.DocumentModel;
            var somePath = Path.Combine(dir, "some.vim");
            service.Filter(vim, n => new[] { Precast, Wood }.Contains(dm.GetNode(n.NodeIndex).Element.UniqueId), deduplicate).Write(somePath);
            CollectionAssert.AreEqual(ExpectedDrawn.Skip(1), DrawnIn(Load(somePath)));
            CollectionAssert.AreEqual(ExpectedShapes.Skip(1), ShapesOf(Load(somePath)));

            Assert.Greater(Load(somePath).DocumentModel.NumDesignOption, 0);
            AssertOptionsHaveTheirSet(Load(somePath), Load(somePath).DocumentModel.NumDesignOption);

            CollectionAssert.AreEqual(ExpectedShapes, ShapesOf(vim), "the source file is not changed");
        }

        [Test]
        public static void TestExtractAndPatchKeepTheShapes()
        {
            var dir = new CallerTestContext().PrepareDirectory();
            var onPath = WriteModel(dir, "on", true);

            // Only the wood panel: its mesh and material come along.
            var woodPath = Path.Combine(dir, "wood.vim");
            VimExtractService.Extract(VimTables.Load(onPath), new[] { Wood }).Write(woodPath);
            CollectionAssert.IsEmpty(DrawnIn(Load(woodPath)));
            CollectionAssert.AreEqual(ExpectedShapes.Skip(1), ShapesOf(Load(woodPath)));
            AssertOptionsHaveTheirSet(Load(woodPath), 1);

            // The wall and the concrete panel are deleted: the wood panel's mesh moves up.
            var emptyPath = Path.Combine(dir, "nothing.vim");
            VimExtractService.Extract(VimTables.Load(onPath), new string[0]).Write(emptyPath);
            var patchedPath = Path.Combine(dir, "patched.vim");
            VimPatchService.Patch(onPath, emptyPath, patchedPath, new VimPatchOptions
            {
                ChangedUniqueIds = new HashSet<string>(),
                DeletedUniqueIds = new HashSet<string> { Wall, Concrete },
            });
            CollectionAssert.AreEqual(ExpectedDrawn.Skip(1), DrawnIn(Load(patchedPath)));
            CollectionAssert.AreEqual(ExpectedShapes.Skip(1), ShapesOf(Load(patchedPath)));
            AssertOptionsHaveTheirSet(Load(patchedPath), 3);
        }

        /// <summary>A file written with the switch off carries the options and their set too.</summary>
        [Test]
        public static void TestPatchWithoutShapesKeepsTheSets()
        {
            var dir = new CallerTestContext().PrepareDirectory();
            var offPath = WriteModel(dir, "off", false);
            var panelPath = Path.Combine(dir, "panel.vim");
            VimExtractService.Extract(VimTables.Load(offPath), new[] { Precast }).Write(panelPath);
            AssertOptionsHaveTheirSet(Load(panelPath), 1);

            var patchedPath = Path.Combine(dir, "patched.vim");
            VimPatchService.Patch(offPath, panelPath, patchedPath, new VimPatchOptions
            {
                ChangedUniqueIds = new HashSet<string> { Precast },
                DeletedUniqueIds = new HashSet<string>(),
            });
            AssertOptionsHaveTheirSet(Load(patchedPath), 3);
            Assert.AreEqual(0, Load(patchedPath).DocumentModel.NumDesignOptionShape);
            CollectionAssert.AreEquivalent(ExpectedDrawn, DrawnIn(Load(patchedPath)));
        }
    }
}
