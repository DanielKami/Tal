// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// MainForm core — fields, constructor, form events, file open, active document/molecule accessors, view helpers.

using Tal.Hirshfeld;
using Tal.DrawMethods;
using Tal.Forms;
using Tal.GUI;
using WeifenLuo.WinFormsUI.Docking;

namespace Tal
{
    /// <summary>
    /// Main application window for the TAL crystallographic application.
    /// Provides a docking interface with 3D visualization, structure management,
    /// and various analysis tools.
    /// </summary>
    public partial class MainForm : Form
    {
        #region Singleton

        public static MainForm Instance { get; private set; }

        #endregion

        #region Private Fields — Core

        private Measure _measure;
        private DockPanel _dockPanel;
        private Panel _dockContainer;
        private MenuStrip _menuStrip;
        private ToolStripMenuItem _miShowHydrogens;
        private ToolStripMenuItem _miShowUnitCell;
        private StatusStrip _statusStrip;
        private ToolStripStatusLabel _statusLabelLeft;
        private ToolStripStatusLabel _statusLabelCenter;
        private ToolStripStatusLabel _statusLabelRight;
        private ToolStripProgressBar _statusProgressBar;
        private int _windowCounter = 1;
        private StructureListWindow _structureListWindow;
        private DockContent _leftPanel;
        private DockContent _rightPanel;
        private DockContent _bottomPanel;

        #endregion

        #region Private Fields — Singleton Windows

        // Display / rendering
        private DisplayOptionsWindow _displayOptionsWindow;
        private AtomColorWindow _atomColorWindow;
        private AtomDisplayWindow _atomDisplayWindow;
        private UnitCellDisplayWindow _unitCellDisplayWindow;
        private LabelsWindow _labelsWindow;
        private BondDisplayWindow _bondDisplayWindow;
        private LightingWindow _lightingWindow;
        private BackgroundColorWindow _backgroundColorWindow;
        private DepthCueWindow _depthCueWindow;
        private SceneQualityWindow _sceneQualityWindow;
        private AtomPropertiesWindow _atomPropertiesWindow;

        // Structure / analysis
        private CavitySettingsWindow _cavitySettingsWindow;
        private Tal.SurfaceMap.MolecularSurfaceWindow _molecularSurfaceWindow;
        private PackingWindow _packingWindow;
        private ShortContactsWindow _shortContactsWindow;
        private HBondSettingsWindow _hBondSettingsWindow;
        private SymmetryReplicationWindow _symmetryReplicationWindow;
        private AutoRotateWindow _autoRotateWindow;
        private MoleculeOverlayWindow _moleculeOverlayWindow;
        private CrystalCalculationsWindow _crystalCalculationsWindow;
        private AromaticityWindow _aromaticityWindow;
        private SettingInvarianceWindow _settingInvarianceWindow;
        private ArticleTablesWindow _articleTablesWindow;
        private HydrogenNormalizationWindow _hydrogenNormalizationWindow;
        private MorphologyWindow _morphologyWindow;
        private StructureInfoWindow _structureInfoWindow;
        SymmetryElementsWindow _symmetryElementsWindow;

        // Hirshfeld
        private HirshfeldFingerprintWindow _hirshfeldFingerprintWindow;
        private HirshfeldDocument _hirshfeldDocument;

        // Debug
        private DebugWindow _debugWindow;

        #endregion

        #region Private Fields — Toolbars

        private ToolStrip _styleStrip;
        private ToolStripComboBox _styleComboBox;
        private ToolStrip _viewStrip;
        private ToolStrip _pickingStrip;
        private ToolStripComboBox _pickingModeComboBox;
        private ToolStripComboBox _showLabelsComboBox;

        #endregion

        #region Private Fields — View Buttons

