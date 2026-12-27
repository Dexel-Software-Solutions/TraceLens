using System;
using System.Drawing;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;

namespace TraceLens
{
    class Live : Workspace
    {
        readonly Color mint = Palette.Blue, blue = Palette.Teal, bg = Color.White, panel = Palette.Surface, soft = Palette.Muted;
        Timer timer = new Timer
        {
            Interval = 1000
        };
        Meter meter = new Meter();
        List<double[]> points = new List<double[]>();
        Label state = new Label(), rates = new Label(), metrics = new Label(), total = new Label();
        ListBox events = new ListBox();
        Button toggle = new Button();
        PictureBox chart = new PictureBox();
        long packets, rx, tx, repeat, failed, resets, errors, drops;
        double elapsed, peak;
        int ticks;
        Timeline trace = new Timeline();
        readonly Button ab = new Button();
        readonly List<Slice> before = new List<Slice>(), after = new List<Slice>();
        int phase;
        bool skip;
        bool gap;
        public int Samples
        {
            get
            {
                return ticks;
            }
        }

        void Row(TableLayoutPanel table, Control c, int y)
        {
            c.Dock = DockStyle.Fill;
            table.Controls.Add(c, 0, y);
        }

        public Live(bool startSampling = true)
        {
            Text = "TraceLens   /   Live monitor";
            BackColor = bg;
            ForeColor = Palette.Ink;
            Size = new Size(1150, 780);
            MinimumSize = new Size(1000, 680);
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Segoe UI", 10);
            var layout = new TableLayoutPanel
            {
                ColumnCount = 1,
                RowCount = 8,
                Dock = DockStyle.Fill,
                Padding = new Padding(22)
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int h in new[]
            {
                51,
                34,
                52,
                0,
                45,
                68,
                137,
                31
            })
                layout.RowStyles.Add(new RowStyle(h == 0 ? SizeType.Percent : SizeType.Absolute, h == 0 ? 100 : h));
            Controls.Add(layout);
            var top = new FlowLayoutPanel();
            top.Controls.Add(new Label
            {
                Text = "Live traffic",
                ForeColor = mint,
                Font = new Font("Segoe UI", 19, FontStyle.Bold),
                Width = 245,
                Height = 44
            });
            toggle.Text = "Pause";
            toggle.BackColor = mint;
            toggle.ForeColor = bg;
            toggle.Width = 118;
            toggle.Height = 36;
            toggle.FlatStyle = FlatStyle.Flat;
            toggle.Click += (s, e) =>
            {
                if (timer.Enabled)
                {
                    timer.Stop();
                    toggle.Text = "Resume";
                    state.Text = "PAUSED    /    No sampling";
                }
                else
                    Start();
            };
            top.Controls.Add(toggle);

            var restart = new Button
            {
                Text = "Reset session",
                FlatStyle = FlatStyle.Flat,
                Width = 150,
                Height = 36
            };
            restart.Click += (s, e) =>
            {
                timer.Stop();
                trace = new Timeline();
                ResetPair();
                points.Clear();
                events.Items.Clear();
                ticks = 0;
                packets = rx = tx = repeat = failed = resets = errors = drops = 0;
                elapsed = peak = 0;
                metrics.Text = total.Text = "";
                chart.Invalidate();
                Start();
            };
            top.Controls.Add(restart);

            var replay = new Button
            {
                Text = "Incident replay",
                Width = 164,
                Height = 36,
                FlatStyle = FlatStyle.Flat,
                ForeColor = Palette.Warn
            };
            top.Controls.Add(replay);
            replay.Click += (s, e) =>
            {
                if (trace.Rows.Count == 0)
                {
                    state.Text = "Wait for the first interval.";
                    return;
                }

                bool running = timer.Enabled;
                timer.Stop();
                using (var w = new Replay(trace, false))
                    w.ShowDialog(this);
                if (running)
                    Start();
            };
            ab.Width = 154;
            ab.Height = 36;
            ab.ForeColor = mint;
            ab.FlatStyle = FlatStyle.Flat;
            ab.Click += (s, e) => Advance();
            ResetPair();
            top.Controls.Add(ab);
            Row(layout, top, 0);
            state.ForeColor = soft;
            Row(layout, state, 1);
            rates.Font = new Font("Segoe UI", 16, FontStyle.Bold);
            Row(layout, rates, 2);
            chart.BackColor = panel;
            chart.Paint += Draw;
            Row(layout, chart, 3);
            metrics.ForeColor = mint;
            metrics.TextAlign = ContentAlignment.MiddleLeft;
            Row(layout, metrics, 4);
            total.ForeColor = soft;
            Row(layout, total, 5);
            events.BackColor = panel;
            events.ForeColor = Palette.Ink;
            events.BorderStyle = BorderStyle.None;
            events.IntegralHeight = false;
            Row(layout, events, 6);
            Row(layout, new Label
            {
                ForeColor = soft,
                Text = "Interface totals may overlap on VPNs. TCP counters are system-wide. Events are observations, not attack verdicts."
            },
                7);
            timer.Tick += (s, e) => Tick();
            if (startSampling) Shown += (s, e) => Start();
            FormClosing += (s, e) => timer.Stop();
            FormClosed += (s, e) => timer.Dispose();
        }

