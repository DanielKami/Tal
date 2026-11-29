// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Screen capture / export: ScreenshotDialog.

using System;
using System.Windows.Forms;

namespace Tal.Forms
{
    /// <summary>
    /// Dialog for choosing the screenshot settings.
    /// The user chooses the multiplier (1×, 2×, 3×, 4×, 6×, 8×) and the content (scene / full frame).
    /// </summary>
    public partial class ScreenshotDialog : Form
    {
        #region Constants

        /// <summary>Maximum size of a single dimension — consistent with SaveScreenshotScaled.</summary>
        private const int MAX_DIMENSION = 8192;

        /// <summary>
        /// Available multipliers — the order MUST match the indices in cmbScale.
        /// </summary>
        private static readonly float[] SCALE_VALUES = { 1.0f, 2.0f, 3.0f, 4.0f, 6.0f, 8.0f };

        private static readonly string[] SCALE_LABELS =
        {
            "1×   (original)",
            "2×   (HD)",
            "3×",
            "4×   (4K)",
            "6×",
            "8×   (max)"
        };

        #endregion

        #region Private Fields

        private readonly int _baseWidth;
        private readonly int _baseHeight;

        #endregion

        #region Public Properties

        /// <summary>Selected multiplier (1.0, 2.0, 3.0, 4.0, 6.0, 8.0).</summary>
        public float Scale { get; private set; } = 2.0f;

        /// <summary>Whether to save the full frame (with labels and the colour scale)?</summary>
        public bool FullFrame { get; private set; } = true;

        /// <summary>Whether to enable supersampling?</summary>
        public bool Supersample { get; private set; } = false;

        /// <summary>Width of the resulting image in pixels.</summary>
        public int ResultWidth { get; private set; }

        /// <summary>Height of the resulting image in pixels.</summary>
        public int ResultHeight { get; private set; }

        #endregion

        #region Constructor

        /// <summary>
        /// Initialises a new dialog.
        /// </summary>
        /// <param name="baseWidth">Base width (current viewport, e.g. 1200).</param>
        /// <param name="baseHeight">Base height (current viewport, e.g. 800).</param>
        public ScreenshotDialog(int baseWidth, int baseHeight)
        {
            _baseWidth = Math.Max(1, baseWidth);
            _baseHeight = Math.Max(1, baseHeight);

            InitializeComponent();

            InitializeComboItems();
            WireEvents();

            // Default 2×
            cmbScale.SelectedIndex = 1;
            UpdateResolutionLabel();
        }

        #endregion

        #region Initialization

        private void InitializeComboItems()
        {
            cmbScale.Items.Clear();
            foreach (var label in SCALE_LABELS)
                cmbScale.Items.Add(label);
        }

        private void WireEvents()
        {
            cmbScale.SelectedIndexChanged += (s, e) => UpdateResolutionLabel();

            btnSave.Click += (s, e) => CommitSelection();
        }

        #endregion

        #region Logic

        /// <summary>
        /// Reads the current state of the controls and stores it in the properties.
        /// Called when "Save..." is clicked.
        /// </summary>
        private void CommitSelection()
        {
            int idx = cmbScale.SelectedIndex;
            if (idx < 0 || idx >= SCALE_VALUES.Length) idx = 1;

            Scale = SCALE_VALUES[idx];
            FullFrame = radioFull.Checked;
            Supersample = chkSupersample.Checked;

            // Final resolution (taking the limit into account)
            int w = (int)MathF.Round(_baseWidth * Scale);
            int h = (int)MathF.Round(_baseHeight * Scale);

            if (w > MAX_DIMENSION) w = MAX_DIMENSION;
            if (h > MAX_DIMENSION) h = MAX_DIMENSION;

            ResultWidth = w;
            ResultHeight = h;
        }

        /// <summary>
        /// Updates the label with the resulting resolution.
        /// </summary>
        private void UpdateResolutionLabel()
        {
            int idx = cmbScale.SelectedIndex;
            if (idx < 0 || idx >= SCALE_VALUES.Length) idx = 1;

            float scale = SCALE_VALUES[idx];

            int w = (int)MathF.Round(_baseWidth * scale);
            int h = (int)MathF.Round(_baseHeight * scale);

            // Limit
            bool clamped = false;
            if (w > MAX_DIMENSION) { w = MAX_DIMENSION; clamped = true; }
            if (h > MAX_DIMENSION) { h = MAX_DIMENSION; clamped = true; }

            lblResolution.Text = clamped
                ? $"→ {w} × {h} px  (max)"
                : $"→ {w} × {h} px";
        }

        #endregion

        #region Static Helper

        /// <summary>
        /// Shows the dialog and returns the result. A convenient one-liner.
        /// </summary>
        /// <param name="owner">Owner window (e.g. MainForm).</param>
        /// <param name="baseWidth">Base width (current backbuffer, e.g. 1200).</param>
        /// <param name="baseHeight">Base height (current backbuffer, e.g. 800).</param>
        /// <param name="scale">Output: selected multiplier.</param>
        /// <param name="fullFrame">Output: full frame vs 3D scene only.</param>
        /// <param name="supersample">Output: whether supersampling is enabled.</param>
        /// <returns>true if the user clicked "Save...", false if cancelled.</returns>
        public static bool ShowSettings(IWin32Window owner,
                                        int baseWidth, int baseHeight,
                                        out float scale, out bool fullFrame,
                                        out bool supersample)
        {
            using var dlg = new ScreenshotDialog(baseWidth, baseHeight);

            if (dlg.ShowDialog(owner) != DialogResult.OK)
            {
                scale = 2.0f;
                fullFrame = true;
                supersample = false;
                return false;
            }

            scale = dlg.Scale;
            fullFrame = dlg.FullFrame;
            supersample = dlg.Supersample;
            return true;
        }

        #endregion
    }
}