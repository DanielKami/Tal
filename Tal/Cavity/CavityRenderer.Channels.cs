// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Cavity detection / analysis module: drawing of the crystal channels (since 3.7.8).

using System.Buffers;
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
        private XnaVector3 _channelCellA, _channelCellB, _channelCellC;
        private BasicEffect? _channelRibbonEffect;

        // GPU batch of the channel volumes (all shown axes and cells in one VB/IB, as the cavity scene batch):
        // drawn with the CavitySurface shader, triangles sorted back to front for the transparency
        private VertexBuffer? _chVB;
        private IndexBuffer? _chIB;
        private int _chVertCount, _chIndexCount;
        private float[]? _chVertsFlat;
        private int[]? _chOrigIdx, _chSortedIdx;
        private bool _chSorted;
        private float _chSortYaw, _chSortPitch;
        private int _channelVersion;
        private int _chBatchKey = int.MinValue;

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
                _channelVersion++;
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
                _channelVersion++;
            }
            InvalidateSceneBatch();
        }

        public void ClearCrystalChannels()
        {
            lock (_crystalChannelsLock)
            {
                _crystalChannels = new List<CrystalChannel>();
                _channelVolumes = new List<ChannelVolume>();
                _channelVersion++;
            }
        }

        /// <summary>Releases the GPU buffers of the channel volumes (render thread or full reset).</summary>
        private void DisposeChannelBatch()
        {
            _chVB?.Dispose(); _chVB = null;
            _chIB?.Dispose(); _chIB = null;
            _chVertCount = _chIndexCount = 0;
            _chVertsFlat = null;
            _chOrigIdx = _chSortedIdx = null;
            _chSorted = false;
            _chBatchKey = int.MinValue;
        }

        public List<CrystalChannel> GetCrystalChannels()
        {
            lock (_crystalChannelsLock) return new List<CrystalChannel>(_crystalChannels);
        }

        /// <summary>Channels, volumes and cell offsets, as drawn (cavity frame).</summary>
        public void CopyChannelsForPov(
            out List<CrystalChannel> channels,
            out List<ChannelVolume> volumes,
            out List<XnaVector3> offsets)
        {
            lock (_crystalChannelsLock)
            {
                channels = _crystalChannels.Where(c => c != null).ToList();
                volumes = _channelVolumes.Where(v => v != null).ToList();
                offsets = ChannelInstanceOffsets();
            }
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

        /// <summary>Hash of everything baked into the channel batch: data, shown axes, colours and cell offsets.</summary>
        private int ChannelBatchKey(bool[] show, bool byWidth, float yellow, List<XnaVector3> offsets)
        {
            var h = new HashCode();
            h.Add(_channelVersion);
            h.Add(show[0]); h.Add(show[1]); h.Add(show[2]);
            h.Add(byWidth);
            h.Add(byWidth ? (int)Math.Round(yellow * 100f) : 0);
            h.Add(offsets.Count);
            foreach (var o in offsets)
            {
                h.Add((int)Math.Round(o.X * 1000f));
                h.Add((int)Math.Round(o.Y * 1000f));
                h.Add((int)Math.Round(o.Z * 1000f));
            }
            return h.ToHashCode();
        }

        /// <summary>
        /// One VB/IB with the volumes of the shown axes, repeated over the shown cells (offsets baked in), with the
        /// axis tint or the colours by free diameter. Vertex alpha is 1; the opacity is the shader's Alpha.
        /// </summary>
        private void BuildChannelBatch(List<ChannelVolume> volumes, List<XnaVector3> offsets, bool byWidth, float yellow)
        {
            DisposeChannelBatch();
            if (_graphicsDevice == null || _graphicsDevice.IsDisposed || volumes.Count == 0 || offsets.Count == 0) return;

            long totalVerts = 0, totalIdx = 0;
            foreach (var v in volumes) { totalVerts += v.Vertices.Length; totalIdx += v.Indices.Length; }
            if (totalVerts == 0 || totalIdx == 0) return;
            // very large scenes: fewer repeated cells rather than an allocation failure
            int nOff = offsets.Count;
            while (nOff > 1 && totalVerts * nOff > 24_000_000L) nOff--;
            int nv = (int)(totalVerts * nOff), ni = (int)(totalIdx * nOff);

            var vdata = ArrayPool<VertexPositionNormalColor4>.Shared.Rent(nv);
            var idx = new int[ni];
            var flat = new float[nv * 3];
            int vo = 0, io = 0;
            try
            {
                foreach (var vol in volumes)
                {
                    var c = ChannelAxisColors[Math.Clamp(vol.Axis, 0, 2)].ToVector4();
                    // a lighter tint of the ribbon colour, so the ribbon stays visible in the volume
                    var tint = new XnaVector4(c.X + (1f - c.X) * 0.25f, c.Y + (1f - c.Y) * 0.25f, c.Z + (1f - c.Z) * 0.25f, 1f);
                    bool widthOk = byWidth && vol.FreeDiameter.Length == vol.Vertices.Length;
                    bool normalsOk = vol.Normals.Length == vol.Vertices.Length;
                    var colors = new XnaVector4[vol.Vertices.Length];
                    for (int i = 0; i < colors.Length; i++)
                        colors[i] = widthOk ? ChannelWidthColor(vol.FreeDiameter[i], yellow) : tint;

                    for (int o = 0; o < nOff; o++)
                    {
                        var off = offsets[o];
                        int baseV = vo;
                        for (int i = 0; i < vol.Vertices.Length; i++)
                        {
                            var pos = vol.Vertices[i] + off;
                            vdata[vo] = new VertexPositionNormalColor4(pos, normalsOk ? vol.Normals[i] : XnaVector3.UnitZ, colors[i]);
                            flat[vo * 3] = pos.X; flat[vo * 3 + 1] = pos.Y; flat[vo * 3 + 2] = pos.Z;
                            vo++;
                        }
                        foreach (int k in vol.Indices) idx[io++] = baseV + k;
                    }
                }

                _chVB = new VertexBuffer(_graphicsDevice, VertexPositionNormalColor4.VertexDeclaration, nv, BufferUsage.WriteOnly);
                _chVB.SetData(vdata, 0, nv);
                _chIB = new IndexBuffer(_graphicsDevice, IndexElementSize.ThirtyTwoBits, ni, BufferUsage.WriteOnly);
                _chIB.SetData(idx, 0, ni);
            }
            finally
            {
                ArrayPool<VertexPositionNormalColor4>.Shared.Return(vdata);
            }
            _chVertCount = nv;
            _chIndexCount = ni;
            _chVertsFlat = flat;
            _chOrigIdx = idx;
            _chSortedIdx = (int[])idx.Clone();
            _chSorted = false;
        }

        private float[] _chSortedZ = Array.Empty<float>();      // view depth of the sorted triangles (far to near)

        /// <summary>Back-to-front order of the channel triangles (view-space depth of the centres), as for the cavities.</summary>
        private void SortChannelTriangles(Matrix world, Matrix view)
        {
            if (_chIB == null || _chOrigIdx == null || _chSortedIdx == null || _chVertsFlat == null) return;
            int triCount = _chIndexCount / 3;
            if (triCount == 0) return;
            Matrix wv = world * view;
            float m13 = wv.M13, m23 = wv.M23, m33 = wv.M33, m43 = wv.M43;
            var keys = ArrayPool<float>.Shared.Rent(triCount);
            var order = ArrayPool<int>.Shared.Rent(triCount);
            try
            {
                var original = _chOrigIdx;
                var verts = _chVertsFlat;
                System.Threading.Tasks.Parallel.For(0, triCount, t =>
                {
                    int i0 = original[t * 3], i1 = original[t * 3 + 1], i2 = original[t * 3 + 2];
                    float cx = (verts[i0 * 3] + verts[i1 * 3] + verts[i2 * 3]) * (1f / 3f);
                    float cy = (verts[i0 * 3 + 1] + verts[i1 * 3 + 1] + verts[i2 * 3 + 1]) * (1f / 3f);
                    float cz = (verts[i0 * 3 + 2] + verts[i1 * 3 + 2] + verts[i2 * 3 + 2]) * (1f / 3f);
                    keys[t] = cx * m13 + cy * m23 + cz * m33 + m43;
                    order[t] = t;
                });
                Array.Sort(keys, order, 0, triCount);
                if (_chSortedZ.Length < triCount) _chSortedZ = new float[triCount];
                Array.Copy(keys, _chSortedZ, triCount);
                var sorted = _chSortedIdx;
                for (int t = 0; t < triCount; t++)
                {
                    int src = order[t] * 3, dst = t * 3;
                    sorted[dst] = original[src];
                    sorted[dst + 1] = original[src + 1];
                    sorted[dst + 2] = original[src + 2];
                }
                _chIB.SetData(sorted, 0, _chIndexCount);
                _chSorted = true;
            }
            finally
            {
                ArrayPool<float>.Shared.Return(keys);
                ArrayPool<int>.Shared.Return(order);
            }
        }

        private bool HasCameraRotatedForChannels()
        {
            var (yaw, pitch) = GetCameraAngles();
            float dyaw = MathF.Abs(yaw - _chSortYaw), dpitch = MathF.Abs(pitch - _chSortPitch);
            if (dyaw > MathF.PI) dyaw = 2 * MathF.PI - dyaw;
            float thr = SORT_ANGLE_THRESHOLD_DEG * MathF.PI / 180f;
            return dyaw > thr || dpitch > thr;
        }

        private bool EnsureChannelBatch(List<ChannelVolume> volumes, List<XnaVector3> offsets, bool[] show, bool byWidth, float yellow)
        {
            int key = ChannelBatchKey(show, byWidth, yellow, offsets);
            if (key != _chBatchKey || _chVB == null)
            {
                BuildChannelBatch(volumes, offsets, byWidth, yellow);
                _chBatchKey = key;
            }
            return _chVB != null && _chIB != null && _chIndexCount > 0;
        }

        /// <summary>
        /// Cavity surface and channel volumes together. Both are transparent and do not write depth, so drawing one
        /// after the other puts the second always in front. Their triangles, sorted far to near, are drawn in
        /// alternating slabs of the same depth instead, so every part is covered by what is really nearer.
        /// </summary>
        private void DrawCavityAndChannelSlabs(Matrix world)
        {
            var flags = Flags.Instance;
            bool[] show = { flags.ChannelShowA, flags.ChannelShowB, flags.ChannelShowC };
            float yellow = Math.Max(0.1f, flags.ChannelYellowDiameter);
            List<ChannelVolume> volumes;
            lock (_crystalChannelsLock)
                volumes = _channelVolumes.Where(v => show[Math.Clamp(v.Axis, 0, 2)]).ToList();
            var offsets = ChannelInstanceOffsets();
            if (volumes.Count == 0 || !EnsureChannelBatch(volumes, offsets, show, flags.ChannelColorByWidth, yellow))
            {
                DrawCavitiesWithShader(world);
                return;
            }

            // the cavity keeps its own colour in the Channel Paths mode
            if (_sceneBatchUsesVertexColors || _sceneBatchUsesTopologyColors) _sceneBatchDirty = true;
            if (_sceneBatchDirty) BuildSceneBatch(false);
            if (_sceneVB == null || _sceneIB == null || _sceneIndexCount == 0)
            {
                DrawCrystalChannels(world, drawVolumes: true, drawRibbons: false);
                return;
            }

            Matrix view = _camera.View, proj = _camera.Projection;
            // both are sorted for the same view, otherwise their depths could not be compared
            if (!_sceneIndicesSorted || !_chSorted || _camera.IsActivelyMoving
                || HasCameraRotatedEnoughForScene() || HasCameraRotatedForChannels())
            {
                SortSceneTrianglesBackToFront(world, view);
                SaveSceneSortAngles();
                SortChannelTriangles(world, view);
                (_chSortYaw, _chSortPitch) = GetCameraAngles();
            }

            var oldDepth = _graphicsDevice.DepthStencilState;
            var oldBlend = _graphicsDevice.BlendState;
            var oldRaster = _graphicsDevice.RasterizerState;
            _graphicsDevice.DepthStencilState = DepthStencilState.DepthRead;
            _graphicsDevice.BlendState = BlendState.AlphaBlend;
            _graphicsDevice.RasterizerState = RasterizerState.CullNone;

            var fx = _cavitySurfaceEffect;
            float channelAlpha = Math.Clamp(flags.ChannelOpacity, 0.1f, 1f);
            ApplyCavityShaderParameters(fx, world, view, proj, _transparency);

            const int Slabs = 96;
            int nCav = _sceneIndexCount / 3, nCh = _chIndexCount / 3;
            float zFrom = Math.Min(_sceneSortedZ[0], _chSortedZ[0]);
            float zTo = Math.Max(_sceneSortedZ[nCav - 1], _chSortedZ[nCh - 1]);
            float dz = Math.Max(1e-6f, (zTo - zFrom) / Slabs);
            int iCav = 0, iCh = 0;
            for (int slab = 0; slab < Slabs; slab++)
            {
                bool last = slab == Slabs - 1;
                float end = zFrom + (slab + 1) * dz;
                int eCav = last ? nCav : FirstNotBelow(_sceneSortedZ, iCav, nCav, end);
                int eCh = last ? nCh : FirstNotBelow(_chSortedZ, iCh, nCh, end);
                DrawSlab(fx, _sceneVB, _sceneIB, iCav, eCav, _transparency);
                DrawSlab(fx, _chVB!, _chIB!, iCh, eCh, channelAlpha);
                iCav = eCav;
                iCh = eCh;
            }

            _graphicsDevice.SetVertexBuffer(null);
            _graphicsDevice.Indices = null;
            _graphicsDevice.DepthStencilState = oldDepth;
            _graphicsDevice.BlendState = oldBlend;
            _graphicsDevice.RasterizerState = oldRaster;
        }

        /// <summary>First index from <paramref name="from"/> on whose value is not below <paramref name="limit"/> (ascending array).</summary>
        private static int FirstNotBelow(float[] z, int from, int to, float limit)
        {
            while (from < to)
            {
                int mid = (from + to) >> 1;
                if (z[mid] < limit) from = mid + 1; else to = mid;
            }
            return from;
        }

        private void DrawSlab(Effect fx, VertexBuffer vb, IndexBuffer ib, int from, int to, float alpha)
        {
            if (to <= from) return;
            const int MaxPrimitives = 1_000_000;
            fx.Parameters["Alpha"]?.SetValue(alpha);
            _graphicsDevice.SetVertexBuffer(vb);
            _graphicsDevice.Indices = ib;
            foreach (var pass in fx.CurrentTechnique.Passes)
            {
                pass.Apply();
                for (int first = from; first < to; first += MaxPrimitives)
                    _graphicsDevice.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, first * 3, Math.Min(MaxPrimitives, to - first));
            }
        }

        /// <summary>Channel volumes: CavitySurface shader as the cavity surfaces (BasicEffect only when it is missing).</summary>
        private void DrawChannelVolumes(Matrix world, List<ChannelVolume> volumes, List<XnaVector3> offsets,
                                        bool[] show, bool byWidth, float yellow, float alpha)
        {
            if (!EnsureChannelBatch(volumes, offsets, show, byWidth, yellow) || _chVB == null || _chIB == null) return;

            Matrix view = _camera.View, proj = _camera.Projection;
            if (!_chSorted || _camera.IsActivelyMoving || HasCameraRotatedForChannels())
            {
                SortChannelTriangles(world, view);
                (_chSortYaw, _chSortPitch) = GetCameraAngles();
            }

            _graphicsDevice.DepthStencilState = DepthStencilState.DepthRead;
            _graphicsDevice.BlendState = BlendState.AlphaBlend;
            _graphicsDevice.RasterizerState = RasterizerState.CullNone;
            _graphicsDevice.SetVertexBuffer(_chVB);
            _graphicsDevice.Indices = _chIB;

            Effect fx;
            float oldAlpha = 1f;
            bool oldVc = false, oldLit = false;
            if (_cavitySurfaceEffect != null)
            {
                EnsureLightingCacheValid();
                fx = _cavitySurfaceEffect;
                fx.Parameters["World"]?.SetValue(world);
                fx.Parameters["View"]?.SetValue(view);
                fx.Parameters["Projection"]?.SetValue(proj);
                fx.Parameters["CameraPosition"]?.SetValue(_camera.g_cameraPos);
                fx.Parameters["Light1Enabled"]?.SetValue(_lightingCache.Light1Enabled ? 1f : 0f);
                fx.Parameters["LightDirection"]?.SetValue(XnaVector3.Normalize(_lightingCache.Light1Direction));
                fx.Parameters["LightDiffuseColor"]?.SetValue(_lightingCache.Light1Diffuse);
                fx.Parameters["LightSpecularColor"]?.SetValue(_lightingCache.Light1Specular);
                fx.Parameters["Light2Enabled"]?.SetValue(_lightingCache.Light2Enabled ? 1f : 0f);
                fx.Parameters["Light2Direction"]?.SetValue(XnaVector3.Normalize(_lightingCache.Light2Direction));
                fx.Parameters["Light2DiffuseColor"]?.SetValue(_lightingCache.Light2Diffuse);
                fx.Parameters["Light2SpecularColor"]?.SetValue(_lightingCache.Light2Specular);
                XnaVector3 ambient = _lightingCache.AmbientColor;
                if (_lightingCache.Light2Enabled) ambient += _lightingCache.Light2Ambient * 0.3f;
                fx.Parameters["AmbientColor"]?.SetValue(ambient);
                fx.Parameters["SpecularColor"]?.SetValue(_lightingCache.Light1Specular);
                fx.Parameters["SpecularPower"]?.SetValue(_lightingCache.SpecularPower);
                fx.Parameters["Alpha"]?.SetValue(alpha);
            }
            else if (_lightingEffect != null)
            {
                EnsureLightingCacheValid();
                var be = _lightingEffect;
                oldAlpha = be.Alpha; oldVc = be.VertexColorEnabled; oldLit = be.LightingEnabled;
                be.World = world; be.View = view; be.Projection = proj;
                be.Alpha = alpha; be.VertexColorEnabled = true; be.LightingEnabled = true;
                ApplyLightingForDraw();
                fx = be;
            }
            else return;

            const int MAX_PRIMITIVES = 1_000_000;
            int triCount = _chIndexCount / 3;
            foreach (var pass in fx.CurrentTechnique.Passes)
            {
                pass.Apply();
                for (int first = 0; first < triCount; first += MAX_PRIMITIVES)
                    _graphicsDevice.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, _chVertCount,
                        first * 3, Math.Min(MAX_PRIMITIVES, triCount - first));
            }

            if (fx == _lightingEffect && _lightingEffect != null)
            {
                _lightingEffect.Alpha = oldAlpha;
                _lightingEffect.VertexColorEnabled = oldVc;
                _lightingEffect.LightingEnabled = oldLit;
                _lightingEffect.World = world;
            }
            _graphicsDevice.SetVertexBuffer(null);
            _graphicsDevice.Indices = null;
        }

        /// <summary>Channel volumes and ribbons of the axes selected in the Cavity Settings window.</summary>
        private void DrawCrystalChannels(Matrix scaleRotate, bool drawVolumes = true, bool drawRibbons = true)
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

            if (drawRibbons && flags.ChannelShowRibbon && channels.Count > 0)
            {
                // opaque and first, with depth writing: the transparent walls in front of a ribbon (channel volume,
                // cavity surface) are then blended over it, those behind it are hidden by it
                _graphicsDevice.DepthStencilState = DepthStencilState.Default;
                _graphicsDevice.BlendState = BlendState.Opaque;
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

            if (drawVolumes && flags.ChannelShowVolume && volumes.Count > 0)
                DrawChannelVolumes(scaleRotate, volumes, offsets, show, byWidth, yellow, Math.Clamp(flags.ChannelOpacity, 0.1f, 1f));
            else if (drawVolumes && _chVB != null)
                DisposeChannelBatch();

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
