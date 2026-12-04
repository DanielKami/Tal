// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Cavity detection / analysis module: drawing of the crystal channels (since 3.7.8).

using System.Globalization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Color = Microsoft.Xna.Framework.Color;
using XnaVector3 = Microsoft.Xna.Framework.Vector3;
using XnaVector4 = Microsoft.Xna.Framework.Vector4;

namespace Tal.Cavity
{
    public partial class CavityRenderer
    {
        private readonly object _crystalChannelsLock = new object();
        private List<CrystalChannel> _crystalChannels = new List<CrystalChannel>();
        private List<ChannelVolume> _channelVolumes = new List<ChannelVolume>();
        private readonly Dictionary<ChannelVolume, VertexPositionNormalColor4[]> _channelVertexCache =
            new Dictionary<ChannelVolume, VertexPositionNormalColor4[]>();
        private (bool byWidth, float yellow) _channelCacheKey = (false, -1f);
        private XnaVector3 _channelCellA, _channelCellB, _channelCellC;
        private BasicEffect? _channelRibbonEffect;

        /// <summary>Ribbon and volume colours of the channels along a, b and c (as the former channel paths).</summary>
        private static readonly Color[] ChannelAxisColors = { Color.Red, Color.Green, Color.Blue };

        private static readonly XnaVector4 WidthRed = new XnaVector4(0.90f, 0.10f, 0.08f, 1f);
        private static readonly XnaVector4 WidthYellow = new XnaVector4(1.00f, 0.86f, 0.10f, 1f);
        private static readonly XnaVector4 WidthGreen = new XnaVector4(0.15f, 0.72f, 0.20f, 1f);

        /// <summary>
        /// Colour of a free diameter d (Å) for the colouring by width: red up to 0.4·y, yellow at y, green from 1.6·y
        /// (y = diameter of the yellow point), linear in between.
        /// </summary>
        public static XnaVector4 ChannelWidthColor(float d, float yellow)
        {
            float y = Math.Max(0.1f, yellow);
            float u = Math.Clamp((d - y) / (0.6f * y), -1f, 1f);
            return u < 0f ? XnaVector4.Lerp(WidthRed, WidthYellow, u + 1f) : XnaVector4.Lerp(WidthYellow, WidthGreen, u);
        }

        /// <summary>True when crystal channels (Channel Paths mode, since 3.7.8) are stored.</summary>
        public bool HasCrystalChannels
        {
            get { lock (_crystalChannelsLock) return _crystalChannels.Count > 0; }
        }

        /// <summary>
        /// Stores the channels, branches and network volumes to draw (cavity frame, as the cavity meshes) and the
        /// cell vectors used to repeat them over the shown cells.
        /// </summary>
        public void SetCrystalChannels(IEnumerable<CrystalChannel> channels, IEnumerable<ChannelVolume> volumes,
                                       XnaVector3 cellA, XnaVector3 cellB, XnaVector3 cellC)
        {
            lock (_crystalChannelsLock)
            {
                _crystalChannels = channels?.Where(c => c != null).ToList() ?? new List<CrystalChannel>();
                _channelVolumes = volumes?.Where(v => v != null).ToList() ?? new List<ChannelVolume>();
                _channelVertexCache.Clear();
                _channelCellA = cellA;
                _channelCellB = cellB;
                _channelCellC = cellC;
            }
            InvalidateSceneBatch();
        }

        /// <summary>New volumes for the same channels (another envelope).</summary>
        public void SetCrystalChannelVolumes(IEnumerable<ChannelVolume> volumes)
        {
            lock (_crystalChannelsLock)
            {
                _channelVolumes = volumes?.Where(v => v != null).ToList() ?? new List<ChannelVolume>();
                _channelVertexCache.Clear();
            }
            InvalidateSceneBatch();
        }

        public void ClearCrystalChannels()
        {
            lock (_crystalChannelsLock)
            {
                _crystalChannels = new List<CrystalChannel>();
                _channelVolumes = new List<ChannelVolume>();
                _channelVertexCache.Clear();
            }
        }

        public List<CrystalChannel> GetCrystalChannels()
        {
            lock (_crystalChannelsLock) return new List<CrystalChannel>(_crystalChannels);
        }

        /// <summary>Legend of the colouring by free diameter, when it is shown in the view (else null).</summary>
        public SurfaceLegendInfo? GetChannelLegend()
        {
            var flags = Flags.Instance;
            if (!flags.ChannelColorByWidth || !_showCavities || !HasCrystalChannels) return null;
            if (_currentDrawMode != DrawMode.ChannelPathsOverlay && _currentDrawMode != DrawMode.ChannelPathsOnly) return null;
            if (!flags.ChannelShowVolume && !flags.ChannelShowRibbon) return null;
            float y = Math.Max(0.1f, flags.ChannelYellowDiameter);
            return new SurfaceLegendInfo
            {
                Title = "Channel free diameter (A)",
                MinText = (0.4f * y).ToString("0.0", CultureInfo.InvariantCulture),
                MidText = y.ToString("0.0", CultureInfo.InvariantCulture),
                MaxText = (1.6f * y).ToString("0.0", CultureInfo.InvariantCulture),
                ColorAt = u => ChannelWidthColor(y * (0.4f + 1.2f * u), y)
            };
        }

