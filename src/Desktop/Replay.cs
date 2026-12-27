using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace TraceLens
{
    sealed class Replay : Workspace
    {
        public int SelectedFlow;
        readonly Button jump = new Button();
        readonly Timeline t;
        readonly bool file;
        readonly Color mint = Palette.Blue, orange = Palette.Warn, muted = Palette.Muted, card = Palette.Surface;
        readonly TrackBar cursor = new TrackBar();
        readonly PictureBox plot = new PictureBox();
        readonly ListBox list = new ListBox();
        readonly Label stats = new Label(), info = new Label(), summary = new Label();
        readonly Button play = new Button();
        readonly Timer clock = new Timer
        {
            Interval = 350
        };
        int start, n;

        public Replay(Timeline data, bool fromFile)
        {
            t = data;
            file = fromFile;
            t.Analyze();
            Text = "TraceLens   /   Incident replay";
            BackColor = Color.White;
            ForeColor = Palette.Ink;
            Font = new Font("Segoe UI", 10);
            Size = new Size(1210, 750);
            MinimumSize = new Size(1040, 660);
            StartPosition = FormStartPosition.CenterParent;
            var page = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(18),
                ColumnCount = 2,
                RowCount = 6
            };
            page.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 258));
            page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int h in new[]
            {
                57,
                60,
                0,
                50,
                165,
                40
            })
                page.RowStyles.Add(new RowStyle(h == 0 ? SizeType.Percent : SizeType.Absolute, h == 0 ? 100 : h));
            Controls.Add(page);
            var title = new Label
            {
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 19, FontStyle.Bold),
                ForeColor = mint,
                Text = "Incident replay   ·   " + (file ? "Capture" : "Live snapshot")
            };
            page.Controls.Add(title, 0, 0);
            page.SetColumnSpan(title, 2);
            page.Controls.Add(new Label
            {
                Text = t.Episodes.Count + " review windows\r\n" + t.Rows.Count + " intervals",
                ForeColor = orange,
                Dock = DockStyle.Fill
            }, 0,
                1);
            list.Dock = DockStyle.Fill;
            list.BackColor = card;
            list.ForeColor = Palette.Ink;
            list.BorderStyle = BorderStyle.None;
            list.HorizontalScrollbar = true;
            list.IntegralHeight = false;
            foreach (var e in t.Episodes)
                list.Items.Add(e);
            page.Controls.Add(list, 0, 2);
            page.SetRowSpan(list, 2);
            play.Text = "Play";
            play.BackColor = mint;
            play.ForeColor = BackColor;
            play.FlatStyle = FlatStyle.Flat;
            play.Dock = DockStyle.Top;
            play.Height = 40;
            var actions = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown
            };
            play.Dock = DockStyle.None;
            play.Width = 220;
            actions.Controls.Add(play);
            jump.Text = "Inspect flagged flow";
            jump.Width = 220;
            jump.Height = 40;
            jump.FlatStyle = FlatStyle.Flat;
            jump.Visible = file;
            jump.Click += (s, e) =>
            {
                SelectedFlow = t.Rows[cursor.Value].FlowId;
                Close();
            };
            actions.Controls.Add(jump);
            page.Controls.Add(actions, 0, 4);
            summary.ForeColor = muted;
            summary.Dock = DockStyle.Fill;
            page.Controls.Add(summary, 1, 1);
            plot.BackColor = card;
            plot.Dock = DockStyle.Fill;
            plot.Paint += Draw;
            page.Controls.Add(plot, 1, 2);
            cursor.Minimum = 0;
            cursor.Maximum = t.Rows.Count - 1;
            cursor.Dock = DockStyle.Fill;
            cursor.TickStyle = TickStyle.None;
            page.Controls.Add(cursor, 1, 3);
            info.Dock = DockStyle.Fill;
            info.Padding = new Padding(6);
            info.BackColor = card;
            info.Font = new Font("Consolas", 10);
            page.Controls.Add(info, 1, 4);
            stats.Text = (t.Limited ? "Partial timeline. " : "") + (file ? "One-second bins. Empty seconds omitted. " : "Session aggregates. ") +
                "Orange marks evidence. Gray dividers reset the baseline. Playback advances by sample.";
            stats.Dock = DockStyle.Fill;
            stats.ForeColor = muted;
            page.Controls.Add(stats, 0, 5);
            page.SetColumnSpan(stats, 2);
            cursor.ValueChanged += (s, e) => UpdateView();
            list.SelectedIndexChanged += (s, e) =>
            {
                if (list.SelectedIndex >= 0)
                {
                    Pause();
                    cursor.Value = t.Episodes[list.SelectedIndex].Start;
                    UpdateView();
                }
            };
            play.Click += (s, e) =>
            {
                if (clock.Enabled)
                    Pause();
                else
                {
                    if (cursor.Value == cursor.Maximum)
                        cursor.Value = 0;
                    clock.Start();
                    play.Text = "Pause";
                }
            };
            clock.Tick += (s, e) =>
            {
                if (cursor.Value == cursor.Maximum)
                    Pause();
                else
                    cursor.Value++;
            };
            plot.MouseDown += (s, e) =>
            {
                if (n > 0)
                {
                    Pause();
                    cursor.Value = start + Math.Max(0, Math.Min(n - 1, (int)Math.Round((e.X - 15.0) * (n - 1) / Math.Max(1,
                        plot.Width - 30))));
                }
            };
            FormClosing += (s, e) => clock.Stop();
            FormClosed += (s, e) => clock.Dispose();
            if (list.Items.Count > 0)
                list.SelectedIndex = 0;
            else
                cursor.Value = cursor.Maximum;
            UpdateView();
        }

        void Pause()
        {
            clock.Stop();
            play.Text = "Play";
        }

        void UpdateView()
        {
            int index = cursor.Value;
            var sample = t.Rows[index];
            jump.Enabled = sample.FlowId != 0;
            n = Math.Min(120, t.Rows.Count);
            start = Math.Max(0, Math.Min(index - n / 2, t.Rows.Count - n));
            Episode episode = list.SelectedItem as Episode;
            summary.Text = episode == null ? "No review windows detected. Inspect individual samples below." : "Selected window   #" +
                (episode.Start + 1) + " to #" + (episode.End + 1) + "     /     " + (episode.Recovered ? "3 quiet intervals followed" : "Recovery unconfirmed") +
                "\r\n" + episode.Tags + "     /     Peak " + Meter.Rate(t.Rows[episode.Peak].Rate) + " at #" +
                (episode.Peak + 1);
            string origin = file ? "Frames " + sample.FirstFrame + " .. " + sample.LastFrame + (sample.FlowId == 0 ? "" : "     First flagged flow " +
                sample.FlowId) : "Duration " + sample.Duration.ToString("0.00") + " s";
            info.Text = "Sample " + (index + 1) + " / " + t.Rows.Count + "     Offset " + (sample.Time - t.Rows[0].Time).ToString("0.0") +
                " s     " + origin + "\r\n" + Meter.Rate(sample.Rate) + "     " + sample.Packets + " packets     " +
                (sample.Signal ? sample.Tags : "No flags") + "\r\n" + (sample.Reference < 12 ? "Learning baseline   " +
                sample.Reference + " / 12" : "Prior median " + Meter.Rate(sample.Median) + "     Burst threshold " +
                Meter.Rate(sample.Limit) + "     n=" + sample.Reference) + "\r\n" + (file ? "Repeated ranges " : "Retransmits ") +
                sample.Retries + "     Resets " + sample.Reset + "     " + (file ? "Zero windows " : "Failed connects ") +
                sample.Pressure + "\r\n" + (file ? "Truncated frames " : "Errors + discards ") + sample.Fault +
                (sample.Gap ? "     /     Discontinuity" : "") + "\r\n" + (sample.Fault > 0 ? "Check measurement quality before interpreting traffic."
                    : sample.Signal ? "Check adjacent samples. Timing alone cannot establish cause."
                    : "No specific action suggested.");
            plot.Invalidate();
        }

        void Draw(object sender, PaintEventArgs args)
        {
            if (n == 0)
                return;
            var graphics = args.Graphics;
            int plotHeight = plot.Height - 65, plotWidth = plot.Width - 30;
            if (plotWidth < 1 || plotHeight < 1)
                return;
            double max = 1;
            for (int j = 0; j < n; j++)
                max = Math.Max(max, t.Rows[start + j].Rate);
            using (var bars = new SolidBrush(mint))
            using (var flag = new SolidBrush(orange))
            using (var gray = new Pen(muted))
            using (var selectionPen = new Pen(Palette.Ink, 2))
            {
                graphics.DrawString("Combined traffic     /     Scale " + Meter.Rate(max) + "     /     #" +
                    (start + 1) + " to #" + (start + n), Font, Brushes.MidnightBlue, 12, 8);
                float step = plotWidth / (float)Math.Max(1, n - 1);
                for (int j = 0; j < n; j++)
                {
                    var sample = t.Rows[start + j];
                    float x = 15 + step * j, y = (float)(plotHeight * sample.Rate / max), width = Math.Min(16, step * .72f);
                    if (sample.Gap)
                        graphics.DrawLine(gray, x - 2, 34, x - 2, plotHeight + 46);
                    graphics.FillRectangle(sample.Signal ? flag : bars, x - width / 2, plotHeight + 38 - y, width, Math.Max(1, y));
                    if (sample.Signal)
                        graphics.FillEllipse(flag, x - 3, plotHeight + 44, 6, 6);
                    if (start + j == cursor.Value)
                        graphics.DrawRectangle(selectionPen, x - width / 2 - 2, 35, width + 4, plotHeight + 18);
                }
            }
        }
    }
}