        public void TestReplay()
        {
            timer.Stop();
            using (var w = new Replay(trace, false))
            {
                w.Shown += (s, e) => w.BeginInvoke(new Action(() =>
                {
                    w.Refresh();
                    w.Close();
                }));
                w.ShowDialog(this);
            }
        }

        void Start()
        {
            gap = trace.Rows.Count != 0;
            meter = new Meter();
            toggle.Text = "Pause";
            rates.Text = "Measuring first interval ...";
            state.Text = "Starting local counters";
            try
            {
                meter.Tick();
                timer.Start();
            }
            catch (Exception ex)
            {
                StopError(ex);
            }
        }

        void ResetPair()
        {
            before.Clear();
            after.Clear();
            phase = 0;
            ab.Text = "Record A";
        }

        void Advance()
        {
            if (!timer.Enabled)
            {
                state.Text = "Resume sampling before recording.";
                return;
            }

            if (phase == 0)
            {
                phase = 1;
                skip = true;
                ab.Text = "Finish A";
                return;
            }

            if (phase == 1)
            {
                if (before.Count == 0)
                    return;
                phase = 2;
                ab.Text = "Record B";
                return;
            }

            if (phase == 2)
            {
                phase = 3;
                skip = true;
                ab.Text = "Compare A / B";
                return;
            }

            if (after.Count == 0)
                return;
            timer.Stop();
            using (var w = new CompareView(Comparison.Windows(before.ToArray(), after.ToArray())))
                w.ShowDialog(this);
            ResetPair();
            Start();
        }

        void Record(Meter m)
        {
            if (phase != 1 && phase != 3)
                return;
            if (skip)
            {
                skip = false;
                return;
            }

            var items = phase == 1 ? before : after;
            var latest = trace.Rows.Last();
            if (m.Families != 3)
                latest.Gap = true;
            items.Add(latest);
            if (items.Count == 1800)
            {
                phase++;
                ab.Text = phase == 2 ? "Record B" : "Compare A / B";
            }
            else
                ab.Text = (phase == 1 ? "Finish A  " : "Compare  ") + (int)items.Sum(x => x.Duration) + " s";
        }

        void StopError(Exception ex)
        {
            timer.Stop();
            state.Text = "Counters unavailable / " + ex.GetType().Name;
            rates.Text = "Sampling stopped";
            toggle.Text = "Retry";
        }

        void Note(string s)
        {
            events.Items.Insert(0, DateTime.Now.ToString("HH:mm:ss") + "    " + s);
            if (events.Items.Count > 120)
                events.Items.RemoveAt(120);
        }