        /// <summary>Molecule shift plus the translations of the shown cells (same range as the cavities).</summary>
        private List<XnaVector3> ChannelInstanceOffsets()
        {
            var flags = Flags.Instance;
            int x0 = (int)Math.Floor(flags.ShiftNegativeX), x1 = (int)Math.Ceiling(flags.ShiftPositiveX);
            int y0 = (int)Math.Floor(flags.ShiftNegativeY), y1 = (int)Math.Ceiling(flags.ShiftPositiveY);
            int z0 = (int)Math.Floor(flags.ShiftNegativeZ), z1 = (int)Math.Ceiling(flags.ShiftPositiveZ);
            if (x1 <= x0) x1 = x0 + 1;
            if (y1 <= y0) y1 = y0 + 1;
            if (z1 <= z0) z1 = z0 + 1;
            var list = new List<XnaVector3>();
            for (int x = x0; x < x1; x++)
                for (int y = y0; y < y1; y++)
                    for (int z = z0; z < z1; z++)
                    {
                        list.Add(x * _channelCellA + y * _channelCellB + z * _channelCellC + _lastAppliedShift);
                        if (list.Count >= 512) return list;
                    }
            return list;
        }

        private VertexPositionNormalColor4[] GetChannelVertices(ChannelVolume vol, bool byWidth, float yellow)
        {
            if (_channelCacheKey.byWidth != byWidth || Math.Abs(_channelCacheKey.yellow - yellow) > 1e-4f)
            {
                _channelVertexCache.Clear();
                _channelCacheKey = (byWidth, yellow);
            }
            if (_channelVertexCache.TryGetValue(vol, out var data) && data.Length == vol.Vertices.Length) return data;
            var c = ChannelAxisColors[Math.Clamp(vol.Axis, 0, 2)].ToVector4();
            // a lighter tint of the ribbon colour, so the ribbon stays visible on the volume
            var tint = new XnaVector4(c.X + (1f - c.X) * 0.25f, c.Y + (1f - c.Y) * 0.25f, c.Z + (1f - c.Z) * 0.25f, 1f);
            bool widthOk = byWidth && vol.FreeDiameter.Length == vol.Vertices.Length;
            data = new VertexPositionNormalColor4[vol.Vertices.Length];
            for (int i = 0; i < data.Length; i++)
            {
                var col = widthOk ? ChannelWidthColor(vol.FreeDiameter[i], yellow) : tint;
                data[i] = new VertexPositionNormalColor4(vol.Vertices[i],
                    vol.Normals.Length == data.Length ? vol.Normals[i] : XnaVector3.UnitZ, col);
            }
            _channelVertexCache[vol] = data;
            return data;
        }

        /// <summary>Channel volumes and ribbons of the axes selected in the Cavity Settings window.</summary>
        private void DrawCrystalChannels(Matrix scaleRotate, bool ribbonsWithDepth)
        {
            if (_camera == null || _graphicsDevice == null) return;
            var flags = Flags.Instance;
            bool[] show = { flags.ChannelShowA, flags.ChannelShowB, flags.ChannelShowC };
            bool byWidth = flags.ChannelColorByWidth;
            float yellow = Math.Max(0.1f, flags.ChannelYellowDiameter);

            List<CrystalChannel> channels;
            List<ChannelVolume> volumes;
            lock (_crystalChannelsLock)
            {
                channels = _crystalChannels.Where(c => show[Math.Clamp(c.Axis, 0, 2)]).ToList();
                volumes = _channelVolumes.Where(v => show[Math.Clamp(v.Axis, 0, 2)]).ToList();
            }
            if (channels.Count == 0 && volumes.Count == 0) return;
            var offsets = ChannelInstanceOffsets();

            var oldDepth = _graphicsDevice.DepthStencilState;
            var oldBlend = _graphicsDevice.BlendState;
            var oldRaster = _graphicsDevice.RasterizerState;

            if (flags.ChannelShowVolume && _lightingEffect != null && volumes.Count > 0)
            {
                EnsureLightingCacheValid();
                var effect = _lightingEffect;
                float alpha = Math.Clamp(flags.ChannelOpacity, 0.1f, 1f);
                bool opaque = alpha >= 0.95f;
                float oldAlpha = effect.Alpha;
                bool oldVertexColor = effect.VertexColorEnabled;
                bool oldLighting = effect.LightingEnabled;

                _graphicsDevice.DepthStencilState = opaque ? _depthStencilState : DepthStencilState.DepthRead;
                _graphicsDevice.BlendState = opaque ? BlendState.Opaque : BlendState.AlphaBlend;
                _graphicsDevice.RasterizerState = _cullNoneRasterizer ?? RasterizerState.CullNone;

                effect.View = _camera.View;
                effect.Projection = _camera.Projection;
                effect.Alpha = alpha;
                effect.VertexColorEnabled = true;
                effect.LightingEnabled = true;
                ApplyLightingForDraw();

                const int MAX_PRIMITIVES = 1_000_000;
                foreach (var vol in volumes)
                {
                    if (vol.Indices == null || vol.Indices.Length < 3 || vol.Vertices.Length == 0) continue;
                    VertexPositionNormalColor4[] vdata;
                    lock (_crystalChannelsLock) vdata = GetChannelVertices(vol, byWidth, yellow);
                    int triCount = vol.Indices.Length / 3;
                    foreach (var off in offsets)
                    {
                        effect.World = Matrix.CreateTranslation(off) * scaleRotate;
                        foreach (var pass in effect.CurrentTechnique.Passes)
                        {
                            pass.Apply();
                            for (int first = 0; first < triCount; first += MAX_PRIMITIVES)
                                _graphicsDevice.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, vdata, 0, vdata.Length,
                                    vol.Indices, first * 3, Math.Min(MAX_PRIMITIVES, triCount - first));
                        }
                    }
                }

                effect.Alpha = oldAlpha;
                effect.VertexColorEnabled = oldVertexColor;
                effect.LightingEnabled = oldLighting;
                effect.World = scaleRotate;
            }

