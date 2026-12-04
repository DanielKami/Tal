// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Crystal morphology / Wulff module: MorphologyDocument, molecules of the lattice inside the crystal.

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Tal.Utils;
using GdiColor = System.Drawing.Color;

namespace Tal.Morphology
{
    public partial class MorphologyDocument
    {
        #region Fields (molecules)

        private const int MaxMoleculeAtoms = 150000;

        private CheckBox _chkMolecules;
        private TrackBar _trackCells;
        private Label _lblCells;
        private Label _lblMoleculeInfo;

        private bool _showMolecules = false;
        private int _crystalCells = 4;

        private MorphologyCellMolecules _cellMolecules;
        private Molecule _cellMoleculesSource;
        private List<MorphologyCellMolecules.MeshChunk> _moleculeMesh;
        private readonly List<(VertexBuffer VB, IndexBuffer IB, int Prims)> _moleculeBuffers = new();
        private float _moleculeScale = 1f;                     // Å per crystal unit
        private BasicEffect _moleculeEffect;
        private CancellationTokenSource _moleculeCts;
        private System.Windows.Forms.Timer _moleculeDebounce;

        #endregion

        #region Controls

        private void AddMoleculeControls()
        {
            _controls.Controls.Add(new Label
            {
                Text = "Molecules in the crystal",
                Width = 220,
                Height = 20,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = GdiColor.FromArgb(40, 40, 60),
                Margin = new Padding(0, 4, 0, 2)
            });

            _chkMolecules = new CheckBox
            {
                Text = "Show Molecules",
                Checked = _showMolecules,
                Width = 220,
                Height = 22,
                Font = new Font("Segoe UI", 9F),
                Margin = new Padding(0, 0, 0, 2)
            };
            _chkMolecules.CheckedChanged += (s, e) =>
            {
                _showMolecules = _chkMolecules.Checked;
                if (_showMolecules) ScheduleMoleculeRebuild(0);
                else
                {
                    _moleculeCts?.Cancel();
                    _frameGate.Invalidate();
                }
            };
            _controls.Controls.Add(_chkMolecules);

            _lblCells = MakeLabel(CellsText());
            _controls.Controls.Add(_lblCells);
            _trackCells = new TrackBar
            {
                Minimum = 1,
                Maximum = 20,
                Value = _crystalCells,
                TickFrequency = 1,
                LargeChange = 2,
                SmallChange = 1,
                Width = 220,
                Height = 28,
                Margin = new Padding(0, 0, 0, 2)
            };
            _trackCells.Scroll += (s, e) =>
            {
                _crystalCells = _trackCells.Value;
                _lblCells.Text = CellsText();
                if (_showMolecules) ScheduleMoleculeRebuild(350);
            };
            _controls.Controls.Add(_trackCells);

            _lblMoleculeInfo = new Label
            {
                Text = "",
                Width = 220,
                Height = 34,
                Font = new Font("Segoe UI", 8F),
                ForeColor = GdiColor.FromArgb(70, 70, 90),
                Margin = new Padding(0, 0, 0, 8)
            };
            _controls.Controls.Add(_lblMoleculeInfo);
        }

        private string CellsText() => $"Crystal size: {_crystalCells} cell{(_crystalCells == 1 ? "" : "s")} across";

        #endregion

        #region Building

        /// <summary>Rebuilds the molecules after a short pause (slider dragging).</summary>
        private void ScheduleMoleculeRebuild(int delayMs)
        {
            if (_moleculeDebounce == null)
            {
                _moleculeDebounce = new System.Windows.Forms.Timer();
                _moleculeDebounce.Tick += (s, e) =>
                {
                    _moleculeDebounce.Stop();
                    StartMoleculeBuild();
                };
            }
            _moleculeDebounce.Stop();
            if (delayMs <= 0) { StartMoleculeBuild(); return; }
            _moleculeDebounce.Interval = delayMs;
            _moleculeDebounce.Start();
        }

