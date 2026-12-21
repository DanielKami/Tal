// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Database module: window (File → Open from COD...).

using System.Diagnostics;
using System.Drawing;
using Tal.Utils;
using WeifenLuo.WinFormsUI.Docking;

namespace Tal.Database
{
    /// <summary>
    /// Opens structures from the Crystallography Open Database: by COD ID, or by a search (text, formula,
    /// elements, space group) with a list of the results.
    /// </summary>
    public class CodWindow : DockContent
    {
        private TextBox _txtId = null!, _txtText = null!, _txtFormula = null!, _txtElements = null!, _txtSpaceGroup = null!;
        private CheckBox _chkOnly = null!;
        private Button _btnOpenId = null!, _btnSearch = null!, _btnOpenSel = null!;
        private ListView _list = null!;
        private Label _lblStatus = null!;
        private CancellationTokenSource? _cts;

        public CodWindow()
        {
            // The positions and sizes below are 96-DPI pixels: scale them with the display (125 %, 150 %),
            // otherwise the 9 pt text grows and runs into the next control.
            SuspendLayout();
            AutoScaleDimensions = new System.Drawing.SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;

            Text = "Crystallography Open Database";
            DockAreas = DockAreas.Document | DockAreas.Float;
            Font = new Font("Segoe UI", 9F);
            BuildUi();
            FormClosing += (s, e) => _cts?.Cancel();

            ResumeLayout(true);
        }

        private void BuildUi()
        {
            var opts = new FlowLayoutPanel
            {
                Dock = DockStyle.Left, Width = 260, FlowDirection = FlowDirection.TopDown, WrapContents = false,
                AutoScroll = true, Padding = new Padding(8), BackColor = Color.FromArgb(245, 245, 250)
            };
            Label Caption(string t, bool bold = false) => new Label
            {
                Text = t, AutoSize = true, Margin = new Padding(3, bold ? 10 : 6, 3, 1),
                Font = bold ? new Font("Segoe UI", 9F, FontStyle.Bold) : Font
            };

            opts.Controls.Add(Caption("Open by COD ID", true));
            _txtId = new TextBox { Width = 120, PlaceholderText = "e.g. 1000000" };
            _txtId.KeyDown += async (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await OpenIdAsync(_txtId.Text); } };
            opts.Controls.Add(_txtId);
            _btnOpenId = new Button { Text = "Download and open", Width = 160 };
            _btnOpenId.Click += async (s, e) => await OpenIdAsync(_txtId.Text);
            opts.Controls.Add(_btnOpenId);

            opts.Controls.Add(Caption("Search", true));
            opts.Controls.Add(Caption("Text (name, mineral, author, journal...):"));
            _txtText = new TextBox { Width = 230 };
            opts.Controls.Add(_txtText);
            opts.Controls.Add(Caption("Formula (e.g. C8H10N4O2):"));
            _txtFormula = new TextBox { Width = 230 };
            opts.Controls.Add(_txtFormula);
            opts.Controls.Add(Caption("Elements (e.g. Cu N O, up to 8):"));
            _txtElements = new TextBox { Width = 230 };
            opts.Controls.Add(_txtElements);
            _chkOnly = new CheckBox { Text = "Only these elements", AutoSize = true };
            opts.Controls.Add(_chkOnly);
            opts.Controls.Add(Caption("Space group (e.g. P 21/c):"));
            _txtSpaceGroup = new TextBox { Width = 230 };
            opts.Controls.Add(_txtSpaceGroup);
            foreach (var tb in new[] { _txtText, _txtFormula, _txtElements, _txtSpaceGroup })
                tb.KeyDown += async (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await SearchAsync(); } };

            _btnSearch = new Button { Text = "Search", Width = 160, Height = 30, Margin = new Padding(3, 10, 3, 3) };
            _btnSearch.Click += async (s, e) => await SearchAsync();
            opts.Controls.Add(_btnSearch);
            _btnOpenSel = new Button { Text = "Open selected", Width = 160, Enabled = false };
            _btnOpenSel.Click += async (s, e) => await OpenSelectedAsync();
            opts.Controls.Add(_btnOpenSel);

            _lblStatus = new Label { AutoSize = false, Width = 230, Height = 70, ForeColor = Color.DimGray, Margin = new Padding(3, 10, 3, 3) };
            opts.Controls.Add(_lblStatus);

            var link = new LinkLabel { Text = "www.crystallography.net", AutoSize = true };
            link.LinkClicked += (s, e) =>
            {
                try { Process.Start(new ProcessStartInfo("https://www.crystallography.net/cod/") { UseShellExecute = true }); }
                catch { }
            };
            opts.Controls.Add(link);
            opts.Controls.Add(new Label
            {
                AutoSize = false, Width = 230, Height = 110, ForeColor = Color.DimGray,
                Text = "COD: open-access collection of published crystal structures. Downloaded CIFs are kept in " +
                       "%LocalAppData%\\Tal\\COD. Please cite the COD and the original publication of a structure you use."
            });

            _list = new ListView
            {
                Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = true, HideSelection = false
            };
            _list.Columns.Add("COD ID", 75);
            _list.Columns.Add("Formula", 150);
            _list.Columns.Add("Name", 180);
            _list.Columns.Add("Space group", 85);
            _list.Columns.Add("a b c  α β γ", 220);
            _list.Columns.Add("Year", 50);
            _list.Columns.Add("Authors", 200);
            _list.Columns.Add("Journal", 160);
            _list.SelectedIndexChanged += (s, e) => _btnOpenSel.Enabled = _list.SelectedItems.Count > 0;
            _list.DoubleClick += async (s, e) => await OpenSelectedAsync();
            _list.ColumnClick += (s, e) => SortBy(e.Column);

