// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Powder diffraction module: PowderDiffractionWindow.Designer.

namespace Tal.Forms
{
    partial class PowderDiffractionWindow
    {
        private System.ComponentModel.IContainer components = null;

        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            if (disposing && _plotBitmap != null)
            {
                _plotBitmap.Dispose();
            }
            base.Dispose(disposing);
        }

        private void InitializeComponent()
        {
            components = new System.ComponentModel.Container();
            panelPlot = new BufferedPanel();
            panelControls = new System.Windows.Forms.Panel();
            groupBoxRange = new System.Windows.Forms.GroupBox();
            labelMinTheta = new System.Windows.Forms.Label();
            numericMinTheta = new System.Windows.Forms.NumericUpDown();
            labelMaxTheta = new System.Windows.Forms.Label();
            numericMaxTheta = new System.Windows.Forms.NumericUpDown();
            labelRangeD = new System.Windows.Forms.Label();
            groupBoxPeak = new System.Windows.Forms.GroupBox();
            labelFWHM = new System.Windows.Forms.Label();
            numericFWHM = new System.Windows.Forms.NumericUpDown();
            labelProfile = new System.Windows.Forms.Label();
            comboProfile = new System.Windows.Forms.ComboBox();
            labelResolution = new System.Windows.Forms.Label();
            numericResolution = new System.Windows.Forms.NumericUpDown();
            groupBoxSource = new System.Windows.Forms.GroupBox();
            labelRadiation = new System.Windows.Forms.Label();
            comboRadiation = new System.Windows.Forms.ComboBox();
            labelSource = new System.Windows.Forms.Label();
            comboSource = new System.Windows.Forms.ComboBox();
            labelEnergy = new System.Windows.Forms.Label();
            numericEnergy = new System.Windows.Forms.NumericUpDown();
            labelEnergyInfo = new System.Windows.Forms.Label();
            labelRadiationNote = new System.Windows.Forms.Label();
            groupBoxDebye = new System.Windows.Forms.GroupBox();
            labelDebyeWaller = new System.Windows.Forms.Label();
            numericDebyeWaller = new System.Windows.Forms.NumericUpDown();
            trackDebyeWaller = new System.Windows.Forms.TrackBar();
            chkUseAtomicU = new System.Windows.Forms.CheckBox();
            chkIsotropicAdp = new System.Windows.Forms.CheckBox();
            groupBoxDisplay = new System.Windows.Forms.GroupBox();
            chkShowDScale = new System.Windows.Forms.CheckBox();
            chkShowBackground = new System.Windows.Forms.CheckBox();
            chkLPCorrection = new System.Windows.Forms.CheckBox();
            groupBoxHover = new System.Windows.Forms.GroupBox();
            labelStatus = new System.Windows.Forms.Label();
            labelPeakCount = new System.Windows.Forms.Label();
            btnCopy = new System.Windows.Forms.Button();
            btnExport = new System.Windows.Forms.Button();
            labelHoverInfo = new System.Windows.Forms.Label();
            labelHoverDetail = new System.Windows.Forms.Label();
            toolTip = new ToolTip(components);
            panelControls.SuspendLayout();
            groupBoxRange.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)numericMinTheta).BeginInit();
            ((System.ComponentModel.ISupportInitialize)numericMaxTheta).BeginInit();
            groupBoxPeak.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)numericResolution).BeginInit();
            ((System.ComponentModel.ISupportInitialize)numericFWHM).BeginInit();
            groupBoxSource.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)numericEnergy).BeginInit();
            groupBoxDebye.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)numericDebyeWaller).BeginInit();
            ((System.ComponentModel.ISupportInitialize)trackDebyeWaller).BeginInit();
            groupBoxDisplay.SuspendLayout();
            groupBoxHover.SuspendLayout();
            panelPlot.SuspendLayout();
            SuspendLayout();
            // 
            // panelControls: six group boxes side by side, scrolls horizontally when the window is narrow
            // 
            panelControls.AutoScroll = true;
            panelControls.BackColor = SystemColors.Control;
            panelControls.Controls.Add(groupBoxRange);
            panelControls.Controls.Add(groupBoxPeak);
            panelControls.Controls.Add(groupBoxSource);
            panelControls.Controls.Add(groupBoxDebye);
            panelControls.Controls.Add(groupBoxDisplay);
            panelControls.Controls.Add(groupBoxHover);
            panelControls.Dock = DockStyle.Bottom;
            panelControls.Location = new Point(0, 366);
            panelControls.Margin = new Padding(3, 4, 3, 4);
            panelControls.Name = "panelControls";
            panelControls.Size = new Size(1324, 178);
            panelControls.TabIndex = 1;
            // 
            // groupBoxRange
            // 
            groupBoxRange.Controls.Add(labelMinTheta);
            groupBoxRange.Controls.Add(numericMinTheta);
            groupBoxRange.Controls.Add(labelMaxTheta);
            groupBoxRange.Controls.Add(numericMaxTheta);
            groupBoxRange.Controls.Add(labelRangeD);
            groupBoxRange.Location = new Point(8, 6);
            groupBoxRange.Margin = new Padding(3, 4, 3, 4);
            groupBoxRange.Name = "groupBoxRange";
            groupBoxRange.Padding = new Padding(3, 4, 3, 4);
            groupBoxRange.Size = new Size(178, 164);
            groupBoxRange.TabStop = false;
            groupBoxRange.Text = "Range 2θ (°)";
            labelMinTheta.Location = new Point(8, 26);
            labelMinTheta.Name = "labelMinTheta";
            labelMinTheta.Size = new Size(50, 27);
            labelMinTheta.Text = "Min:";
            labelMinTheta.TextAlign = ContentAlignment.MiddleLeft;
            numericMinTheta.DecimalPlaces = 1;
            numericMinTheta.Location = new Point(60, 26);
            numericMinTheta.Margin = new Padding(3, 4, 3, 4);
            numericMinTheta.Maximum = new decimal(new int[] { 90, 0, 0, 0 });
            numericMinTheta.Minimum = new decimal(new int[] { 0, 0, 0, 0 });
            numericMinTheta.Name = "numericMinTheta";
            numericMinTheta.Size = new Size(108, 27);
            numericMinTheta.Value = new decimal(new int[] { 5, 0, 0, 0 });
            labelMaxTheta.Location = new Point(8, 60);
            labelMaxTheta.Name = "labelMaxTheta";
            labelMaxTheta.Size = new Size(50, 27);
            labelMaxTheta.Text = "Max:";
            labelMaxTheta.TextAlign = ContentAlignment.MiddleLeft;
            numericMaxTheta.DecimalPlaces = 1;
            numericMaxTheta.Location = new Point(60, 60);
            numericMaxTheta.Margin = new Padding(3, 4, 3, 4);
            numericMaxTheta.Maximum = new decimal(new int[] { 180, 0, 0, 0 });
            numericMaxTheta.Minimum = new decimal(new int[] { 0, 0, 0, 0 });
            numericMaxTheta.Name = "numericMaxTheta";
            numericMaxTheta.Size = new Size(108, 27);
            numericMaxTheta.Value = new decimal(new int[] { 90, 0, 0, 0 });
            labelRangeD.Location = new Point(8, 94);
            labelRangeD.Name = "labelRangeD";
            labelRangeD.Size = new Size(162, 60);
            labelRangeD.Text = "d: -";
            labelRangeD.TextAlign = ContentAlignment.MiddleLeft;
            labelRangeD.Font = new Font("Segoe UI", 8F);
            labelRangeD.ForeColor = Color.Gray;
            labelRangeD.TextAlign = ContentAlignment.TopLeft;
            // 
            // groupBoxPeak
            // 
            groupBoxPeak.Controls.Add(labelFWHM);
            groupBoxPeak.Controls.Add(numericFWHM);
            groupBoxPeak.Controls.Add(labelProfile);
            groupBoxPeak.Controls.Add(comboProfile);
            groupBoxPeak.Controls.Add(labelResolution);
            groupBoxPeak.Controls.Add(numericResolution);
            groupBoxPeak.Location = new Point(192, 6);
            groupBoxPeak.Margin = new Padding(3, 4, 3, 4);
            groupBoxPeak.Name = "groupBoxPeak";
            groupBoxPeak.Padding = new Padding(3, 4, 3, 4);
            groupBoxPeak.Size = new Size(240, 164);
            groupBoxPeak.TabStop = false;
            groupBoxPeak.Text = "Peak parameters";
            labelFWHM.Location = new Point(8, 26);
            labelFWHM.Name = "labelFWHM";
            labelFWHM.Size = new Size(108, 27);
            labelFWHM.Text = "FWHM:";
            labelFWHM.TextAlign = ContentAlignment.MiddleLeft;
            numericFWHM.DecimalPlaces = 2;
            numericFWHM.Location = new Point(118, 26);
            numericFWHM.Margin = new Padding(3, 4, 3, 4);
            numericFWHM.Maximum = new decimal(new int[] { 10, 0, 0, 0 });
            numericFWHM.Minimum = new decimal(new int[] { 1, 0, 0, 131072 });
            numericFWHM.Name = "numericFWHM";
            numericFWHM.Size = new Size(114, 27);
            numericFWHM.Value = new decimal(new int[] { 5, 0, 0, 65536 });
            numericFWHM.Increment = new decimal(new int[] { 1, 0, 0, 131072 });
            labelProfile.Location = new Point(8, 60);
            labelProfile.Name = "labelProfile";
            labelProfile.Size = new Size(108, 27);
            labelProfile.Text = "Profile:";
            labelProfile.TextAlign = ContentAlignment.MiddleLeft;
            comboProfile.DropDownStyle = ComboBoxStyle.DropDownList;
            comboProfile.Location = new Point(118, 60);
            comboProfile.Margin = new Padding(3, 4, 3, 4);
            comboProfile.Name = "comboProfile";
            comboProfile.Size = new Size(114, 28);
            comboProfile.Items.AddRange(new object[] { "Gaussian", "Lorentzian", "Pseudo-Voigt" });
            labelResolution.Location = new Point(8, 94);
            labelResolution.Name = "labelResolution";
            labelResolution.Size = new Size(108, 27);
            labelResolution.Text = "Points / pixel:";
            labelResolution.TextAlign = ContentAlignment.MiddleLeft;
            numericResolution.DecimalPlaces = 0;
            numericResolution.Location = new Point(118, 94);
            numericResolution.Margin = new Padding(3, 4, 3, 4);
            numericResolution.Maximum = new decimal(new int[] { 10, 0, 0, 0 });
            numericResolution.Minimum = new decimal(new int[] { 1, 0, 0, 0 });
            numericResolution.Name = "numericResolution";
            numericResolution.Size = new Size(114, 27);
            numericResolution.Value = new decimal(new int[] { 6, 0, 0, 0 });
            // 
            // groupBoxSource (radiation)
            // 
            groupBoxSource.Controls.Add(labelRadiation);
            groupBoxSource.Controls.Add(comboRadiation);
            groupBoxSource.Controls.Add(labelSource);
            groupBoxSource.Controls.Add(comboSource);
            groupBoxSource.Controls.Add(labelEnergy);
            groupBoxSource.Controls.Add(numericEnergy);
            groupBoxSource.Controls.Add(labelEnergyInfo);
            groupBoxSource.Controls.Add(labelRadiationNote);
            groupBoxSource.Location = new Point(438, 6);
            groupBoxSource.Margin = new Padding(3, 4, 3, 4);
            groupBoxSource.Name = "groupBoxSource";
            groupBoxSource.Padding = new Padding(3, 4, 3, 4);
            groupBoxSource.Size = new Size(304, 164);
            groupBoxSource.TabStop = false;
            groupBoxSource.Text = "Radiation";
            labelRadiation.Location = new Point(8, 26);
            labelRadiation.Name = "labelRadiation";
            labelRadiation.Size = new Size(64, 27);
            labelRadiation.Text = "Type:";
            labelRadiation.TextAlign = ContentAlignment.MiddleLeft;
            comboRadiation.DropDownStyle = ComboBoxStyle.DropDownList;
            comboRadiation.Location = new Point(74, 26);
            comboRadiation.Margin = new Padding(3, 4, 3, 4);
            comboRadiation.Name = "comboRadiation";
            comboRadiation.Size = new Size(222, 28);
            comboRadiation.Items.AddRange(new object[] { "X-ray", "Neutron", "Electron" });
            labelSource.Location = new Point(8, 60);
            labelSource.Name = "labelSource";
            labelSource.Size = new Size(64, 27);
            labelSource.Text = "Source:";
            labelSource.TextAlign = ContentAlignment.MiddleLeft;
            comboSource.DropDownStyle = ComboBoxStyle.DropDownList;
            comboSource.Location = new Point(74, 60);
            comboSource.Margin = new Padding(3, 4, 3, 4);
            comboSource.Name = "comboSource";
            comboSource.Size = new Size(222, 28);
            labelEnergy.Location = new Point(8, 94);
            labelEnergy.Name = "labelEnergy";
            labelEnergy.Size = new Size(64, 27);
            labelEnergy.Text = "λ (Å):";
            labelEnergy.TextAlign = ContentAlignment.MiddleLeft;
            numericEnergy.DecimalPlaces = 4;
            numericEnergy.Location = new Point(74, 94);
            numericEnergy.Margin = new Padding(3, 4, 3, 4);
            numericEnergy.Maximum = new decimal(new int[] { 3000, 0, 0, 0 });
            numericEnergy.Minimum = new decimal(new int[] { 1, 0, 0, 131072 });
            numericEnergy.Name = "numericEnergy";
            numericEnergy.Size = new Size(100, 27);
            numericEnergy.Value = new decimal(new int[] { 15406, 0, 0, 262144 });
            numericEnergy.Increment = new decimal(new int[] { 1, 0, 0, 196608 });
            labelEnergyInfo.Location = new Point(180, 94);
            labelEnergyInfo.Name = "labelEnergyInfo";
            labelEnergyInfo.Size = new Size(116, 27);
            labelEnergyInfo.Text = "8.048 keV";
            labelEnergyInfo.TextAlign = ContentAlignment.MiddleLeft;
            labelRadiationNote.Location = new Point(8, 128);
            labelRadiationNote.Name = "labelRadiationNote";
            labelRadiationNote.Size = new Size(288, 30);
            labelRadiationNote.Text = "";
            labelRadiationNote.TextAlign = ContentAlignment.MiddleLeft;
            labelRadiationNote.Font = new Font("Segoe UI", 8F);
            labelRadiationNote.ForeColor = Color.Gray;
            labelRadiationNote.TextAlign = ContentAlignment.TopLeft;
            // 
            // groupBoxDebye (displacement parameters)
            // 
            groupBoxDebye.Controls.Add(labelDebyeWaller);
            groupBoxDebye.Controls.Add(numericDebyeWaller);
            groupBoxDebye.Controls.Add(trackDebyeWaller);
            groupBoxDebye.Controls.Add(chkUseAtomicU);
            groupBoxDebye.Controls.Add(chkIsotropicAdp);
            groupBoxDebye.Location = new Point(748, 6);
            groupBoxDebye.Margin = new Padding(3, 4, 3, 4);
            groupBoxDebye.Name = "groupBoxDebye";
            groupBoxDebye.Padding = new Padding(3, 4, 3, 4);
            groupBoxDebye.Size = new Size(246, 164);
            groupBoxDebye.TabStop = false;
            groupBoxDebye.Text = "Displacement (ADP)";
            labelDebyeWaller.Location = new Point(8, 26);
            labelDebyeWaller.Name = "labelDebyeWaller";
            labelDebyeWaller.Size = new Size(64, 27);
            labelDebyeWaller.Text = "Scale ×:";
            labelDebyeWaller.TextAlign = ContentAlignment.MiddleLeft;
            numericDebyeWaller.DecimalPlaces = 2;
            numericDebyeWaller.Location = new Point(74, 26);
            numericDebyeWaller.Margin = new Padding(3, 4, 3, 4);
            numericDebyeWaller.Maximum = new decimal(new int[] { 10, 0, 0, 0 });
            numericDebyeWaller.Minimum = new decimal(new int[] { 0, 0, 0, 0 });
            numericDebyeWaller.Name = "numericDebyeWaller";
            numericDebyeWaller.Size = new Size(90, 27);
            numericDebyeWaller.Value = new decimal(new int[] { 100, 0, 0, 131072 });
            numericDebyeWaller.Increment = new decimal(new int[] { 1, 0, 0, 131072 });
            numericDebyeWaller.ValueChanged += NumericDebyeWaller_ValueChanged;
            trackDebyeWaller.AutoSize = false;
            trackDebyeWaller.Location = new Point(8, 56);
            trackDebyeWaller.Margin = new Padding(3, 4, 3, 4);
            trackDebyeWaller.Maximum = 100;
            trackDebyeWaller.Name = "trackDebyeWaller";
            trackDebyeWaller.Size = new Size(230, 40);
            trackDebyeWaller.TickFrequency = 10;
            trackDebyeWaller.Value = 10;
            trackDebyeWaller.Scroll += TrackDebyeWaller_Scroll;
            chkUseAtomicU.AutoSize = false;
            chkUseAtomicU.Location = new Point(10, 102);
            chkUseAtomicU.Margin = new Padding(3, 4, 3, 4);
            chkUseAtomicU.Name = "chkUseAtomicU";
            chkUseAtomicU.Size = new Size(230, 24);
            chkUseAtomicU.Text = "Use atomic U from file";
            chkUseAtomicU.UseVisualStyleBackColor = true;
            chkUseAtomicU.Checked = true;
            chkUseAtomicU.CheckState = CheckState.Checked;
            chkIsotropicAdp.AutoSize = false;
            chkIsotropicAdp.Location = new Point(10, 130);
            chkIsotropicAdp.Margin = new Padding(3, 4, 3, 4);
            chkIsotropicAdp.Name = "chkIsotropicAdp";
            chkIsotropicAdp.Size = new Size(230, 24);
            chkIsotropicAdp.Text = "Isotropic ADP (Uiso / Ueq)";
            chkIsotropicAdp.UseVisualStyleBackColor = true;
            chkIsotropicAdp.Checked = true;
            chkIsotropicAdp.CheckState = CheckState.Checked;
            // 
            // groupBoxDisplay
            // 
            groupBoxDisplay.Controls.Add(chkShowDScale);
            groupBoxDisplay.Controls.Add(chkShowBackground);
            groupBoxDisplay.Controls.Add(chkLPCorrection);
            groupBoxDisplay.Location = new Point(1000, 6);
            groupBoxDisplay.Margin = new Padding(3, 4, 3, 4);
            groupBoxDisplay.Name = "groupBoxDisplay";
            groupBoxDisplay.Padding = new Padding(3, 4, 3, 4);
            groupBoxDisplay.Size = new Size(150, 164);
            groupBoxDisplay.TabStop = false;
            groupBoxDisplay.Text = "Display options";
            chkShowDScale.AutoSize = false;
            chkShowDScale.Location = new Point(10, 26);
            chkShowDScale.Margin = new Padding(3, 4, 3, 4);
            chkShowDScale.Name = "chkShowDScale";
            chkShowDScale.Size = new Size(134, 24);
            chkShowDScale.Text = "Show d scale";
            chkShowDScale.UseVisualStyleBackColor = true;
            chkShowBackground.AutoSize = false;
            chkShowBackground.Location = new Point(10, 56);
            chkShowBackground.Margin = new Padding(3, 4, 3, 4);
            chkShowBackground.Name = "chkShowBackground";
            chkShowBackground.Size = new Size(134, 24);
            chkShowBackground.Text = "Background";
            chkShowBackground.UseVisualStyleBackColor = true;
            chkShowBackground.Checked = true;
            chkShowBackground.CheckState = CheckState.Checked;
            chkLPCorrection.AutoSize = false;
            chkLPCorrection.Location = new Point(10, 86);
            chkLPCorrection.Margin = new Padding(3, 4, 3, 4);
            chkLPCorrection.Name = "chkLPCorrection";
            chkLPCorrection.Size = new Size(134, 24);
            chkLPCorrection.Text = "LP correction";
            chkLPCorrection.UseVisualStyleBackColor = true;
            chkLPCorrection.Checked = true;
            chkLPCorrection.CheckState = CheckState.Checked;
            // 
            // groupBoxHover (info and buttons)
            // 
            groupBoxHover.Controls.Add(labelStatus);
            groupBoxHover.Controls.Add(labelPeakCount);
            groupBoxHover.Controls.Add(btnCopy);
            groupBoxHover.Controls.Add(btnExport);
            groupBoxHover.Location = new Point(1156, 6);
            groupBoxHover.Margin = new Padding(3, 4, 3, 4);
            groupBoxHover.Name = "groupBoxHover";
            groupBoxHover.Padding = new Padding(3, 4, 3, 4);
            groupBoxHover.Size = new Size(160, 164);
            groupBoxHover.TabStop = false;
            groupBoxHover.Text = "Info";
            labelStatus.Location = new Point(8, 24);
            labelStatus.Name = "labelStatus";
            labelStatus.Size = new Size(146, 40);
            labelStatus.Text = "Ready";
            labelStatus.TextAlign = ContentAlignment.MiddleLeft;
            labelStatus.Font = new Font("Segoe UI", 8F);
            labelStatus.ForeColor = Color.Gray;
            labelStatus.TextAlign = ContentAlignment.TopLeft;
            labelPeakCount.Location = new Point(8, 66);
            labelPeakCount.Name = "labelPeakCount";
            labelPeakCount.Size = new Size(146, 22);
            labelPeakCount.Text = "Peaks: 0";
            labelPeakCount.TextAlign = ContentAlignment.MiddleLeft;
            labelPeakCount.Font = new Font("Segoe UI", 8F);
            labelPeakCount.ForeColor = Color.Gray;
            btnCopy.BackColor = Color.FromArgb(60, 60, 70);
            btnCopy.FlatStyle = FlatStyle.Flat;
            btnCopy.ForeColor = Color.White;
            btnCopy.Location = new Point(8, 120);
            btnCopy.Margin = new Padding(3, 4, 3, 4);
            btnCopy.Name = "btnCopy";
            btnCopy.Size = new Size(70, 31);
            btnCopy.Text = "📋 Copy";
            btnCopy.UseVisualStyleBackColor = false;
            btnExport.BackColor = Color.FromArgb(60, 60, 70);
            btnExport.FlatStyle = FlatStyle.Flat;
            btnExport.ForeColor = Color.White;
            btnExport.Location = new Point(82, 120);
            btnExport.Margin = new Padding(3, 4, 3, 4);
            btnExport.Name = "btnExport";
            btnExport.Size = new Size(72, 31);
            btnExport.Text = "📁 Export";
            btnExport.UseVisualStyleBackColor = false;
            // 
            // panelPlot
            // 
            panelPlot.BackColor = Color.White;
            panelPlot.Controls.Add(labelHoverDetail);
            panelPlot.Controls.Add(labelHoverInfo);
            panelPlot.Dock = DockStyle.Fill;
            panelPlot.Location = new Point(0, 0);
            panelPlot.Margin = new Padding(3, 4, 3, 4);
            panelPlot.Name = "panelPlot";
            panelPlot.Size = new Size(1324, 366);
            panelPlot.TabIndex = 0;
            panelPlot.Paint += PanelPlot_Paint;
            panelPlot.MouseDown += PanelPlot_MouseDown;
            panelPlot.MouseLeave += PanelPlot_MouseLeave;
            panelPlot.MouseMove += PanelPlot_MouseMove;
            panelPlot.MouseUp += PanelPlot_MouseUp;
            panelPlot.Resize += PanelPlot_Resize;
            // 
            // labelHoverInfo / labelHoverDetail: second line of the plot header, right side
            // (the first line, left side, is the radiation / ADP caption drawn in the plot)
            // 
            labelHoverInfo.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            labelHoverInfo.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
            labelHoverInfo.ForeColor = Color.FromArgb(0, 120, 212);
            labelHoverInfo.Location = new Point(804, 24);
            labelHoverInfo.Name = "labelHoverInfo";
            labelHoverInfo.Size = new Size(140, 24);
            labelHoverInfo.TabIndex = 1;
            labelHoverInfo.Text = "2θ: -";
            labelHoverInfo.TextAlign = ContentAlignment.MiddleRight;
            labelHoverDetail.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            labelHoverDetail.Font = new Font("Segoe UI", 8.5F);
            labelHoverDetail.ForeColor = Color.FromArgb(60, 60, 70);
            labelHoverDetail.Location = new Point(948, 24);
            labelHoverDetail.Name = "labelHoverDetail";
            labelHoverDetail.Size = new Size(366, 24);
            labelHoverDetail.TabIndex = 0;
            labelHoverDetail.Text = "d: - | hkl: -";
            labelHoverDetail.TextAlign = ContentAlignment.MiddleLeft;
            // 
            // PowderDiffractionWindow
            // 
            AutoScaleDimensions = new SizeF(8F, 20F);
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(1324, 544);
            Controls.Add(panelPlot);
            Controls.Add(panelControls);
            Margin = new Padding(3, 4, 3, 4);
            MinimumSize = new Size(912, 420);
            Name = "PowderDiffractionWindow";
            Text = "Powder Diffraction";
            FormClosing += PowderDiffractionWindow_FormClosing;
            panelControls.ResumeLayout(false);
            groupBoxRange.ResumeLayout(false);
            ((System.ComponentModel.ISupportInitialize)numericMinTheta).EndInit();
            ((System.ComponentModel.ISupportInitialize)numericMaxTheta).EndInit();
            groupBoxPeak.ResumeLayout(false);
            ((System.ComponentModel.ISupportInitialize)numericResolution).EndInit();
            ((System.ComponentModel.ISupportInitialize)numericFWHM).EndInit();
            groupBoxSource.ResumeLayout(false);
            ((System.ComponentModel.ISupportInitialize)numericEnergy).EndInit();
            groupBoxDebye.ResumeLayout(false);
            ((System.ComponentModel.ISupportInitialize)numericDebyeWaller).EndInit();
            ((System.ComponentModel.ISupportInitialize)trackDebyeWaller).EndInit();
            groupBoxDisplay.ResumeLayout(false);
            groupBoxHover.ResumeLayout(false);
            panelPlot.ResumeLayout(false);
            ResumeLayout(false);
        }

        // Control declarations
        private BufferedPanel panelPlot;
        private System.Windows.Forms.Panel panelControls;
        private System.Windows.Forms.GroupBox groupBoxRange;
        private System.Windows.Forms.Label labelMinTheta;
        private System.Windows.Forms.NumericUpDown numericMinTheta;
        private System.Windows.Forms.Label labelMaxTheta;
        private System.Windows.Forms.NumericUpDown numericMaxTheta;
        private System.Windows.Forms.Label labelRangeD;
        private System.Windows.Forms.GroupBox groupBoxPeak;
        private System.Windows.Forms.Label labelFWHM;
        private System.Windows.Forms.NumericUpDown numericFWHM;
        private System.Windows.Forms.Label labelProfile;
        private System.Windows.Forms.ComboBox comboProfile;
        private System.Windows.Forms.Label labelResolution;
        private System.Windows.Forms.NumericUpDown numericResolution;
        private System.Windows.Forms.GroupBox groupBoxSource;
        private System.Windows.Forms.Label labelRadiation;
        private System.Windows.Forms.ComboBox comboRadiation;
        private System.Windows.Forms.Label labelSource;
        private System.Windows.Forms.ComboBox comboSource;
        private System.Windows.Forms.Label labelEnergy;
        private System.Windows.Forms.NumericUpDown numericEnergy;
        private System.Windows.Forms.Label labelEnergyInfo;
        private System.Windows.Forms.Label labelRadiationNote;
        private System.Windows.Forms.GroupBox groupBoxDebye;
        private System.Windows.Forms.Label labelDebyeWaller;
        private System.Windows.Forms.NumericUpDown numericDebyeWaller;
        private System.Windows.Forms.TrackBar trackDebyeWaller;
        private System.Windows.Forms.CheckBox chkUseAtomicU;
        private System.Windows.Forms.CheckBox chkIsotropicAdp;
        private System.Windows.Forms.GroupBox groupBoxDisplay;
        private System.Windows.Forms.CheckBox chkShowDScale;
        private System.Windows.Forms.CheckBox chkShowBackground;
        private System.Windows.Forms.CheckBox chkLPCorrection;
        private System.Windows.Forms.GroupBox groupBoxHover;
        private System.Windows.Forms.Label labelStatus;
        private System.Windows.Forms.Label labelPeakCount;
        private System.Windows.Forms.Button btnCopy;
        private System.Windows.Forms.Button btnExport;
        private System.Windows.Forms.Label labelHoverInfo;
        private System.Windows.Forms.Label labelHoverDetail;
        private System.Windows.Forms.ToolTip toolTip;
    }
}