        private ToolStripButton _btnViewA;
        private ToolStripButton _btnViewB;
        private ToolStripButton _btnViewC;
        private ToolStripButton _btnViewAStar;
        private ToolStripButton _btnViewBStar;
        private ToolStripButton _btnViewCStar;
        private ToolStripButton _btnViewXPlus;
        private ToolStripButton _btnViewXMinus;
        private ToolStripButton _btnViewYPlus;
        private ToolStripButton _btnViewYMinus;
        private ToolStripButton _btnViewZPlus;
        private ToolStripButton _btnViewZMinus;
        private ToolStripButton _btnRotateLeft90;
        private ToolStripButton _btnRotateRight90;
        private ToolStripButton _btnRotateUp90;
        private ToolStripButton _btnRotateDown90;
        private ToolStripButton _btnMoveLeft;
        private ToolStripButton _btnMoveRight;
        private ToolStripButton _btnMoveUp;
        private ToolStripButton _btnMoveDown;
        private ToolStripButton _btnZoomIn;
        private ToolStripButton _btnZoomOut;
        private ToolStripButton _btnPerspective;
        private ToolStripButton _btnAnimate;

        #endregion

        #region Private Fields — Picking Buttons

        private ToolStripButton _btnCleanMeasurements;
        private ToolStripButton _btnPickAtom;
        private ToolStripButton _btnLasso;
        private ToolStripButton _btnSelectAll;
        private ToolStripButton _btnSelectAllExceptHydrogens;
        private ToolStripButton _btnClearSelection;
        private ToolStripButton _btnRevealSymmetry;
        private ToolStripButton _btnCavity;
        private ToolStripButton _btnCavityReport;
        private ToolStripButton _btnResetMeasurements;

        #endregion

        #region Private Fields — Colors

        private System.Drawing.Color _menuBackColor = System.Drawing.Color.FromArgb(240, 240, 242);
        private System.Drawing.Color _menuForeColor = System.Drawing.Color.FromArgb(51, 51, 51);
        private System.Drawing.Color _toolStripBackColor = System.Drawing.Color.FromArgb(248, 248, 250);
        private System.Drawing.Color _toolStripForeColor = System.Drawing.Color.FromArgb(51, 51, 51);
        private System.Drawing.Color _comboBoxBackColor = System.Drawing.Color.White;
        private System.Drawing.Color _comboBoxForeColor = System.Drawing.Color.FromArgb(51, 51, 51);
        private System.Drawing.Color _dockContainerBackColor = System.Drawing.Color.FromArgb(238, 238, 242);

        #endregion


        #region Private Fields — Constants

        private const float TRANSLATION_STEP = 0.02f;
        private const float ROTATION_90_STEP = MathHelperTal.PiOver2;

        #endregion

        #region Private Fields — State

        private bool _isLassoActive = false;
        private bool _isPickActive = false;
        private bool _isMeasurementMode = false;

        // Label dragging
        private bool _isLabelMoveMode = false;
        private bool _isSelectMoleculeMode = false;
        private int _selectedLabelIndex = -1;
        private System.Drawing.Point _labelDragStart;
        private (float offsetX, float offsetY) _labelDragStartOffset;
        private bool _isDraggingLabel = false;
        private bool _isDraggingAxisLabel = false;
        private int _selectedAxisLabelIndex = -1; // 0=a, 1=b, 2=c
        private bool _isLabelsVisible = false;

        // Measurement label dragging
        private int _selectedMeasurementIndex = -1;
        private bool _isDraggingMeasurementLabel = false;
        private float _labelDragStartOffsetX = 0f;
        private float _labelDragStartOffsetY = 0f;

        private bool _isClosing = false;

        // ⭐ List of files to open after startup (from Main arguments)
        private List<string> _pendingStartupFiles;

        #endregion

        #region Private Fields — Logging

        /// <summary>
        /// Timer that drains the SafeDebugLogger queue once per second.
        /// Runs on the UI thread (System.Windows.Forms.Timer), so
        /// Drain() can safely call DebugWindow.Log without Invoke.
        /// </summary>
        private System.Windows.Forms.Timer _logDrainTimer;

        #endregion

        #region Public Properties

        public bool IsLabelMoveModeActive => _isLabelMoveMode;
        public bool IsPickActive => _isPickActive;
        public bool IsSelectMoleculeMode => _isSelectMoleculeMode;
        public bool IsLassoActive => _isLassoActive;
        public bool IsDraggingLabel => _isDraggingLabel;
        public bool IsDraggingAxisLabel => _isDraggingAxisLabel;
        public bool IsDraggingMeasurementLabel => _isDraggingMeasurementLabel;
        public bool IsMeasurementModeActive => GetPickingMode() >= 6 && GetPickingMode() <= 8;

