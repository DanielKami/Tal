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

    /// <summary>Tube along points (channel ribbon), one colour per point.</summary>
    public sealed class ExportTube
    {
        public List<XnaVector3> Points = new List<XnaVector3>();
        public XnaVector4[] Colors = Array.Empty<XnaVector4>();
        public float Radius = 0.07f;
    }

    public partial class CavityRenderer
    {
        private bool ChannelsShownNow =>
            _showCavities && HasCrystalChannels
            && (_currentDrawMode == DrawMode.ChannelPathsOverlay || _currentDrawMode == DrawMode.ChannelPathsOnly);

        /// <summary>
        /// False when the cavity surface is not on the screen although cavities exist: the Channel Paths Only mode, or
        /// crystal channels with the cavity surface switched off.
        /// </summary>
        public bool IsCavitySurfaceShownForExport()
        {
            if (!_showCavities || _currentDrawMode == DrawMode.Hidden) return false;
            if (_currentDrawMode == DrawMode.ChannelPathsOnly) return false;
            if (_currentDrawMode == DrawMode.SphereFitsOnly) return false;
            if (_currentDrawMode == DrawMode.ChannelPathsOverlay && HasCrystalChannels && !Flags.Instance.ChannelShowCavitySurface)
                return false;
            return true;
        }

        /// <summary>Channel volumes as drawn (shown axes, repeated cells, colouring), merged into one mesh.</summary>
        public List<ExportSurface> GetChannelVolumesForExport()
        {
            var result = new List<ExportSurface>();
            var flags = Flags.Instance;
            if (!ChannelsShownNow || !flags.ChannelShowVolume) return result;

            bool[] show = { flags.ChannelShowA, flags.ChannelShowB, flags.ChannelShowC };
            bool byWidth = flags.ChannelColorByWidth;
            float yellow = Math.Max(0.1f, flags.ChannelYellowDiameter);
            List<ChannelVolume> volumes;
            lock (_crystalChannelsLock)
                volumes = _channelVolumes.Where(v => show[Math.Clamp(v.Axis, 0, 2)]).ToList();
            if (volumes.Count == 0) return result;
            var offsets = ChannelInstanceOffsets();

            long totalVerts = volumes.Sum(v => (long)v.Vertices.Length);
            int nOff = offsets.Count;
            while (nOff > 1 && totalVerts * nOff > 4_000_000L) nOff--;

            var verts = new List<XnaVector3>();
            var normals = new List<XnaVector3>();
            var colors = new List<XnaVector4>();
            var idx = new List<int>();
            foreach (var vol in volumes)
            {
                var c = ChannelAxisColors[Math.Clamp(vol.Axis, 0, 2)].ToVector4();
                var tint = new XnaVector4(c.X + (1f - c.X) * 0.25f, c.Y + (1f - c.Y) * 0.25f, c.Z + (1f - c.Z) * 0.25f, 1f);
                bool widthOk = byWidth && vol.FreeDiameter.Length == vol.Vertices.Length;
                bool normalsOk = vol.Normals.Length == vol.Vertices.Length;
                for (int o = 0; o < nOff; o++)
                {
                    int baseV = verts.Count;
                    for (int i = 0; i < vol.Vertices.Length; i++)
                    {
                        verts.Add(vol.Vertices[i] + offsets[o]);
                        normals.Add(normalsOk ? vol.Normals[i] : XnaVector3.UnitZ);
                        colors.Add(widthOk ? ChannelWidthColor(vol.FreeDiameter[i], yellow) : tint);
                    }
                    foreach (int k in vol.Indices) idx.Add(baseV + k);
                }
            }
            result.Add(new ExportSurface
            {
                Name = "Channel volumes",
                Vertices = verts.ToArray(),
                Normals = normals.ToArray(),
                Colors = colors.ToArray(),
                Indices = idx.ToArray(),
                Alpha = Math.Clamp(flags.ChannelOpacity, 0.1f, 1f)
            });
            return result;
        }

        /// <summary>Channel ribbons as drawn (pieces in the cell, repeated cells), as tubes.</summary>
        public List<ExportTube> GetChannelRibbonsForExport()
        {
            var result = new List<ExportTube>();
            var flags = Flags.Instance;
            if (!ChannelsShownNow || !flags.ChannelShowRibbon) return result;

            bool[] show = { flags.ChannelShowA, flags.ChannelShowB, flags.ChannelShowC };
            bool byWidth = flags.ChannelColorByWidth;
            float yellow = Math.Max(0.1f, flags.ChannelYellowDiameter);
            List<CrystalChannel> channels;
            lock (_crystalChannelsLock)
                channels = _crystalChannels.Where(c => show[Math.Clamp(c.Axis, 0, 2)]).ToList();
            var offsets = ChannelInstanceOffsets();

            foreach (var ch in channels)
            {
                var axisColor = ChannelAxisColors[Math.Clamp(ch.Axis, 0, 2)].ToVector4();
                float radius = (ch.IsBranch ? 0.11f : 0.15f) * 0.5f;
                var pieces = ch.Pieces != null && ch.Pieces.Count > 0
                    ? ch.Pieces
                    : new List<ChannelPiece> { new ChannelPiece { Points = ch.Path, Radius = ch.Radius } };
                foreach (var piece in pieces)
                {
                    if (piece.Points == null || piece.Points.Count < 2) continue;
                    var colors = new XnaVector4[piece.Points.Count];
                    for (int i = 0; i < colors.Length; i++)
                        colors[i] = byWidth && i < piece.Radius.Length ? ChannelWidthColor(2f * piece.Radius[i], yellow) : axisColor;
                    foreach (var off in offsets)
                        result.Add(new ExportTube
                        {
                            Points = piece.Points.Select(p => p + off).ToList(),
                            Colors = colors,
                            Radius = radius
                        });
                }
            }
            return result;
        }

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
