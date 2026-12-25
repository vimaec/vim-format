using System;
using System.Linq;
using Vim.Format.Merge;

namespace Vim.Format.ObjectModel
{
    /// <summary>
    /// DesignOptionShape.MeshIndex points into the g3d and is not a relation, so nothing remaps it on its own: every step which
    /// rewrites a VIM file with other meshes reads and renumbers it here.
    /// </summary>
    public static class DesignOptionShapeMeshes
    {
        public const string MeshIndexColumn = "int:" + nameof(DesignOptionShape.MeshIndex);
        private const string NodeColumn = "index:" + TableNames.Node + ":Node";

        /// <summary>The node and the mesh of each DesignOptionShape row; empty for a file without the table.</summary>
        public static (int Node, int Mesh)[] Read(DocumentModel dm)
            => Enumerable.Range(0, dm.NumDesignOptionShape)
                .Select(i => (dm.GetDesignOptionShapeNodeIndex(i), dm.GetDesignOptionShapeMeshIndex(i)))
                .ToArray();

        /// <summary>The node and the mesh of each DesignOptionShape row; empty for a file without the table.</summary>
        public static (int Node, int Mesh)[] Read(VimTables tables)
        {
            var nodes = tables.Index(TableNames.DesignOptionShape, NodeColumn);
            var meshes = tables.Data<int>(TableNames.DesignOptionShape, MeshIndexColumn);
            return Enumerable.Range(0, tables.NumRows(TableNames.DesignOptionShape))
                .Select(i => (nodes == null ? -1 : nodes[i], meshes == null ? -1 : meshes[i]))
                .ToArray();
        }

        /// <summary>Replaces the mesh of each row with the one the function returns for (row, current mesh).</summary>
        public static void Renumber(DocumentBuilder db, Func<int, int, int> newMeshOf)
        {
            if (!db.Tables.TryGetValue(TableNames.DesignOptionShape, out var table) || !table.DataColumns.TryGetValue(MeshIndexColumn, out var column))
                return;

            // A new array: the current one can be the source file's own.
            table.DataColumns[MeshIndexColumn] = ((int[]) column.Data).Select((mesh, row) => newMeshOf(row, mesh)).ToArray().ToBuffer();
        }
    }
}