        #endregion

        #region Events

        /// <summary>
        /// Event raised when the molecule of the active document changes
        /// (new structure loaded, structure transformed, molecule reloaded).
        ///
        /// Used by tool windows (e.g. HydrogenNormalizationWindow)
        /// to auto-refresh their content.
        /// </summary>
        public event Action<Molecule, MonoGameDocument> ActiveMoleculeChanged;

        /// <summary>
        /// Raise the ActiveMoleculeChanged event.
        /// Call after every molecule load/rebuild.
        /// </summary>
        public void RaiseActiveMoleculeChanged(Molecule molecule, MonoGameDocument doc)
        {
            try
            {
                ActiveMoleculeChanged?.Invoke(molecule, doc);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[MainForm] ActiveMoleculeChanged handler error: {ex.Message}");
            }
        }

        #endregion

        #region Constructor

        /// <summary>
        /// Default constructor — used by the designer and normal start (no files).
        /// </summary>
        public MainForm() : this(null)
        {
        }

        /// <summary>
        /// Constructor with a list of files to open after startup (from Main args / double-click / IPC).
        /// </summary>
        public MainForm(List<string> startupFiles)
        {
            Instance = this;
            var flags = Flags.Instance;

            _pendingStartupFiles = startupFiles;

            InitializeComponent();
            this.IsMdiContainer = true;
            this.Name = "MainForm";

            InitializeStyleStrip();
            InitializeViewStrip();
            InitializePickingStrip();
            InitializeMenu();
            UpdateRecentMenu();
            InitializeStatusBar();
            InitializeDockContainer();
            InitializeDocking();
            InitializeFileDrop();

            // ⭐ NEW: Timer to drain SafeDebugLogger once per second
            InitializeLogDrainTimer();

            this.Load += MainForm_Load;
            this.Shown += MainForm_Shown;
            this.Resize += MainForm_Resize;
            // FormClosing is subscribed in InitializeComponent (MainForm.Designer.cs). Until 3.7.6 it
            // was subscribed here as well, so the whole exit cleanup and settings save ran twice.
            this.AutoScaleMode = AutoScaleMode.None;
        }

        #endregion

        #region Form Events

        private void MainForm_Load(object sender, EventArgs e)
        {
            LoadDockLayout();

            this.BeginInvoke(new Action(() =>
            {
                CreateSampleWindows();
                SetStatus("Ready", "Structures: 0", "✅");
            }));
        }

        /// <summary>
        /// ⭐ Opens the files passed in the Main arguments — only once the window is visible
        /// and GameWindow has an initialised GraphicsDevice.
        /// </summary>
        private void MainForm_Shown(object sender, EventArgs e)
        {
            if (_pendingStartupFiles == null || _pendingStartupFiles.Count == 0)
                return;

            var files = _pendingStartupFiles;
            _pendingStartupFiles = null;   // only once

            // Deferred call — DockPanel + GameWindow must be ready
            this.BeginInvoke(new Action(() =>
            {
                foreach (var path in files)
                {
                    try
                    {
                        System.Diagnostics.Debug.WriteLine(
                            $"[MainForm.Shown] Opening startup file: {path}");

                        OpenFileInternal(path);
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine(
                            $"[MainForm.Shown] Error opening '{path}': {ex.Message}");

                        MessageBox.Show(
                            $"Failed to open file:\n{path}\n\n{ex.Message}",
                            "TAL",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Error);
                    }
                }
            }));
        }

        private void MainForm_Resize(object sender, EventArgs e)
        {
            if (_dockPanel != null && _structureListWindow != null && !_structureListWindow.IsHidden)
            {
                _dockPanel.DockRightPortion = 0.35;
            }
        }

        private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            _isClosing = true;

            // ⭐ Stop SafeDebugLogger drain timer and flush remaining logs
            StopLogDrainTimer();

            SaveDockLayout();

