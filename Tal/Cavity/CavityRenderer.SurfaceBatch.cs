// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Cavity detection / analysis module: molecular surface drawn with the CavitySurface shader (since 3.7.8).

using System.Buffers;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using XnaVector3 = Microsoft.Xna.Framework.Vector3;
using XnaVector4 = Microsoft.Xna.Framework.Vector4;

namespace Tal.Cavity
{
    public partial class CavityRenderer
    {
        // GPU batch of the molecular surfaces (Calculate → Molecular Surface): one VB/IB, triangles sorted
        // back to front as the camera turns, drawn with the CavitySurface shader like the cavities. The former
        // BasicEffect path drew the transparent surface unsorted, which gave stripes.
        private VertexBuffer? _msVB;
        private IndexBuffer? _msIB;
        private int _msVertCount, _msIndexCount;
        private float[]? _msVertsFlat;
        private int[]? _msOrigIdx, _msSortedIdx;
        private bool _msSorted;
        private float _msSortYaw, _msSortPitch;
        private int _msBatchKey = int.MinValue;

        /// <summary>Identity of what is baked into the batch: surfaces, vertex counts and colour arrays.</summary>
        private int MolecularSurfaceBatchKey()
        {
            var h = new HashCode();
            h.Add(_renderMolecularSurfaces.Count);
            foreach (var rs in _renderMolecularSurfaces)
            {
                h.Add(RuntimeHelpers.GetHashCode(rs));
                h.Add(rs.Vertices?.Count ?? 0);
                h.Add(rs.Indices?.Count ?? 0);
                h.Add(rs.VertexColors4 == null ? 0 : RuntimeHelpers.GetHashCode(rs.VertexColors4));
                h.Add(rs.BaseColor4);
            }
            return h.ToHashCode();
        }

        private void DisposeMolecularSurfaceBatch()
        {
            _msVB?.Dispose(); _msVB = null;
            _msIB?.Dispose(); _msIB = null;
            _msVertCount = _msIndexCount = 0;
            _msVertsFlat = null;
            _msOrigIdx = _msSortedIdx = null;
            _msSorted = false;
            _msBatchKey = int.MinValue;
        }

        /// <summary>One VB/IB with all molecular surfaces (vertex alpha 1; the opacity is the shader's Alpha).</summary>
        private void BuildMolecularSurfaceBatch()
        {
            DisposeMolecularSurfaceBatch();
            if (_graphicsDevice == null || _graphicsDevice.IsDisposed) return;

            long nv = 0, ni = 0;
            foreach (var rs in _renderMolecularSurfaces)
            {
                if (!rs.IsValid || !AreIndicesValid(rs.Indices, rs.Vertices.Count)) continue;
                nv += rs.Vertices.Count;
                ni += rs.Indices.Count;
            }
            if (nv == 0 || ni == 0 || nv > int.MaxValue / 3 || ni > int.MaxValue) return;

            var vdata = ArrayPool<VertexPositionNormalColor4>.Shared.Rent((int)nv);
            var idx = new int[ni];
            var flat = new float[nv * 3];
            int vo = 0, io = 0;
            try
            {
                foreach (var rs in _renderMolecularSurfaces)
                {
                    if (!rs.IsValid || !AreIndicesValid(rs.Indices, rs.Vertices.Count)) continue;
                    var normals = GetOrComputeNormalsXna(rs);
                    int count = rs.Vertices.Count;
                    bool vc = rs.HasVertexColors && rs.VertexColors4 != null && rs.VertexColors4.Length == count;
                    int baseV = vo;
                    for (int i = 0; i < count; i++)
                    {
                        var pos = rs.Vertices[i];
                        var c = vc ? rs.VertexColors4![i] : rs.BaseColor4;
                        var n = normals != null && i < normals.Length ? normals[i] : XnaVector3.UnitZ;
                        vdata[vo] = new VertexPositionNormalColor4(pos, n, new XnaVector4(c.X, c.Y, c.Z, 1f));
                        flat[vo * 3] = pos.X; flat[vo * 3 + 1] = pos.Y; flat[vo * 3 + 2] = pos.Z;
                        vo++;
                    }
                    foreach (int k in rs.Indices) idx[io++] = baseV + k;
                }

                _msVB = new VertexBuffer(_graphicsDevice, VertexPositionNormalColor4.VertexDeclaration, vo, BufferUsage.WriteOnly);
                _msVB.SetData(vdata, 0, vo);
                _msIB = new IndexBuffer(_graphicsDevice, IndexElementSize.ThirtyTwoBits, io, BufferUsage.WriteOnly);
                _msIB.SetData(idx, 0, io);
            }
            finally
            {
                ArrayPool<VertexPositionNormalColor4>.Shared.Return(vdata);
            }
            _msVertCount = vo;
            _msIndexCount = io;
            _msVertsFlat = flat;
            _msOrigIdx = idx;
            _msSortedIdx = (int[])idx.Clone();
            _msSorted = false;
        }

