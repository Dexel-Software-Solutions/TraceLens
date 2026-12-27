using System;
using System.Drawing;
using System.Windows.Forms;
using System.Threading;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using System.Collections.Generic;

namespace TraceLens
{
    class App : Workspace
    {
        Color background = Color.White, sheet = Palette.Surface, accent = Palette.Blue, dim = Palette.Muted;
        DataGridView grid = new DataGridView();
        Label summary = new Label(), health = new Label(), count = new Label();
        TextBox query = new TextBox(), detail = new TextBox();
        ComboBox mode = new ComboBox();
        Button open;
        Capture capture;
        List<Flow> view = new List<Flow>();
        CancellationTokenSource loadCancellation;
        int sortColumn = 5;
        bool descending = true;
        static string[] labels =
        {
            "ID",
            "Protocol",
            "Endpoint A",
            "Endpoint B",
            "Frames",
            "Wire bytes",
            "SYN ms",
            "Repeat",
            "Zero",
            "RST",
            "Observation"
        };

        static object GetCellValue(Flow f, int i)
        {
            switch (i)
            {
                case 0:
                    return f.Id;
                case 1:
                    return f.Protocol;
                case 2:
                    return f.A;
                case 3:
                    return f.B;
                case 4:
                    return f.Packets;
                case 5:
                    return f.Bytes;
                case 6:
                    return f.Delay;
                case 7:
                    return f.Repeat;
                case 8:
                    return f.Zero;
                case 9:
                    return f.Reset;
                default:
                    return f.Finding;
            }
        }

        static string Health(Capture c)
        {
            return "Truncated " + c.Short + "    Invalid / incomplete " + c.Malformed + "    Fragments " +
                c.Fragments + "    Unsupported link " + c.Unsupported + "    Other " + c.Other +
                "    Clock reversals " + c.Backwards + "    Untracked ranges " + c.Skipped;
        }

        static string Summary(Capture c)
        {
            return c.Format + "     /     " + c.Frames.ToString("N0") + " frames      " + c.Hosts +
                " hosts      " + c.Flows.Count + " flows      " + c.Flows.Count(x => x.Review) +
                " to review      " + (c.Bytes / 1048576.0).ToString("N2") + " MiB on wire      " +
                (c.Timed > 0 ? (c.Last - c.First).ToString("N3") + " s" : "No timestamps");
        }

        void RefreshFlows()
        {
            if (capture == null)
                return;
            view = FlowFilter.Select(capture.Flows, mode.SelectedIndex, query.Text);
            view.Sort((a, b) =>
            {
                int cmp = ((IComparable)GetCellValue(a, sortColumn))
                    .CompareTo(GetCellValue(b, sortColumn));
                return cmp == 0 ? a.Id.CompareTo(b.Id) : descending ? -cmp : cmp;
            });
            grid.RowCount = view.Count;
            grid.Invalidate();
            count.Text = view.Count + " shown";
            if (view.Count > 0)
                grid.CurrentCell = grid[0, 0];
            ShowDetail();
        }

        void ShowDetail()
        {
            int rowIndex = grid.CurrentCell == null ? -1 : grid.CurrentCell.RowIndex;
            if (rowIndex < 0 || rowIndex >= view.Count)
            {
                detail.Text = "No matching flows.";
                return;
            }

            var flow = view[rowIndex];
            detail.Text = "FLOW " + flow.Id + "   /   Section, interface and VLAN tags   " + flow.Scope +
                "     |     SYN " + flow.Syn + "    Matched replies " + flow.Replies + "    Repeats " +
                flow.Repeat + "    Zero windows " + flow.Zero + "    Resets " + flow.Reset + "\r\n" +
                (flow.Evidence.Count == 0 ? "No recorded TCP events." : String.Join("\r\n", flow.Evidence)) +
                "\r\nFirst 32 events per flow. Repeated ranges can also reflect duplicate capture. Missing replies can reflect partial visibility.";
        }

        readonly RowStyle evidenceRow = new RowStyle(SizeType.Absolute, 44);
        readonly Button closeCaptureButton = new Button
        {
            Text = "Close capture",
            Width = 134,
            Height = 34,
            Enabled = false
        };

