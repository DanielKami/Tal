// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Cavity detection / analysis module: drawing of the crystal channels (since 3.7.8).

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
        private readonly Dictionary<CrystalChannel, VertexPositionNormalColor4[]> _channelVertexCache =
            new Dictionary<CrystalChannel, VertexPositionNormalColor4[]>();
        private XnaVector3 _channelCellA, _channelCellB, _channelCellC;

        /// <summary>Ribbon and volume colours of the channels along a, b and c (as the former channel paths).</summary>
        private static readonly Color[] ChannelAxisColors = { Color.Red, Color.Green, Color.Blue };

        /// <summary>True when crystal channels (Channel Paths mode, since 3.7.8) are stored.</summary>
        public bool HasCrystalChannels
        {
            get { lock (_crystalChannelsLock) return _crystalChannels.Count > 0; }
        }

        /// <summary>
        /// Stores the channels to draw (cavity frame, as the cavity meshes) and the cell vectors used to
        /// repeat them over the shown cells.
        /// </summary>
        public void SetCrystalChannels(IEnumerable<CrystalChannel> channels, XnaVector3 cellA, XnaVector3 cellB, XnaVector3 cellC)
        {
            lock (_crystalChannelsLock)
            {
                _crystalChannels = channels?.Where(c => c != null).ToList() ?? new List<CrystalChannel>();
                _channelVertexCache.Clear();
                _channelCellA = cellA;
                _channelCellB = cellB;
                _channelCellC = cellC;
            }
            InvalidateSceneBatch();
        }

        /// <summary>Volumes changed (other envelope): drops the cached vertex data.</summary>
        public void RefreshCrystalChannelVolumes()
        {
            lock (_crystalChannelsLock) _channelVertexCache.Clear();
            InvalidateSceneBatch();
        }

        public void ClearCrystalChannels()
        {
            lock (_crystalChannelsLock)
            {
                _crystalChannels = new List<CrystalChannel>();
                _channelVertexCache.Clear();
            }
        }

        public List<CrystalChannel> GetCrystalChannels()
        {
            lock (_crystalChannelsLock) return new List<CrystalChannel>(_crystalChannels);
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

        private VertexPositionNormalColor4[] GetChannelVertices(CrystalChannel ch)
        {
            if (_channelVertexCache.TryGetValue(ch, out var data) && data.Length == ch.Vertices.Length) return data;
            var c = ChannelAxisColors[Math.Clamp(ch.Axis, 0, 2)].ToVector4();
            // a lighter tint of the ribbon colour, so the ribbon stays visible on the volume
            var tint = new XnaVector4(c.X + (1f - c.X) * 0.25f, c.Y + (1f - c.Y) * 0.25f, c.Z + (1f - c.Z) * 0.25f, 1f);
            data = new VertexPositionNormalColor4[ch.Vertices.Length];
            for (int i = 0; i < data.Length; i++)
                data[i] = new VertexPositionNormalColor4(ch.Vertices[i], ch.Normals.Length == data.Length ? ch.Normals[i] : XnaVector3.UnitZ, tint);
            _channelVertexCache[ch] = data;
            return data;
        }

        /// <summary>Channel volumes and ribbons of the axes selected in the Cavity Settings window.</summary>
        private void DrawCrystalChannels(Matrix scaleRotate, bool ribbonsWithDepth)
        {
            if (_camera == null || _graphicsDevice == null) return;
            var flags = Flags.Instance;
            bool[] show = { flags.ChannelShowA, flags.ChannelShowB, flags.ChannelShowC };

            List<CrystalChannel> channels;
            lock (_crystalChannelsLock)
            {
                channels = _crystalChannels.Where(c => show[Math.Clamp(c.Axis, 0, 2)]).ToList();
            }
            if (channels.Count == 0) return;
            var offsets = ChannelInstanceOffsets();

            var oldDepth = _graphicsDevice.DepthStencilState;
            var oldBlend = _graphicsDevice.BlendState;
            var oldRaster = _graphicsDevice.RasterizerState;

            if (flags.ChannelShowVolume && _lightingEffect != null)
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
                foreach (var ch in channels)
                {
                    if (ch.Indices == null || ch.Indices.Length < 3 || ch.Vertices.Length == 0) continue;
                    VertexPositionNormalColor4[] vdata;
                    lock (_crystalChannelsLock) vdata = GetChannelVertices(ch);
                    int triCount = ch.Indices.Length / 3;
                    foreach (var off in offsets)
                    {
                        effect.World = Matrix.CreateTranslation(off) * scaleRotate;
                        foreach (var pass in effect.CurrentTechnique.Passes)
                        {
                            pass.Apply();
                            for (int first = 0; first < triCount; first += MAX_PRIMITIVES)
                                _graphicsDevice.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, vdata, 0, vdata.Length,
                                    ch.Indices, first * 3, Math.Min(MAX_PRIMITIVES, triCount - first));
                        }
                    }
                }

                effect.Alpha = oldAlpha;
                effect.VertexColorEnabled = oldVertexColor;
                effect.LightingEnabled = oldLighting;
                effect.World = scaleRotate;
            }

            if (flags.ChannelShowRibbon)
            {
                // as the former channel paths: on top of the surfaces in the overlay mode
                _graphicsDevice.DepthStencilState = ribbonsWithDepth ? DepthStencilState.Default : DepthStencilState.None;
                _graphicsDevice.BlendState = ribbonsWithDepth ? BlendState.AlphaBlend : BlendState.Opaque;
                _graphicsDevice.RasterizerState = RasterizerState.CullNone;
                foreach (var ch in channels)
                {
                    if (ch.Path == null || ch.Path.Count < 2) continue;
                    var col = ChannelAxisColors[Math.Clamp(ch.Axis, 0, 2)];
                    foreach (var off in offsets)
                        DrawThickLineStripXna(ch.Path, col, Matrix.CreateTranslation(off) * scaleRotate);
                }
            }

            _graphicsDevice.DepthStencilState = oldDepth;
            _graphicsDevice.BlendState = oldBlend;
            _graphicsDevice.RasterizerState = oldRaster;
        }
    }
}