        void Tick()
        {
            try
            {
                var snapshot = meter;
                if (!snapshot.Tick())
                    return;
                ticks++;
                elapsed += snapshot.Seconds;
                if (trace.Rows.Count >= 3600)
                {
                    trace.Rows.RemoveAt(0);
                    trace.Limited = true;
                }

                trace.Rows.Add(new Slice
                {
                    Time = elapsed - snapshot.Seconds,
                    Duration = snapshot.Seconds,
                    Packets = snapshot.Packets,
                    Bytes = snapshot.Rx + snapshot.Tx,
                    Retries = snapshot.Retry,
                    Pressure = snapshot.Failed,
                    Reset = snapshot.Resets,
                    Fault = snapshot.Errors + snapshot.Drops,
                    Gap = gap || snapshot.Changed || snapshot.Links == 0 || snapshot.Seconds > 4
                });
                Record(snapshot);
                gap = snapshot.Links == 0;
                rx += snapshot.Rx;
                tx += snapshot.Tx;
                packets += snapshot.Packets;
                repeat += snapshot.Retry;
                failed += snapshot.Failed;
                resets += snapshot.Resets;
                errors += snapshot.Errors;
                drops += snapshot.Drops;
                peak = Math.Max(peak, snapshot.Down + snapshot.Up);
                state.Text = (snapshot.Links == 0 ? "NO ACTIVE INTERFACES" : "LIVE     /     " + snapshot.Links +
                    " active interfaces") + "     /     TCP " + new[]
                {
                    "unavailable",
                    "IPv4",
                    "IPv6",
                    "IPv4 + IPv6"
                }[snapshot.Families] + "     /     " + elapsed.ToString("N0") + " seconds sampled";
                rates.Text = "IN   " + Meter.Rate(snapshot.Down) + "        OUT   " + Meter.Rate(snapshot.Up) +
                    "        " + snapshot.Pps.ToString("N0") + " packets/s";
                metrics.Text = "SESSION      Retransmits   " + repeat + "       Failed connects   " +
                    failed + "       TCP resets   " + resets + "       Interface errors   " + errors +
                    "       Discards   " + drops;
                total.Text = "Received   " + rx.ToString("N0") + " B       Sent   " + tx.ToString("N0") +
                    " B       Packets   " + packets.ToString("N0") + "       Peak combined   " +
                    Meter.Rate(peak) + "\r\n" + (snapshot.Families == 0 ? "TCP counters unavailable" : "Current TCP connections   " +
                    snapshot.Connections) + "       /       Recent observations";
                points.Add(new[] { snapshot.Down, snapshot.Up });
                if (points.Count > 120)
                    points.RemoveAt(0);
                chart.Invalidate();
                if (snapshot.Changed)
                    Note("Counter or interface change. Some deltas omitted.");
                if (snapshot.Errors + snapshot.Drops > 0)
                    Note("Interface errors " + snapshot.Errors + "   /   discarded " + snapshot.Drops);
                if (snapshot.Failed + snapshot.Resets + snapshot.Retry > 0)
                    Note("TCP retries " + snapshot.Retry + "   /   failed connects " + snapshot.Failed + "   /   resets " + snapshot.Resets);
                if (ticks == 1)
                    Note("First interval measured.");
            }
            catch (Exception e)
            {
                StopError(e);
            }
        }

        void Draw(object sender, PaintEventArgs e)
        {
            var graphics = e.Graphics;
            int plotWidth = chart.Width - 120, plotHeight = chart.Height - 75;
            if (plotWidth <= 0 || plotHeight <= 0)
                return;
            if (points.Count == 0)
            {
                TextRenderer.DrawText(graphics, "Waiting for the first sample", Font, chart.ClientRectangle,
                    Palette.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                return;
            }

            double scale = Math.Max(4, points.Max(x => Math.Max(x[0], x[1])));
            graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var pen = new Pen(Palette.Line))
            using (var gray = new SolidBrush(soft))
            {
                for (int j = 0; j <= 4; j++)
                {
                    int y = 43 + plotHeight * j / 4;
                    graphics.DrawLine(pen, 100, y, plotWidth + 100, y);
                    graphics.DrawString(Meter.Rate(scale * (4 - j) / 4), Font, gray, 6, y - 10);
                }

                graphics.DrawString("Last 120 samples", Font, gray, plotWidth - 70, 9);
            }

            for (int j = 0; j < 2; j++)
                using (var seriesPen = new Pen(j == 0 ? mint : blue, 2))
                {
                    graphics.DrawString(j == 0 ? "Inbound" : "Outbound", Font, seriesPen.Brush, 100 + j * 110, 9);
                    PointF previous = new PointF();
                    for (int i = 0; i < points.Count; i++)
                    {
                        var point = new PointF(100 + plotWidth * (120 - points.Count + i) / 119f, 43 + plotHeight - (float)(points[i][j] * plotHeight / scale));
                        if (i > 0)
                            graphics.DrawLine(seriesPen, previous, point);
                        if (i == points.Count - 1)
                            graphics.FillEllipse(seriesPen.Brush, point.X - 3, point.Y - 3, 6, 6);
                        previous = point;
                    }
                }
        }
    }
}