        void ClearCapture()
        {
            if (loadCancellation != null)
            {
                loadCancellation.Cancel();
                return;
            }

            capture = null;
            view.Clear();
            grid.RowCount = 0;
            query.Clear();
            mode.SelectedIndex = 0;
            count.Text = "";
            evidenceRow.Height = 44;
            closeCaptureButton.Enabled = false;
            summary.Text = "Network workspace";
            health.Text = "Local analysis    /    IP addresses are aliased    /    Packet contents stay out of the report";
            detail.Text = "Ctrl+O   Open capture       Ctrl+F   Find a flow       Ctrl+W   Close capture";
            grid.Invalidate();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if (key == (Keys.Control | Keys.O))
            {
                if (loadCancellation == null)
                    ChooseCapture();
                return true;
            }

            if (key == (Keys.Control | Keys.F))
            {
                query.Focus();
                query.SelectAll();
                return true;
            }

            if (key == (Keys.Control | Keys.W))
            {
                ClearCapture();
                return true;
            }

            return base.ProcessCmdKey(ref msg, key);
        }

        void PaintEmptyState(object sender, PaintEventArgs e)
        {
            if (grid.RowCount != 0 || grid.Height < 133)
                return;
            int y = (grid.Height + grid.ColumnHeadersHeight) / 2;
            string headline = loadCancellation != null ? "Reading capture"
                : capture == null ? "No capture open"
                : capture.Flows.Count == 0 ? "No decoded TCP or UDP flows"
                : "No matching flows";
            string hint = loadCancellation != null ? "Choose Cancel to stop."
                : capture == null ? "Open a PCAP or PCAPNG file, or start Live monitor."
                : capture.Flows.Count == 0 ? "Review the capture quality counts above."
                : "Clear the filters to see all flows.";
            using (var font = new Font("Segoe UI", 13, FontStyle.Bold))
            {
                TextRenderer.DrawText(e.Graphics, headline, font, new Rectangle(0, y - 32,
                    grid.Width, 32), Palette.Ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(e.Graphics, hint, Font, new Rectangle(0, y, grid.Width,
                    32), Palette.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }

        async void LoadFile(string path)
        {
            if (loadCancellation != null)
                return;
            loadCancellation = new CancellationTokenSource();
            var active = loadCancellation;
            evidenceRow.Height = 44;
            closeCaptureButton.Enabled = false;
            open.Text = "Cancel";
            summary.Text = "Reading local file ...";
            health.Text = "No external connections";
            capture = null;
            view.Clear();
            grid.RowCount = 0;
            detail.Clear();
            count.Text = "";
            query.Clear();
            mode.SelectedIndex = 0;
            grid.Invalidate();
            try
            {
                IProgress<int> progress = new Progress<int>(v =>
                {
                    if (!IsDisposed && loadCancellation == active)
                        summary.Text = "Decoding capture    " + v + "%";
                });
                capture = await Task.Run(() =>
                {
                    using (var stream = File.OpenRead(path))
                        return TraceLens.Capture.Read(stream, active.Token, progress.Report);
                });
                if (IsDisposed)
                    return;
                active.Token.ThrowIfCancellationRequested();
                evidenceRow.Height = 140;
                summary.Text = Summary(capture);
                health.Text = Health(capture);
                RefreshFlows();
            }
            catch (OperationCanceledException)
            {
                capture = null;
                if (!IsDisposed)
                    summary.Text = "Analysis cancelled.";
            }
            catch (Exception ex)
            {
                if (IsDisposed)
                    return;
                capture = null;
                summary.Text = ex is InvalidDataException ? ex.Message : "Unable to read capture / " + ex.GetType().Name;
            }
            finally
            {
                loadCancellation = null;
                active.Dispose();
                if (!IsDisposed)
                {
                    open.Text = "Open capture";
                    closeCaptureButton.Enabled = capture != null;
                    grid.Invalidate();
                }
            }
        }

        void ChooseCapture()
        {
            if (loadCancellation != null)
            {
                loadCancellation.Cancel();
                return;
            }

            using (var dialog = new OpenFileDialog
            {
                Filter = "Packet captures|*.pcap;*.pcapng;*.cap",
                RestoreDirectory = true
            })
            {
                if (dialog.ShowDialog() == DialogResult.OK)
                    LoadFile(dialog.FileName);
            }
        }

        async void OpenComparison(bool pathMode)
        {
            if (loadCancellation != null)
                return;
            if (capture == null)
            {
                MessageBox.Show(this, "Open the first capture with Open capture.");
                return;
            }

            using (var picker = new OpenFileDialog
            {
                Title = pathMode ? "Same transfer, second observation point" : "After capture, comparable workload",
                Filter = "Packet captures|*.pcap;*.pcapng;*.cap",
                RestoreDirectory = true
            })
            {
                if (picker.ShowDialog() != DialogResult.OK)
                    return;
                string file = picker.FileName;
                var first = capture;
                loadCancellation = new CancellationTokenSource();
                var active = loadCancellation;
                open.Text = "Cancel";
                summary.Text = pathMode ? "Pairing TCP segments ..." : "Comparing TCP service ports ...";
                try
                {
                    var data = await Task.Run<object>(() =>
                    {
                        using (var stream = File.OpenRead(file))
                        {
                            var second = TraceLens.Capture.Read(stream, active.Token, null);
                            return pathMode ? (object)PathReport.Match(first, second) : Comparison.Files(first, second);
                        }
                    });
                    if (active.IsCancellationRequested || IsDisposed)
                        return;
                    using (Form display = pathMode ? (Form)new PathView((PathReport)data) : new CompareView((Comparison)data))
                        display.ShowDialog(this);
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    if (!IsDisposed)
                        MessageBox.Show(this, ex is InvalidDataException ? ex.Message : "Second file unavailable / " + ex.GetType().Name);
                }
                finally
                {
                    active.Dispose();
                    loadCancellation = null;
                    if (!IsDisposed)
                    {
                        open.Text = "Open capture";
                        summary.Text = Summary(first);
                    }
                }
            }
        }

        internal App()
        {
            Text = "TraceLens  |  Network diagnostics";
            Size = new Size(1280, 790);
            MinimumSize = new Size(1050, 630);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = background;
            ForeColor = Palette.Ink;
            Font = new Font("Segoe UI", 10);
            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 7,
                Padding = new Padding(20)
            };
            Controls.Add(layout);
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int h in new[]
            {
                62,
                39,
                35,
                52,
                0,
                140,
                40
            })
                layout.RowStyles.Add(new RowStyle(h == 0 ? SizeType.Percent : SizeType.Absolute, h == 0 ? 100 : h));
            layout.RowStyles[5] = evidenceRow;
            BuildToolbar(layout);
            BuildFilters(layout);
            BuildFlowTable(layout);
            BuildEvidencePane(layout);
            BuildFooter(layout);
            ClearCapture();
            FormClosing += (s, e) =>
            {
                if (loadCancellation != null)
                    loadCancellation.Cancel();
            };
        }

        void BuildToolbar(TableLayoutPanel layout)
        {
            var head = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                WrapContents = false,
                AutoScroll = true
            };
            var logo = new PictureBox
            {
                Width = 38,
                Height = 42,
                Margin = new Padding(0, 5, 0, 0)
            };
            logo.Paint += (s, e) =>
            {
                var g = e.Graphics;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var fill = new SolidBrush(Palette.Blue))
                using (var pen = new Pen(Color.White, 2.4f))
                {
                    g.FillEllipse(fill, 1, 3, 36, 36);
                    g.DrawLines(pen, new[] { new Point(6, 22), new Point(12, 22), new Point(16, 13),
                        new Point(21, 29), new Point(25, 20), new Point(32, 20) });
                }
            };
            head.Controls.Add(logo);
            head.Controls.Add(new Label
            {
                Text = "TraceLens",
                Font = new Font("Segoe UI", 22, FontStyle.Bold),
                Width = 164,
                Height = 48,
                ForeColor = accent
            });
            head.Controls.Add(new Label
            {
                Text = "v" + Credits.Version,
                Width = 98,
                Height = 50,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = dim
            });
            open = new Button
            {
                Text = "Open capture",
                BackColor = accent,
                ForeColor = background,
                Width = 148,
                Height = 39,
                FlatStyle = FlatStyle.Flat
            };
            open.Click += (s, e) => ChooseCapture();
            head.Controls.Add(open);

