using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Vim.G3d;
using Vim.Math3d;

namespace Vim.Format.ObjectModel
{
    /// <summary>
    /// Stores converted object models encountered during the Export process.
    /// </summary>
    public class ObjectModelStore
    {
        /// <summary>
        /// A Utility for building the ORM (Object Relational Model)
        /// </summary>
        public ObjectModelBuilder ObjectModelBuilder = new ObjectModelBuilder();

        public List<DocumentBuilder.Mesh> Meshes { get; private set; } = new List<DocumentBuilder.Mesh>();
        public List<DocumentBuilder.Instance> Instances { get; } = new List<DocumentBuilder.Instance>();
        public List<DocumentBuilder.Shape> Shapes { get; } = new List<DocumentBuilder.Shape>();

        private List<DocumentBuilder.SubdividedMesh> _subdivided;

        /// <summary>
        /// The meshes split into submeshes, computed once (call after TrimOrphanMeshes; the meshes must not change afterwards).
        /// Lets the exporter write one row per submesh (Vim.GeometryPiece) before the document builder is made.
        /// </summary>
        public IReadOnlyList<DocumentBuilder.SubdividedMesh> SubdivideMeshes()
        {
            if (_subdivided == null || _subdivided.Count != Meshes.Count)
                _subdivided = Meshes.Select(g => g.Subdivide()).ToList();
            return _subdivided;
        }

        /// <param name="optionalHeaderValues">Extra header values (for example the export fingerprint a later differential
        /// update checks); null for none.</param>
        public DocumentBuilder ToDocumentBuilder(string generator, string versionString, IReadOnlyDictionary<string, string> optionalHeaderValues = null)
        {
            return ObjectModelBuilder.ToDocumentBuilder(generator, versionString, optionalHeaderValues)
                .AddMeshes(_subdivided != null && _subdivided.Count == Meshes.Count ? (IEnumerable<DocumentBuilder.SubdividedMesh>)_subdivided : Meshes.Select(g => g.Subdivide()))
                .AddInstances(Instances)
                .AddShapes(Shapes)
                .AddMaterials(CreateMaterialBuilders());
        }

        private IEnumerable<DocumentBuilder.Material> CreateMaterialBuilders()
            => ObjectModelBuilder.MaterialBuilder.Entities.Select(ConvertMaterialEntityToRenderableMaterial);

        public static DocumentBuilder.Material ConvertMaterialEntityToRenderableMaterial(Material m)
            => ConvertMaterialEntityFieldsToRenderableMaterial(
                m.Color.X,
                m.Color.Y,
                m.Color.Z,
                m.Transparency,
                m.Glossiness,
                m.Smoothness);

        public static DocumentBuilder.Material ConvertMaterialEntityFieldsToRenderableMaterial(
            double colorX,
            double colorY,
            double colorZ,
            double transparency,
            double glossiness,
            double smoothness)
            => new DocumentBuilder.Material()
            {
                Color = new Vector4(
                    (float) colorX,
                    (float) colorY,
                    (float) colorZ,
                    (float)(1 - transparency)), // TECH DEBT: rendered material value is 1.0f - transparency
                Glossiness = (float) glossiness,
                Smoothness = (float) smoothness
            };

        /// <summary>
        /// Adds a shape of a design option the exported view does not show: a node whose instance has no mesh, and the row which
        /// names its mesh. Call after the ordinary nodes, so that theirs keep their indices.
        /// </summary>
        public DesignOptionShape AddDesignOptionShape(int elementIndex, int designOptionIndex, Matrix4x4 transform, int meshIndex)
        {
            var node = ObjectModelBuilder.NodeBuilder.AddUntracked(new Node { _Element = { Index = elementIndex } });
            Instances.Add(new DocumentBuilder.Instance
            {
                Transform = transform,
                MeshIndex = -1,
                ParentIndex = -1,
                InstanceFlags = InstanceFlags.None,
            });
            Debug.Assert(node.Index == Instances.Count - 1, "Nodes and instances must be aligned");
            return ObjectModelBuilder.DesignOptionShapeBuilder.AddUntracked(new DesignOptionShape
            {
                MeshIndex = meshIndex,
                _Node = { Index = node.Index },
                _DesignOption = { Index = designOptionIndex },
            });
        }

        /// <summary>
        /// Mutates the Meshes, the Instances and the DesignOptionShapes to remove any meshes which are not referenced by at least
        /// one instance or design option shape.
        /// </summary>
        public ObjectModelStore TrimOrphanMeshes()
        {
            // Example:
            //
            // old instance mesh indices:  [0,  2,  4,  2]
            // ---
            // old mesh indices:           [0,  1,  2,  3,  4]
            // orphan mesh indices:        [    1,      3    ]
            // next mesh indices:          [0, -1,  1, -1,  2]
            // ---
            // next instance mesh indices: [0,  1,  2,  1]

            const int nullMeshIndex = -1;

            // Initialize the mesh indices
            var meshIsReferenced = new bool[Meshes.Count];
            for (var i = 0; i < meshIsReferenced.Length; i++)
                meshIsReferenced[i] = false;

            // Mark the mesh indices which are referenced by an instance.
            foreach (var instance in Instances)
            {
                if (instance.MeshIndex <= nullMeshIndex)
                    continue;

                meshIsReferenced[instance.MeshIndex] = true;
            }

            // The instances of these have no mesh.
            var designOptionShapes = ObjectModelBuilder.DesignOptionShapeBuilder.Entities;
            foreach (var shape in designOptionShapes)
            {
                if (shape.MeshIndex > nullMeshIndex)
                    meshIsReferenced[shape.MeshIndex] = true;
            }

            // Early exit if all meshes are referenced.
            if (meshIsReferenced.All(isReferenced => isReferenced))
                return this;

            // Update the new mesh indices.
            var nextMeshIndex = 0;
            var nextMeshIndices = new int[meshIsReferenced.Length];
            for (var i = 0; i < nextMeshIndices.Length; ++i)
            {
                nextMeshIndices[i] = meshIsReferenced[i]
                    ? nextMeshIndex++
                    : nullMeshIndex;
            }

            // Create a new mesh list which excludes the orphaned meshes.
            Meshes = Meshes.Where((m, i) => nextMeshIndices[i] > nullMeshIndex).ToList();
            _subdivided = null;

            // Mutate the instances to update their mesh index.
            foreach (var instance in Instances)
            {
                if (instance.MeshIndex <= nullMeshIndex)
                    continue;

                instance.MeshIndex = nextMeshIndices[instance.MeshIndex];
                Debug.Assert(instance.MeshIndex > nullMeshIndex, $"Invalid instance mesh index ({instance.MeshIndex})");
            }

            foreach (var shape in designOptionShapes)
            {
                if (shape.MeshIndex > nullMeshIndex)
                    shape.MeshIndex = nextMeshIndices[shape.MeshIndex];
            }

            return this;
        }
    }
}
