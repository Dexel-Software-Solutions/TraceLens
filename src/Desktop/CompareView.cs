using System;
using System.Drawing;
using System.Windows.Forms;
using System.Linq;
using System.IO;
using System.Threading.Tasks;

namespace TraceLens
{
    sealed class CompareView : Workspace
    {
        public CompareView(Comparison report)
        {
            Text = "TraceLens   /   Before and after";
            Size = new Size(1200, 720);
            MinimumSize = new Size(1030, 620);
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Color.White;
            ForeColor = Palette.Ink;
            Font = new Font("Segoe UI", 10);
            Color mint = Palette.Blue, card = Palette.Surface, soft = Palette.Muted;
            var page = new TableLayoutPanel
            {
                ColumnCount = 1,
                RowCount = 6,
                Dock = DockStyle.Fill,
                Padding = new Padding(20)
            };
            page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int h in new[]
            {
                55,
                40,
                44,
                0,
                110,
                48
            })
                page.RowStyles.Add(new RowStyle(h == 0 ? SizeType.Percent : SizeType.Absolute, h == 0 ? 100 : h));
            Controls.Add(page);
            page.Controls.Add(new Label
            {
                Text = "Before and after   ·   " + (report.Live ? "Live intervals" : "TCP service ports"),
                ForeColor = mint,
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 19, FontStyle.Bold)
            },
                0, 0);
            page.Controls.Add(new Label
            {
                Text = report.Quality,
                ForeColor = soft,
                Dock = DockStyle.Fill
            }, 0, 1);
            var filter = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill
            };
            var only = new CheckBox
            {
                Text = "Higher only",
                AutoSize = true
            };
            var find = new TextBox
            {
                Width = 140,
                BackColor = card,
                ForeColor = Palette.Ink
            };
            filter.Controls.Add(new Label { Text = report.Summary, Width = 465 });
            filter.Controls.Add(only);
            filter.Controls.Add(new Label { Text = "Find", Width = 44 });
            filter.Controls.Add(find);
            page.Controls.Add(filter, 0, 2);
            var grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                BackgroundColor = card,
                BorderStyle = BorderStyle.None,
                GridColor = BackColor,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                RowHeadersVisible = false,
                MultiSelect = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                EnableHeadersVisualStyles = false,
                ColumnHeadersHeight = 35
            };
            grid.ColumnHeadersDefaultCellStyle.BackColor = BackColor;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = soft;
            grid.DefaultCellStyle.BackColor = card;
            grid.DefaultCellStyle.ForeColor = Palette.Ink;
            grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(33, 74, 92);
            grid.RowTemplate.Height = 31;
            var names = new[]
            {
                "Scope",
                "Metric",
                "Unit",
                "A n",
                "B n",
                "Before",
                "After",
                "Delta",
                "Review"
            };
            for (int i = 0; i < names.Length; i++)
                grid.Columns.Add(new DataGridViewTextBoxColumn
                {
                    HeaderText = names[i],
                    Width = new[] { 105, 155, 90, 80, 80, 110, 110, 110, 140 }[i],
                    SortMode = DataGridViewColumnSortMode.NotSortable
                });
            grid.Columns[8].MinimumWidth = 135;
            grid.Columns[8].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            page.Controls.Add(grid, 0, 3);
            var note = new Label
            {
                Dock = DockStyle.Fill,
                BackColor = card,
                Padding = new Padding(12),
                Font = new Font("Consolas", 10)
            };
            page.Controls.Add(note, 0, 4);
            page.Controls.Add(new Label
            {
                Dock = DockStyle.Fill,
                ForeColor = soft,
                Text = report.Live
                    ? "A n and B n count intervals. At least 30 seconds per side required. Volume is context only."
                    : "A n and B n count eligible flows. Minimum 30 per side. Same port can span multiple services. Direction is descriptive only."
            },
                0, 5);
            grid.SelectionChanged += (s, e) =>
            {
                if (grid.CurrentRow != null && grid.CurrentRow.Tag is Change)
                    note.Text = ((Change)grid.CurrentRow.Tag).Notes;
            };
            Action refresh = () =>
            {
                grid.Rows.Clear();
                string term = find.Text.Trim();
                foreach (var r in report.Rows)
                {
                    if ((only.Checked && r.Status != "Higher") || (r.Scope + " " + r.Metric +
                        " " + r.Status).IndexOf(term, StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    var row = grid.Rows[grid.Rows.Add(r.Scope, r.Metric, r.Unit, r.A, r.B,
                        Change.Num(r.Before), Change.Num(r.After), Change.Num(r.Delta), r.Status)];
                    row.Tag = r;
                    row.Cells[8].Style.ForeColor = r.Status == "Higher" ? Palette.Warn : r.Status == "Lower" ? mint : soft;
                }

                if (grid.Rows.Count > 0)
                {
                    grid.CurrentCell = grid[0, 0];
                    note.Text = ((Change)grid.Rows[0].Tag).Notes;
                }
                else
                    note.Text = report.Rows.Count == 0 ? "No TCP flows with an observed initial SYN and unambiguous destination port." : "No rows match the filter.";
            };
            only.CheckedChanged += (s, e) => refresh();
            find.TextChanged += (s, e) => refresh();
            refresh();
        }
    }
}