        /// <summary>Face planes n·x ≤ d of the crystal (crystal units, outward normals).</summary>
        private List<(Vector3 N, float D)> GetCrystalPlanes()
        {
            var planes = new List<(Vector3 N, float D)>();
            if (_fullCrystal == null) return planes;
            foreach (var t in _fullCrystal.Triangles)
            {
                Vector3 n = Vector3.Cross(t.B - t.A, t.C - t.A);
                if (n.LengthSquared() < 1e-12f) continue;
                n.Normalize();
                float d = Vector3.Dot(n, t.A);
                if (d < 0) { n = -n; d = -d; }
                bool dup = false;
                foreach (var p in planes)
                    if (Vector3.Dot(p.N, n) > 0.9999f && Math.Abs(p.D - d) < 1e-3f * Math.Max(1f, d)) { dup = true; break; }
                if (!dup) planes.Add((n, d));
            }
            return planes;
        }

        private float CrystalVolume()
        {
            double v = 0;
            if (_fullCrystal != null)
                foreach (var t in _fullCrystal.Triangles)
                    v += Vector3.Dot(t.A, Vector3.Cross(t.B, t.C)) / 6.0;
            return (float)Math.Abs(v);
        }

        private void StartMoleculeBuild()
        {
            _moleculeCts?.Cancel();
            var molecule = _morphResult?.Molecule;
            if (!_showMolecules || _fullCrystal == null) return;
            if (molecule == null)
            {
                _lblMoleculeInfo.Text = "No structure: the morphology was not calculated from a crystal structure.";
                return;
            }

            MorphologyCellMolecules cell = _cellMolecules;
            if (cell == null || !ReferenceEquals(_cellMoleculesSource, molecule))
            {
                try { cell = MorphologyCellMolecules.FromMolecule(molecule); }
                catch (Exception ex)
                {
                    _lblMoleculeInfo.Text = ex.Message;
                    return;
                }
                _cellMolecules = null;
                _cellMoleculesSource = molecule;
            }

            var planes = GetCrystalPlanes();
            if (planes.Count == 0) return;
            float minD = planes.Min(p => p.D);
            if (minD <= 1e-6f) return;
            float boundingRadius = _fullCrystal.BoundingRadius;
            float polyVolume = CrystalVolume();
            int cellsRequested = _crystalCells;
            bool needCell = _cellMolecules == null;

            var cts = new CancellationTokenSource();
            _moleculeCts = cts;
            var token = cts.Token;
            _lblMoleculeInfo.Text = "Building…";

            Task.Run(() =>
            {
                using var status = StatusProgress.Begin("Morphology molecules");
                if (needCell) cell.Build(token, status.Range(0f, 0.3f, "unit cell and bonds"));
                token.ThrowIfCancellationRequested();

                // scale so that the narrowest width of the crystal spans the requested number of cells
                double edge = Math.Cbrt(cell.CellVolume);
                int cells = cellsRequested;
                double Scale(int nCells) => nCells * edge / (2.0 * minD);
                double estimate = polyVolume * Math.Pow(Scale(cells), 3) / cell.CellVolume * cell.AtomsPerCell;
                while (cells > 1 && estimate > MaxMoleculeAtoms)
                {
                    cells--;
                    estimate = polyVolume * Math.Pow(Scale(cells), 3) / cell.CellVolume * cell.AtomsPerCell;
                }
                double scale = Scale(cells);

                var fill = cell.Place(planes, scale, boundingRadius, MaxMoleculeAtoms, token, status.Range(0.3f, 0.55f, "placing molecules"));
                var mesh = MorphologyCellMolecules.BuildMesh(fill, token, status.Range(0.55f, 1f, "ball-and-stick model"));
                status.End();
                return (cell, fill, mesh, scale, cells);
            }, token).ContinueWith(task =>
            {
                if (IsDisposed || _disposed || token.IsCancellationRequested) return;
                if (task.IsFaulted)
                {
                    var ex = task.Exception?.GetBaseException();
                    if (ex is OperationCanceledException) return;
                    _lblMoleculeInfo.Text = "Error: " + ex?.Message;
                    LogError("[Doc] Morphology molecules: " + ex?.Message);
                    return;
                }
                if (task.IsCanceled) return;

                var (builtCell, fill, mesh, scale, cells) = task.Result;
                _cellMolecules = builtCell;
                _moleculeMesh = mesh;
                _moleculeScale = (float)scale;
                UploadMoleculeBuffers();

                string info = $"{fill.MoleculeCount} molecules, {fill.Positions.Count} atoms";
                if (builtCell.HasPolymer) info += " (network: single atoms)";
                if (cells < cellsRequested) info += $"\r\nLimited to {cells} cells ({MaxMoleculeAtoms / 1000}k atoms).";
                else if (fill.Truncated) info += $"\r\nLimited to {MaxMoleculeAtoms / 1000}k atoms.";
                _lblMoleculeInfo.Text = info;
                LogInfo($"[Doc] Morphology molecules: {info.Replace("\r\n", " ")}, {cells} cells across");
                _frameGate.Invalidate();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        #endregion

        #region GPU buffers and drawing

        private void UploadMoleculeBuffers()
        {
            DisposeMoleculeBuffers();
            if (_moleculeMesh == null || _device == null || _device.IsDisposed || !_deviceReady) return;

            foreach (var chunk in _moleculeMesh)
            {
                var vb = new VertexBuffer(_device, VertexPositionNormalColorM.VertexDeclaration, chunk.Vertices.Count, BufferUsage.WriteOnly);
                vb.SetData(chunk.Vertices.ToArray());
                var ib = new IndexBuffer(_device, IndexElementSize.SixteenBits, chunk.Indices.Count, BufferUsage.WriteOnly);
                ib.SetData(chunk.Indices.ToArray());
                _moleculeBuffers.Add((vb, ib, chunk.Indices.Count / 3));
            }
        }

        private void DisposeMoleculeBuffers()
        {
            foreach (var (vb, ib, _) in _moleculeBuffers)
            {
                try { vb.Dispose(); } catch { }
                try { ib.Dispose(); } catch { }
            }
            _moleculeBuffers.Clear();
        }

        private bool MoleculesVisible => _showMolecules && _moleculeBuffers.Count > 0;

        /// <summary>Opaque ball-and-stick molecules, drawn before the transparent faces.</summary>
        private void DrawMolecules(Matrix world, Matrix view, Matrix proj)
        {
            if (!MoleculesVisible) return;

            if (_moleculeEffect == null || _moleculeEffect.IsDisposed)
            {
                _moleculeEffect = new BasicEffect(_device)
                {
                    VertexColorEnabled = true,
                    LightingEnabled = true,
                    TextureEnabled = false
                };
                _moleculeEffect.EnableDefaultLighting();
                _moleculeEffect.SpecularColor = new Vector3(0.35f);
                _moleculeEffect.SpecularPower = 24f;
            }

            float s = ComputeSceneScale() * _zoomFactor / Math.Max(_moleculeScale, 1e-6f);
            _moleculeEffect.World = Matrix.CreateScale(s) * world;
            _moleculeEffect.View = view;
            _moleculeEffect.Projection = proj;

            _device.BlendState = BlendState.Opaque;
            _device.DepthStencilState = DepthStencilState.Default;
            _device.RasterizerState = RasterizerState.CullNone;

            foreach (var (vb, ib, prims) in _moleculeBuffers)
            {
                _device.SetVertexBuffer(vb);
                _device.Indices = ib;
                foreach (var pass in _moleculeEffect.CurrentTechnique.Passes)
                {
                    pass.Apply();
                    _device.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, prims);
                }
            }
        }

        private void CleanupMolecules()
        {
            _moleculeCts?.Cancel();
            _moleculeDebounce?.Stop();
            _moleculeDebounce?.Dispose();
            _moleculeDebounce = null;
            DisposeMoleculeBuffers();
            try { _moleculeEffect?.Dispose(); } catch { }
            _moleculeEffect = null;
        }

        #endregion
    }
}