        /// <summary>Back-to-front order of the surface triangles (view-space depth of the centres).</summary>
        private void SortMolecularSurfaceTriangles(Matrix world, Matrix view)
        {
            if (_msIB == null || _msOrigIdx == null || _msSortedIdx == null || _msVertsFlat == null) return;
            int triCount = _msIndexCount / 3;
            if (triCount == 0) return;
            Matrix wv = world * view;
            float m13 = wv.M13, m23 = wv.M23, m33 = wv.M33, m43 = wv.M43;
            var keys = ArrayPool<float>.Shared.Rent(triCount);
            var order = ArrayPool<int>.Shared.Rent(triCount);
            try
            {
                var original = _msOrigIdx;
                var verts = _msVertsFlat;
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
                var sorted = _msSortedIdx;
                for (int t = 0; t < triCount; t++)
                {
                    int src = order[t] * 3, dst = t * 3;
                    sorted[dst] = original[src];
                    sorted[dst + 1] = original[src + 1];
                    sorted[dst + 2] = original[src + 2];
                }
                _msIB.SetData(sorted, 0, _msIndexCount);
                _msSorted = true;
            }
            finally
            {
                ArrayPool<float>.Shared.Return(keys);
                ArrayPool<int>.Shared.Return(order);
            }
        }

        private bool HasCameraRotatedForMolecularSurface()
        {
            var (yaw, pitch) = GetCameraAngles();
            float dyaw = MathF.Abs(yaw - _msSortYaw), dpitch = MathF.Abs(pitch - _msSortPitch);
            if (dyaw > MathF.PI) dyaw = 2 * MathF.PI - dyaw;
            float thr = SORT_ANGLE_THRESHOLD_DEG * MathF.PI / 180f;
            return dyaw > thr || dpitch > thr;
        }

        /// <summary>Lights and matrices of the CavitySurface shader, as for the cavity surfaces.</summary>
        private void ApplyCavityShaderParameters(Effect fx, Matrix world, Matrix view, Matrix proj, float alpha)
        {
            EnsureLightingCacheValid();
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

        /// <summary>Molecular surfaces with the CavitySurface shader (called under the surfaces lock).</summary>
        private void DrawMolecularSurfacesShader(Matrix scaleRotate)
        {
            if (_graphicsDevice == null || _camera == null || _cavitySurfaceEffect == null) return;

            int key = MolecularSurfaceBatchKey();
            if (key != _msBatchKey || _msVB == null)
            {
                BuildMolecularSurfaceBatch();
                _msBatchKey = key;
            }
            if (_msVB == null || _msIB == null || _msIndexCount == 0) return;

            Matrix view = _camera.View, proj = _camera.Projection;
            if (!_msSorted || _camera.IsActivelyMoving || HasCameraRotatedForMolecularSurface())
            {
                SortMolecularSurfaceTriangles(scaleRotate, view);
                (_msSortYaw, _msSortPitch) = GetCameraAngles();
            }

            var oldDepth = _graphicsDevice.DepthStencilState;
            var oldBlend = _graphicsDevice.BlendState;
            var oldRaster = _graphicsDevice.RasterizerState;

            _graphicsDevice.DepthStencilState = DepthStencilState.DepthRead;
            _graphicsDevice.BlendState = BlendState.AlphaBlend;
            _graphicsDevice.RasterizerState = RasterizerState.CullNone;
            _graphicsDevice.SetVertexBuffer(_msVB);
            _graphicsDevice.Indices = _msIB;

            var fx = _cavitySurfaceEffect;
            ApplyCavityShaderParameters(fx, scaleRotate, view, proj, Math.Clamp(MolecularSurfaceAlpha, 0.05f, 1f));

            const int MAX_PRIMITIVES = 1_000_000;
            int triCount = _msIndexCount / 3;
            foreach (var pass in fx.CurrentTechnique.Passes)
            {
                pass.Apply();
                for (int first = 0; first < triCount; first += MAX_PRIMITIVES)
                    _graphicsDevice.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, _msVertCount,
                        first * 3, Math.Min(MAX_PRIMITIVES, triCount - first));
            }

            _graphicsDevice.SetVertexBuffer(null);
            _graphicsDevice.Indices = null;
            _graphicsDevice.DepthStencilState = oldDepth;
            _graphicsDevice.BlendState = oldBlend;
            _graphicsDevice.RasterizerState = oldRaster;

            DrawRedSpots(scaleRotate);
        }
    }
}