            var live = new Button
            {
                Text = "Live monitor",
                Width = 140,
                Height = 39,
                FlatStyle = FlatStyle.Flat,
                ForeColor = accent
            };
            live.Click += (s, e) =>
            {
                using (var win = new Live())
                    win.ShowDialog(this);
            };
            head.Controls.Add(live);

            var replay = new Button
            {
                Text = "Replay",
                Width = 106,
                Height = 39,
                FlatStyle = FlatStyle.Flat,
                ForeColor = Palette.Warn
            };
            head.Controls.Add(replay);
            replay.Click += (s, e) =>
            {
                if (capture == null || capture.Trace.Rows.Count == 0)
                {
                    MessageBox.Show(this, "Open a capture containing timestamped packets first.");
                    return;
                }

                using (var w = new Replay(capture.Trace, true))
                {
                    w.ShowDialog(this);
                    if (w.SelectedFlow != 0)
                    {
                        query.Clear();
                        mode.SelectedIndex = 0;
                        int row = view.FindIndex(f => f.Id == w.SelectedFlow);
                        if (row >= 0)
                        {
                            grid.CurrentCell = grid[0, row];
                            grid.FirstDisplayedScrollingRowIndex = row;
                            ShowDetail();
                        }
                    }
                }
            };
            var pair = new Button
            {
                Text = "Path Lens",
                Width = 114,
                Height = 39,
                FlatStyle = FlatStyle.Flat,
                ForeColor = accent
            };
            pair.Click += (s, e) => OpenComparison(true);
            head.Controls.Add(pair);

