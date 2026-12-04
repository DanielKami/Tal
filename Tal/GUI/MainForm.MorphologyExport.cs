// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// MainForm partial: File > Save Screenshot and File > Export to POV-Ray for the crystal morphology window (since 3.7.8).

namespace Tal
{
    public partial class MainForm
    {
        private void ExportMorphologyPovRay(Tal.Morphology.MorphologyDocument doc)
        {
            using var dialog = new SaveFileDialog
            {
                Filter = "POV-Ray scene (*.pov)|*.pov|All files (*.*)|*.*",
                Title = "Export crystal morphology to POV-Ray",
                FileName = doc.ExportBaseName + ".pov"
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            SetStatus("Exporting POV-Ray...", "", "⏳");
            SetProgressIndeterminate(true);
            try
            {
                doc.ExportPovRay(dialog.FileName);
                SetStatus($"Exported: {Path.GetFileName(dialog.FileName)}", "", "✅");
                if (MessageBox.Show($"Saved to:\n{dialog.FileName}\n\nOpen in default editor?",
                        "POV-Ray Export", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = dialog.FileName,
                        UseShellExecute = true
                    });
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Export failed: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                SetStatus("Export error", "", "❌");
            }
            finally
            {
                SetProgressIndeterminate(false);
            }
        }

        private void SaveMorphologyScreenshot(Tal.Morphology.MorphologyDocument doc)
        {
            var size = doc.ViewSize;
            using var settingsDlg = new Tal.Forms.ScreenshotDialog(size.Width, size.Height);
            if (settingsDlg.ShowDialog(this) != DialogResult.OK) return;
            float scale = settingsDlg.Scale;

            using var saveDlg = new SaveFileDialog
            {
                Filter = "PNG Image (*.png)|*.png|All files (*.*)|*.*",
                Title = "Save Screenshot",
                FileName = $"{doc.ExportBaseName}_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.png",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
                DefaultExt = "png",
                AddExtension = true
            };
            if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

            SetStatus($"Saving screenshot ({scale}×)...", "", "⏳");
            SetProgressIndeterminate(true);
            try
            {
                if (doc.SaveScreenshotScaled(saveDlg.FileName, scale, out var saved))
                {
                    SetStatus($"Screenshot saved: {Path.GetFileName(saveDlg.FileName)} ({saved.Width}×{saved.Height})", "", "📷");
                    string note = saved.Width < (int)MathF.Round(size.Width * scale) - 1
                        ? "\n\nThe morphology view allows at most 2048 pixels per side; the image was reduced."
                        : "";
                    if (MessageBox.Show($"Saved to:\n{saveDlg.FileName}{note}\n\nOpen in default viewer?",
                            "Screenshot saved", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                    {
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                        {
                            FileName = saveDlg.FileName,
                            UseShellExecute = true
                        });
                    }
                }
                else
                {
                    SetStatus("Screenshot failed", "", "❌");
                    MessageBox.Show("Failed to save the screenshot of the morphology view.", "Screenshot Error",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            finally
            {
                SetProgressIndeterminate(false);
            }
        }
    }
}
