// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Cavity detection / analysis module: geometry of the shown surfaces for the POV-Ray export (since 3.7.8).

using XnaVector3 = Microsoft.Xna.Framework.Vector3;
using XnaVector4 = Microsoft.Xna.Framework.Vector4;

namespace Tal.Cavity
{
    /// <summary>Triangle mesh as it is shown (cavity frame), with per-vertex colours or one colour.</summary>
    public sealed class ExportSurface
    {
        public string Name = "";
        public XnaVector3[] Vertices = Array.Empty<XnaVector3>();
        public XnaVector3[]? Normals;
        public XnaVector4[]? Colors;
        public XnaVector4 Color = new XnaVector4(0.6f, 0.6f, 0.6f, 1f);
        public int[] Indices = Array.Empty<int>();
        public float Alpha = 1f;
    }

    public partial class CavityRenderer
    {
        /// <summary>Molecular surfaces as drawn (all repeated copies, colours, opacity).</summary>
        public List<ExportSurface> GetMolecularSurfacesForExport()
        {
            var result = new List<ExportSurface>();
            lock (_molecularSurfacesLock)
            {
                if (!_showMolecularSurfaces) return result;
                foreach (var rs in _renderMolecularSurfaces)
                {
                    if (rs == null || !rs.IsValid || !AreIndicesValid(rs.Indices, rs.Vertices.Count)) continue;
                    int count = rs.Vertices.Count;
                    bool vc = rs.HasVertexColors && rs.VertexColors4 != null && rs.VertexColors4.Length == count;
                    var normals = GetOrComputeNormalsXna(rs);
                    result.Add(new ExportSurface
                    {
                        Name = $"Molecular surface {rs.MoleculeId}",
                        Vertices = rs.Vertices.ToArray(),
                        Normals = normals != null && normals.Length == count ? (XnaVector3[])normals.Clone() : null,
                        Colors = vc ? (XnaVector4[])rs.VertexColors4!.Clone() : null,
                        Color = rs.BaseColor4,
                        Indices = rs.Indices.ToArray(),
                        Alpha = Math.Clamp(MolecularSurfaceAlpha, 0.05f, 1f)
                    });
                }
            }
            return result;
        }
    }
}