            var compare = new Button
            {
                Text = "Compare",
                Width = 104,
                Height = 39,
                FlatStyle = FlatStyle.Flat
            };
            compare.Click += (s, e) => OpenComparison(false);
            head.Controls.Add(compare);
            layout.Controls.Add(head, 0, 0);
            summary.Text = "Open a PCAP or PCAPNG file to inspect TCP and UDP flows.";
            summary.Font = new Font("Segoe UI", 12, FontStyle.Bold);
            health.Text = "Passive file analysis   /   IP addresses are aliased   /   Payloads are never displayed";
            health.ForeColor = dim;
            summary.Dock = health.Dock = DockStyle.Fill;
            layout.Controls.Add(summary, 0, 1);
            layout.Controls.Add(health, 0, 2);
        }

        void BuildFilters(TableLayoutPanel layout)
        {
            var tools = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill
            };
            mode.Items.AddRange(new object[] { "All flows", "Needs review", "TCP", "UDP", "Repeated ranges", "Resets", "Zero windows" });
            mode.SelectedIndex = 0;
            mode.Width = 190;
            mode.DropDownStyle = ComboBoxStyle.DropDownList;
            query.Width = 215;
            query.BackColor = sheet;
            query.ForeColor = Palette.Ink;
            count.Width = 125;
            count.ForeColor = accent;
            tools.Controls.AddRange(new Control[] { mode, new Label
            {
                Text = "Host, port or finding",
                Width = 156,
                Height = 27,
                TextAlign = ContentAlignment.MiddleLeft
            }, query,
                count });
            var clear = new Button
            {
                Text = "Clear filters",
                Width = 116,
                Height = 34
            };
            clear.Click += (s, e) =>
            {
                query.Clear();
                mode.SelectedIndex = 0;
            };
            closeCaptureButton.Click += (s, e) => ClearCapture();
            tools.Controls.Add(clear);
            tools.Controls.Add(closeCaptureButton);
            layout.Controls.Add(tools, 0, 3);
        }

        void BuildFlowTable(TableLayoutPanel layout)
        {
            grid.Dock = DockStyle.Fill;
            grid.VirtualMode = true;
            grid.ReadOnly = true;
            grid.AllowUserToAddRows = grid.AllowUserToDeleteRows = grid.RowHeadersVisible = grid.MultiSelect = false;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.BackgroundColor = sheet;
            grid.BorderStyle = BorderStyle.None;
            grid.EnableHeadersVisualStyles = false;
            grid.ColumnHeadersDefaultCellStyle.BackColor = background;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = dim;
            grid.ColumnHeadersHeight = 36;
            grid.DefaultCellStyle.BackColor = sheet;
            grid.DefaultCellStyle.ForeColor = Palette.Ink;
            grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(27, 83, 91);
            grid.GridColor = background;
            grid.RowTemplate.Height = 30;
            for (int i = 0; i < labels.Length; i++)
                grid.Columns.Add(new DataGridViewTextBoxColumn
                {
                    HeaderText = labels[i],
                    SortMode = DataGridViewColumnSortMode.Programmatic,
                    Width = new[] { 58, 85, 140, 140, 80, 103, 80, 76, 60, 55, 172 }[i]
                });
            grid.CellValueNeeded += (s, e) =>
            {
                if (e.RowIndex >= 0 && e.RowIndex < view.Count)
                {
                    var f = view[e.RowIndex];
                    e.Value = e.ColumnIndex == 6 ? (f.Delay < 0 ? "-" : f.Delay.ToString("0.###")) : GetCellValue(f, e.ColumnIndex);
                }
            };
            grid.CellFormatting += (s, e) =>
            {
                if (e.ColumnIndex == 10 && e.RowIndex >= 0 && e.RowIndex < view.Count)
                    e.CellStyle.ForeColor = view[e.RowIndex].Review ? Palette.Warn : accent;
            };
            grid.ColumnHeaderMouseClick += (s, e) =>
            {
                if (e.ColumnIndex < 0)
                    return;
                grid.Columns[sortColumn].HeaderCell.SortGlyphDirection = SortOrder.None;
                descending = sortColumn != e.ColumnIndex || !descending;
                sortColumn = e.ColumnIndex;
                grid.Columns[sortColumn].HeaderCell.SortGlyphDirection = descending ? SortOrder.Descending : SortOrder.Ascending;
                RefreshFlows();
            };
            grid.SelectionChanged += (s, e) => ShowDetail();
            mode.SelectedIndexChanged += (s, e) => RefreshFlows();
            query.TextChanged += (s, e) => RefreshFlows();
            grid.Paint += PaintEmptyState;
            grid.Resize += (s, e) => grid.Invalidate();
            grid.Columns[10].MinimumWidth = 150;
            grid.Columns[10].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            layout.Controls.Add(grid, 0, 4);
        }

        void BuildEvidencePane(TableLayoutPanel layout)
        {
            detail.Multiline = detail.ReadOnly = true;
            detail.ScrollBars = ScrollBars.Vertical;
            detail.Dock = DockStyle.Fill;
            detail.Font = new Font("Consolas", 10);
            detail.BackColor = Palette.Surface;
            detail.ForeColor = dim;
            detail.BorderStyle = BorderStyle.None;
            detail.ScrollBars = ScrollBars.None;
            detail.TextChanged += (s, e) => detail.ScrollBars = detail.Lines.Length > 5 ? ScrollBars.Vertical : ScrollBars.None;
            detail.Text = "Select a flow for frame references. Click column headings to sort.";
            layout.Controls.Add(detail, 0, 5);
        }

        void BuildFooter(TableLayoutPanel layout)
        {
            var footer = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Margin = Padding.Empty
            };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
            footer.Controls.Add(new Label
            {
                Text = Credits.By,
                ForeColor = dim,
                TextAlign = ContentAlignment.MiddleLeft,
                Dock = DockStyle.Fill
            }, 0, 0);
            var about = new Button
            {
                Text = "About && Support",
                FlatStyle = FlatStyle.Flat,
                ForeColor = accent,
                Dock = DockStyle.Fill
            };
            about.Click += (s, e) =>
            {
                using (var win = new Support())
                    win.ShowDialog(this);
            };
            footer.Controls.Add(about, 1, 0);
            layout.Controls.Add(footer, 0, 6);
        }
    }
}