            if (flags.ChannelShowRibbon && channels.Count > 0)
            {
                // as the former channel paths: on top of the surfaces in the overlay mode
                _graphicsDevice.DepthStencilState = ribbonsWithDepth ? DepthStencilState.Default : DepthStencilState.None;
                _graphicsDevice.BlendState = ribbonsWithDepth ? BlendState.AlphaBlend : BlendState.Opaque;
                _graphicsDevice.RasterizerState = RasterizerState.CullNone;
                foreach (var ch in channels)
                {
                    var axisColor = ChannelAxisColors[Math.Clamp(ch.Axis, 0, 2)].ToVector4();
                    float thickness = ch.IsBranch ? 0.11f : 0.15f;
                    // the parts inside the cell (all equivalent positions of a channel on a face or an edge)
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
                            DrawChannelRibbon(piece.Points, colors, thickness, Matrix.CreateTranslation(off) * scaleRotate);
                    }
                }
            }

            _graphicsDevice.DepthStencilState = oldDepth;
            _graphicsDevice.BlendState = oldBlend;
            _graphicsDevice.RasterizerState = oldRaster;
        }

        /// <summary>Camera-facing strip along the points with a colour per point (as DrawThickLineStripXna).</summary>
        private void DrawChannelRibbon(List<XnaVector3> points, XnaVector4[] colors, float thickness, Matrix world)
        {
            if (_camera == null || _graphicsDevice == null || points.Count < 2) return;
            _channelRibbonEffect ??= new BasicEffect(_graphicsDevice) { VertexColorEnabled = true, LightingEnabled = false };
            var effect = _channelRibbonEffect;
            effect.World = world;
            effect.View = _camera.View;
            effect.Projection = _camera.Projection;

            XnaVector3 viewDir = XnaVector3.Normalize(_camera.g_cameraPos - points[0]);
            int n = points.Count;
            var vertices = new VertexPositionColor[n * 2];
            for (int i = 0; i < n; i++)
            {
                XnaVector3 dir;
                if (i == 0) dir = points[1] - points[0];
                else if (i == n - 1) dir = points[i] - points[i - 1];
                else dir = points[i + 1] - points[i - 1];
                if (dir.LengthSquared() < 1e-12f) dir = XnaVector3.UnitX;
                dir.Normalize();
                XnaVector3 side = XnaVector3.Cross(viewDir, dir);
                if (side.LengthSquared() < 1e-8f)
                {
                    side = XnaVector3.Cross(Math.Abs(XnaVector3.Dot(viewDir, XnaVector3.Up)) > 0.9f ? XnaVector3.Right : XnaVector3.Up, dir);
                }
                side.Normalize();
                XnaVector3 offset = side * thickness * 0.5f;
                var col = new Color(colors[Math.Min(i, colors.Length - 1)]);
                vertices[2 * i] = new VertexPositionColor(points[i] - offset, col);
                vertices[2 * i + 1] = new VertexPositionColor(points[i] + offset, col);
            }
            var indices = new int[(n - 1) * 6];
            for (int i = 0; i < n - 1; i++)
            {
                int b = i * 6, v0 = i * 2, v1 = v0 + 1, v2 = v0 + 2, v3 = v0 + 3;
                indices[b] = v0; indices[b + 1] = v2; indices[b + 2] = v1;
                indices[b + 3] = v1; indices[b + 4] = v2; indices[b + 5] = v3;
            }
            foreach (var pass in effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                _graphicsDevice.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, vertices, 0, vertices.Length,
                    indices, 0, indices.Length / 3);
            }
        }
    }
}
