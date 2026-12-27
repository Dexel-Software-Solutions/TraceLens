using System;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;

namespace TraceLens
{
    sealed class PathView : Workspace
    {
        readonly Color mint = Palette.Blue, orange = Palette.Warn, card = Palette.Surface, soft = Palette.Muted;
        readonly PictureBox chart = new PictureBox();
        readonly Label meta = new Label(), focus = new Label();
        readonly ListBox list = new ListBox();
        readonly TextBox evidence = new TextBox();
        Corridor selected;
        int cursor;

        static string Frames(IEnumerable<long> numbers)
        {
            var x = numbers.Take(12).Select(n => "#" + n).ToArray();
            return x.Length == 0 ? "none" : string.Join("  ", x);
        }

        public PathView(PathReport report)
        {
            Text = "TraceLens   /   Path Lens";
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1270, 810);
            MinimumSize = new Size(1050, 700);
            BackColor = Color.White;
            ForeColor = Palette.Ink;
            Font = new Font("Segoe UI", 10);
            var page = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 7,
                Padding = new Padding(20)
            };
            Controls.Add(page);
            page.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 270));
            page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int h in new[]
            {
                54,
                56,
                54,
                0,
                47,
                149,
                55
            })
                page.RowStyles.Add(new RowStyle(h == 0 ? SizeType.Percent : SizeType.Absolute, h == 0 ? 100 : h));
            var title = new Label
            {
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 20, FontStyle.Bold),
                ForeColor = mint,
                Text = "Path Lens   ·   Two observation points"
            };
            page.Controls.Add(title, 0, 0);
            page.SetColumnSpan(title, 2);
            var stats = new Label
            {
                Dock = DockStyle.Fill,
                Text = report.Description + "\r\n" + (report.Hold ? "Partial evidence. Input quality flags or indexing limit reached." : "Header matches are candidates. Check that both captures cover the same transfer."),
                ForeColor = report.Hold ? orange : soft
            };
            page.Controls.Add(stats, 0, 1);
            page.SetColumnSpan(stats, 2);
            page.Controls.Add(new Label
            {
                Dock = DockStyle.Fill,
                Text = "Flow directions    ·    " + report.Paths.Count + "\r\nLeft file     >     Right file",
                ForeColor = mint
            },
                0, 2);
            list.BackColor = card;
            list.BorderStyle = BorderStyle.None;
            list.ForeColor = Palette.Ink;
            list.Dock = DockStyle.Fill;
            list.IntegralHeight = false;
            list.HorizontalScrollbar = true;
            list.BeginUpdate();
            foreach (var x in report.Paths)
                list.Items.Add(Corridor.Label(x.A) + "    |    " + Corridor.Label(x.B));
            list.EndUpdate();
            page.Controls.Add(list, 0, 3);
            page.SetRowSpan(list, 3);
            meta.Dock = DockStyle.Fill;
            meta.ForeColor = orange;
            page.Controls.Add(meta, 1, 2);
            chart.BackColor = card;
            chart.Dock = DockStyle.Fill;
            chart.Paint += PaintPlot;
            page.Controls.Add(chart, 1, 3);
            focus.Dock = DockStyle.Fill;
            focus.ForeColor = mint;
            focus.TextAlign = ContentAlignment.MiddleLeft;
            page.Controls.Add(focus, 1, 4);
            evidence.Dock = DockStyle.Fill;
            evidence.Multiline = evidence.ReadOnly = true;
            evidence.BackColor = card;
            evidence.ForeColor = soft;
            evidence.BorderStyle = BorderStyle.None;
            evidence.ScrollBars = ScrollBars.Vertical;
            evidence.Font = new Font("Consolas", 10);
            page.Controls.Add(evidence, 1, 5);
            var footer = new Label
            {
                Text = "Click the chart to inspect paired frames. Timing is relative to the median clock difference for this direction.\r\nUnpaired frames can reflect capture gaps, offload or resegmentation. They do not establish packet loss.",
                Dock = DockStyle.Fill,
                ForeColor = soft
            };
            page.Controls.Add(footer, 0, 6);
            page.SetColumnSpan(footer, 2);
            list.SelectedIndexChanged += (s, e) =>
            {
                if (list.SelectedIndex < 0)
                    return;
                selected = report.Paths[list.SelectedIndex];
                var c = selected;
                meta.Text = c.Matches.Count + " pairs      /      p95 absolute residual " +
                    Change.Num(c.Spread) + " ms      /      Last vs first third " + Change.Num(c.Drift) +
                    " ms\r\nWithin overlap      Left only " + c.MissA.Count + "      Right only " +
                    c.MissB.Count;
                evidence.Text = "First 12 unmatched frames inside paired bounds\r\nLeft    " +
                    Frames(c.MissA) + "\r\nRight   " + Frames(c.MissB) + "\r\nOutside bounds    Left " +
                    c.OutsideA + "   Right " + c.OutsideB + "\r\nMedian right minus left   " + Change.Num(c.Offset) +
                    " ms (includes clock offset)";
                MoveTo(0);
            };
            chart.MouseDown += (s, e) =>
            {
                if (selected != null)
                    MoveTo((int)Math.Round((e.X - 18.0) * (selected.Matches.Count - 1) / Math.Max(1, chart.Width - 36)));
            };
            if (list.Items.Count > 0)
                list.SelectedIndex = 0;
            else
            {
                meta.Text = "No direction met the matching criteria.";
                evidence.Text = "Use two files from the same TCP transfer. At least five unique data segment pairs must agree on one direction in each file. Repeated keys, pure ACKs, untimed packets and truncated frames cannot serve as anchors.";
            }
        }

        void MoveTo(int i)
        {
            cursor = Math.Max(0, Math.Min(i, selected.Matches.Count - 1));
            var pair = selected.Matches[cursor];
            focus.Text = "Pair " + (cursor + 1) + "     Left #" + pair.A.Frame + "     Right #" +
                pair.B.Frame + "     Relative shift " + Change.Num(pair.Difference - selected.Offset) +
                " ms";
            chart.Invalidate();
        }

        void PaintPlot(object sender, PaintEventArgs e)
        {
            if (selected == null)
                return;
            int plotWidth = chart.Width - 36, plotHeight = chart.Height - 76;
            if (plotWidth < 2 || plotHeight < 2)
                return;
            var graphics = e.Graphics;
            var pairs = selected.Matches;
            double max = Math.Max(.001, pairs.Max(p => Math.Abs(p.Difference - selected.Offset)));
            int baseline = 42 + plotHeight / 2;
            using (var line = new Pen(soft))
            using (var early = new Pen(mint))
            using (var late = new Pen(orange))
            {
                graphics.DrawString("Relative shift   +/- " + Change.Num(max) + " ms     /     Left frame order",
                    Font, Brushes.MidnightBlue, 14, 8);
                graphics.DrawLine(line, 18, baseline, plotWidth + 18, baseline);
                for (int j = 0; j < pairs.Count; j++)
                {
                    float x = 18 + (float)((double)j * plotWidth / (pairs.Count - 1));
                    var delta = pairs[j].Difference - selected.Offset;
                    float y = baseline - (float)(delta / max * plotHeight * .5);
                    graphics.DrawLine(delta > 0 ? late : early, x, baseline, x, y == baseline ? baseline + 1 : y);
                }

                float marker = 18 + (float)((double)cursor * plotWidth / (pairs.Count - 1));
                graphics.DrawLine(Pens.MidnightBlue, marker, 35, marker, plotHeight + 53);
            }
        }
    }
}