            Controls.Add(_list);
            Controls.Add(opts);
        }

        private int _sortColumn = -1;
        private bool _sortDescending;

        private void SortBy(int column)
        {
            _sortDescending = column == _sortColumn && !_sortDescending;
            _sortColumn = column;
            var items = _list.Items.Cast<ListViewItem>().ToList();
            Comparison<ListViewItem> cmp = (x, y) => string.Compare(x.SubItems[column].Text, y.SubItems[column].Text, StringComparison.OrdinalIgnoreCase);
            items.Sort(cmp);
            if (_sortDescending) items.Reverse();
            _list.BeginUpdate();
            _list.Items.Clear();
            _list.Items.AddRange(items.ToArray());
            _list.EndUpdate();
        }

        private async Task OpenIdAsync(string text)
        {
            if (!CodClient.TryParseId(text, out string id))
            {
                _lblStatus.Text = "A COD ID has 7 digits, e.g. 1000000.";
                return;
            }
            await DownloadAndOpenAsync(new[] { id });
        }

        private async Task OpenSelectedAsync()
        {
            var ids = _list.SelectedItems.Cast<ListViewItem>().Select(i => i.Text).ToList();
            if (ids.Count == 0) return;
            if (ids.Count > 10 && MessageBox.Show(this, $"Open {ids.Count} structures?", "COD",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            await DownloadAndOpenAsync(ids);
        }

        private async Task DownloadAndOpenAsync(IEnumerable<string> ids)
        {
            var main = Application.OpenForms.OfType<MainForm>().FirstOrDefault();
            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            SetBusy(true);
            var idList = ids.ToList();
            using var status = StatusProgress.Begin("COD");   // status bar (since 3.7.8)
            try
            {
                int done = 0;
                foreach (string id in idList)
                {
                    _lblStatus.Text = $"Downloading COD {id}...";
                    status.Indeterminate($"downloading {id}");
                    string path;
                    try
                    {
                        path = await CodClient.DownloadCifAsync(id, token);
                    }
                    catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException && !token.IsCancellationRequested)
                    {
                        // offline: use a copy downloaded before, when there is one
                        string cached = Path.Combine(CodClient.DownloadFolder, id + ".cif");
                        if (!File.Exists(cached)) throw new InvalidOperationException("COD could not be reached: " + ex.Message);
                        path = cached;
                        ProgressReporter.Log($"[COD] {id}: server not reachable, the copy downloaded before is opened.", Color.Orange);
                    }
                    ProgressReporter.Log($"[COD] {id} → {path}", Color.Teal);
                    status.Determinate();
                    status.Report((float)++done / Math.Max(1, idList.Count), $"opening {id}");
                    if (main == null || !main.OpenFileInternal(path))
                        _lblStatus.Text = $"COD {id} was downloaded but could not be opened: {path}";
                    else
                        _lblStatus.Text = $"Opened COD {id}.";
                }
            }
            catch (OperationCanceledException)
            {
                _lblStatus.Text = "Cancelled.";
            }
            catch (Exception ex)
            {
                _lblStatus.Text = ex.Message;
            }
            finally
            {
                SetBusy(false);
            }
        }

        private async Task SearchAsync()
        {
            var q = new CodQuery
            {
                Text = _txtText.Text,
                Formula = _txtFormula.Text,
                SpaceGroup = _txtSpaceGroup.Text,
                OnlyTheseElements = _chkOnly.Checked,
                Elements = _txtElements.Text.Split(new[] { ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(e => char.ToUpperInvariant(e[0]) + e.Substring(1).ToLowerInvariant()).Take(8).ToList()
            };
            if (q.IsEmpty)
            {
                _lblStatus.Text = "Enter a text, a formula, elements or a space group.";
                return;
            }

            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            SetBusy(true);
            _lblStatus.Text = "Searching...";
            using var status = StatusProgress.Begin("COD");   // status bar (since 3.7.8)
            status.Indeterminate("searching");
            try
            {
                int n = await CodClient.CountAsync(q, token);
                if (n == 0)
                {
                    _list.Items.Clear();
                    _lblStatus.Text = "No entries found.";
                    return;
                }
                if (n > CodClient.MaxResults)
                {
                    _lblStatus.Text = $"{n:N0} entries — more than {CodClient.MaxResults}; please narrow the search.";
                    return;
                }

                var results = await CodClient.SearchAsync(q, token);
                _list.BeginUpdate();
                _list.Items.Clear();
                foreach (var r in results)
                {
                    var item = new ListViewItem(r.Id) { ToolTipText = r.Title };
                    item.SubItems.Add(r.Formula);
                    item.SubItems.Add(r.Name);
                    item.SubItems.Add(r.SpaceGroup);
                    item.SubItems.Add(r.Cell);
                    item.SubItems.Add(r.Year);
                    item.SubItems.Add(r.Authors);
                    item.SubItems.Add(r.Journal);
                    _list.Items.Add(item);
                }
                _list.EndUpdate();
                _lblStatus.Text = $"{results.Count} entries. Double-click to open.";
            }
            catch (OperationCanceledException)
            {
                _lblStatus.Text = "Cancelled.";
            }
            catch (Exception ex)
            {
                _lblStatus.Text = "COD search failed: " + ex.Message;
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void SetBusy(bool busy)
        {
            if (IsDisposed) return;
            _btnSearch.Enabled = !busy;
            _btnOpenId.Enabled = !busy;
            _btnOpenSel.Enabled = !busy && _list.SelectedItems.Count > 0;
            Cursor = busy ? Cursors.AppStarting : Cursors.Default;
        }
    }
}