            try
            {
                var documents = _dockPanel.Documents.ToList();

                for (int i = documents.Count - 1; i >= 0; i--)
                {
                    if (documents[i] is MonoGameDocument monoDoc)
                    {
                        try
                        {
                            // release the GameWindow (GPU) first, then close the document;
                            // DisposeGameWindowOnce is idempotent, so Close() does not repeat it
                            monoDoc.DisposeGameWindowOnce();
                            monoDoc.Close();
                        }
                        catch (Exception ex)
                        {
                            System.Diagnostics.Debug.WriteLine($"[MainForm] Error closing document: {ex.Message}");
                        }
                    }
                }

                StructureStorage.Instance.Clear();

                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();

                System.Diagnostics.Debug.WriteLine("[MainForm] Cleanup completed");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MainForm] Error during cleanup: {ex.Message}");
                System.Diagnostics.Debug.WriteLine($"[MainForm] Stack: {ex.StackTrace}");
            }

            try
            {
                Flags.Instance.SaveForce();
                System.Diagnostics.Debug.WriteLine("[MainForm] Settings saved on exit");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MainForm] Error saving settings: {ex.Message}");
            }
        }

        #endregion

        #region Log Drain Timer (SafeDebugLogger)

 

 

        #endregion

        #region Public Methods — File Open (unified)

        /// <summary>
        /// ⭐ Shared file-open logic — used via:
        ///   - OnOpen (menu File → Open)
        ///   - OpenRecentFile (menu Open Recent)
        ///   - MainForm_Shown (Main arguments / double-click)
        ///   - Pipe server (second process with files)
        ///   - Drag & drop
        ///   - Structure list → Open (askWhenMultiple = false: opens every structure)
        ///
        /// Returns true when the file was loaded (regardless of how many structures).
        /// </summary>
        /// <summary>
        /// Above this number of structures in one file, "open all" is not offered: the structures are
        /// listed (header only) and opened one by one from the Structures window.
        /// </summary>
        public const int MaxStructuresToOpenAtOnce = 10;

        public bool OpenFileInternal(string filePath, bool askWhenMultiple = true)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                return false;

            if (!File.Exists(filePath))
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[MainForm] OpenFileInternal: file does not exist: {filePath}");
                return false;
            }

            SetStatus("Loading...", $"Structures: {StructureStorage.Instance.StructureCount}", "⏳");
            SetProgressIndeterminate(true);
            // repaint only the status bar; Application.DoEvents() also processed user input here,
            // so a second open / window close could re-enter this method mid-load
            _statusStrip?.Refresh();

            try
            {
                var storage = StructureStorage.Instance;

                if (!storage.LoadFile(filePath))
                {
                    SetStatus("Load error", $"Structures: {storage.StructureCount}", "❌");
                    MessageBox.Show(
                        $"Failed to load file:\n{filePath}",
                        "Error",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                    return false;
                }

                _structureListWindow?.UpdateList();
                AddToRecentFiles(filePath);

                // 1) Structures by full path
                var structures = storage.GetStructuresFromFile(filePath);

                // 2) Fallback by file name
                if (structures == null || structures.Count == 0)
                {
                    string fileName = Path.GetFileName(filePath);
                    structures = storage.GetStructuresBySourceFileName(fileName);
                }

                if (structures == null || structures.Count == 0)
                {
                    SetStatus($"Loaded: {Path.GetFileName(filePath)} (0 structures)",
                              $"Structures: {storage.StructureCount}", "⚠️");
                    return false;
                }

                // ⭐ Single structure — open without asking
                if (structures.Count == 1)
                {
                    OpenStructureInNewWindow(structures[0]);
                    SetStatus($"Opened: {structures[0].Name}",
                              $"Structures: {storage.StructureCount}", "🔬");
                    return true;
                }

                // ⭐ Many structures (multi-CIF): they are listed in the Structures window from
                //    their headers only; a 3D window for each of them would freeze the program.
                if (structures.Count > MaxStructuresToOpenAtOnce)
                {
                    ShowStructureListWindow();

                    var open = !askWhenMultiple ? DialogResult.Yes : MessageBox.Show(
                        $"Found {structures.Count} structures in file:\n{Path.GetFileName(filePath)}\n\n" +
                        "They are listed in the Structures window. A structure is read only when you open it " +
                        "(double-click, or Open).\n\n" +
                        "YES — open the first structure now\n" +
                        "NO  — only list them",
                        "Multiple structures in file",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Information);

                    if (open == DialogResult.Yes)
                        OpenStructureInNewWindow(structures[0]);

                    SetStatus($"Listed {structures.Count} structures from {Path.GetFileName(filePath)}",
                              $"Structures: {storage.StructureCount}", "📋");
                    return true;
                }

                // ⭐ Multiple structures — ask the user (or open all when not asking)
                var choice = !askWhenMultiple ? DialogResult.Yes : MessageBox.Show(
                    $"Found {structures.Count} structures in file:\n{Path.GetFileName(filePath)}\n\n" +
                    $"YES     — open ALL\n" +
                    $"NO      — open only the first\n" +
                    $"CANCEL — open none",
                    "Multiple structures in file",
                    MessageBoxButtons.YesNoCancel,
                    MessageBoxIcon.Question);

                if (choice == DialogResult.Yes)
                {
                    foreach (var s in structures)
                        OpenStructureInNewWindow(s);

                    SetStatus($"Opened all {structures.Count} structures from {Path.GetFileName(filePath)}",
                              $"Structures: {storage.StructureCount}", "🔬");
                    return true;
                }
                else if (choice == DialogResult.No)
                {
                    OpenStructureInNewWindow(structures[0]);
                    SetStatus($"Opened: {structures[0].Name}",
                              $"Structures: {storage.StructureCount}", "🔬");
                    return true;
                }
                else
                {
                    SetStatus($"Loaded: {Path.GetFileName(filePath)} ({structures.Count} structures in storage)",
                              $"Structures: {storage.StructureCount}", "ℹ️");
                    return true;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error loading file: {ex.Message}", "Error",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                SetStatus("Load error", $"Structures: {StructureStorage.Instance.StructureCount}", "❌");
                return false;
            }
            finally
            {
                SetProgressIndeterminate(false);
            }
        }

        #endregion

        #region Public Methods — View / Status

        public void RefreshActiveView()
        {
            RefreshActiveDocument();
        }

        public void SetStatus(string left, string center, string right = "✅")
        {
            if (_statusLabelLeft != null) _statusLabelLeft.Text = left;
            if (_statusLabelCenter != null) _statusLabelCenter.Text = center;
            if (_statusLabelRight != null) _statusLabelRight.Text = right;
        }

        public void SetProgress(int value)
        {
            if (_statusProgressBar != null)
                _statusProgressBar.Value = Math.Clamp(value, 0, 100);
        }

        public void SetProgressIndeterminate(bool active)
        {
            if (_statusProgressBar != null)
                _statusProgressBar.Style = active ? ProgressBarStyle.Marquee : ProgressBarStyle.Continuous;
        }

        public Molecule GetActiveMolecule()
        {
            var active = _dockPanel?.ActiveDocument as MonoGameDocument;
            if (active == null) return null;
            return active.GetMolecule();
        }

        public Camera GetActiveCamera()
        {
            var active = _dockPanel?.ActiveDocument as MonoGameDocument;
            if (active == null) return null;
            return active.GetCamera();
        }

        public Measure GetActiveMeasure()
        {
            var active = _dockPanel?.ActiveDocument as MonoGameDocument;
            if (active == null) return null;
            return active.GetMeasure();
        }

        public MonoGameDocument GetActiveDocument()
        {
            return _dockPanel.ActiveDocument as MonoGameDocument;
        }

        public DockPanel GetDockPanel() => _dockPanel;

        public int GetPickingMode()
        {
            return _pickingModeComboBox?.SelectedIndex ?? -1;
        }

        public void UpdateStyleForActiveDocument()
        {
            var active = GetActiveDocument();
            if (active != null)
            {
                int style = _styleComboBox.SelectedIndex;
                active.SetStyle(style);
            }
        }

        public void RefreshActiveDocument()
        {
            var doc = GetActiveDocument();
            doc?.RefreshView();
        }

        public void RefreshAllDocuments()
        {
            var dockPanel = GetDockPanel();
            if (dockPanel == null) return;

            foreach (var doc in dockPanel.Documents)
            {
                if (doc is MonoGameDocument monoDoc)
                {
                    monoDoc.RefreshView();
                }
            }
        }

        /// <summary>
        /// Force full 3D scene re-init (reset Progressive AA + refresh).
        /// Use ONLY on a real geometry change.
        /// </summary>
        public void InvalidateScene3D()
        {
            var dockPanel = GetDockPanel();
            if (dockPanel == null) return;

            Flags.Instance.VisualRevision++;

            foreach (var doc in dockPanel.Documents)
            {
                if (doc is MonoGameDocument monoDoc)
                {
                    monoDoc.RefreshView();
                }
            }
        }

        public void ApplyStyleToOverlaySelection(int styleIndex)
        {
            var win = GetMoleculeOverlayWindow();
            win.ApplyStyleToSelectedMolecule(styleIndex);
        }

        public void SetColorModeForSelectedAtoms(int colorMode)
        {
            var molecule = GetActiveMolecule();
            if (molecule == null || molecule.NumberOfAtoms == 0) return;

            int selectedCount = 0;
            for (int i = 0; i < molecule.NumberOfAtoms; i++)
            {
                if (molecule.atom[i].selected) selectedCount++;
            }

            Flags.Instance.show_properity = colorMode;
            RefreshActiveDocument();
            SetStatus(selectedCount > 0
                          ? $"Changed colors for {selectedCount} selected atoms"
                          : "Changed colors for all atoms",
                      $"Structures: {StructureStorage.Instance.StructureCount}", "🌈");
        }

        public void UpdateOverlayColors()
        {
            var win = GetMoleculeOverlayWindow();
            foreach (var mol in win._overlayManager.OverlayMolecules)
            {
                for (int i = 0; i < mol.WorkingAtoms.Count; i++)
                {
                    var atom = mol.WorkingAtoms[i];
                    atom.CustomColor = mol.Color;
                    mol.WorkingAtoms[i] = atom;
                }
            }
            win.RefreshList();
            win.RefreshOverlayView();
        }

        #endregion

        #region Public Methods — Thread-safe Wrappers
        //
        // Two families with different timing (both drop the call when the form is
        // disposed or has no handle yet):
        //
        //   SetStatusSafe / SetProgressSafe / SetProgressIndeterminateSafe
        //     → on the UI thread the update runs immediately; from another thread it is
        //       posted with BeginInvoke.
        //
        //   PostStatus / PostProgress / PostProgressIndeterminate
        //     → always posted with BeginInvoke (fire-and-forget), also from the UI thread,
        //       so the update lands after the code that is running now.
        //

        public void SetStatusSafe(string left, string center = "", string right = "✅")
            => RunOnUiThread(() => SetStatus(left, center, right), alwaysPost: false);

        public void SetProgressSafe(int value)
            => RunOnUiThread(() => SetProgress(value), alwaysPost: false);

        public void SetProgressIndeterminateSafe(bool active)
            => RunOnUiThread(() => SetProgressIndeterminate(active), alwaysPost: false);

        public void PostStatus(string left, string center = "", string right = "✅")
            => RunOnUiThread(() => SetStatus(left, center, right), alwaysPost: true);

        public void PostProgress(int value)
            => RunOnUiThread(() => SetProgress(value), alwaysPost: true);

        public void PostProgressIndeterminate(bool active)
            => RunOnUiThread(() => SetProgressIndeterminate(active), alwaysPost: true);

        /// <summary>
        /// Runs <paramref name="action"/> on the UI thread: directly when already on it and
        /// <paramref name="alwaysPost"/> is false, otherwise through BeginInvoke. Does nothing when
        /// the form is disposed or its handle does not exist; races with disposal are ignored.
        /// </summary>
        private void RunOnUiThread(Action action, bool alwaysPost)
        {
            if (IsDisposed || !IsHandleCreated) return;

            if (!alwaysPost && !InvokeRequired)
            {
                action();
                return;
            }

            try { BeginInvoke(action); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        #endregion

        #region SizeChanged

        private void MainForm_SizeChanged(object sender, EventArgs e)
        {
            Flags.Instance.VisualRevision++;
        }

        #endregion
    }
}
