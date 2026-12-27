using System;
using System.Drawing;
using System.Windows.Forms;
using System.Linq;

namespace TraceLens
{
    static class Palette
    {
        public static readonly Color Ink = Color.FromArgb(21, 39, 63), Muted = Color.FromArgb(71,
            93, 119), Blue = Color.FromArgb(24, 87, 199), Teal = Color.FromArgb(0, 124,
            115), Warn = Color.FromArgb(170, 74, 10), Line = Color.FromArgb(207, 219, 233),
            Surface = Color.FromArgb(244, 248, 253), Selected = Color.FromArgb(219, 235,
            255);
        public static void Style(Control root)
        {
            foreach (Control c in root.Controls)
            {
                var b = c as Button;
                if (b != null)
                {
                    bool primary = b.Text == "Open capture" || b.Text == "Play" || b.Text == "Pause";
                    b.FlatStyle = FlatStyle.Flat;
                    b.UseVisualStyleBackColor = false;
                    b.Cursor = Cursors.Hand;
                    b.BackColor = primary ? Blue : Color.White;
                    b.ForeColor = primary ? Color.White : Ink;
                    b.FlatAppearance.BorderColor = primary ? Blue : Line;
                    b.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(15, 70, 165) : Surface;
                    b.FlatAppearance.MouseDownBackColor = primary ? Color.MidnightBlue : Selected;
                    continue;
                }

                var grid = c as DataGridView;
                if (grid != null)
                {
                    grid.BackgroundColor = Color.White;
                    grid.GridColor = Line;
                    grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
                    grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
                    grid.ColumnHeadersDefaultCellStyle.BackColor = Surface;
                    grid.ColumnHeadersDefaultCellStyle.ForeColor = Muted;
                    grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Surface;
                    grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = Ink;
                    grid.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.False;
                    grid.ColumnHeadersHeight = 39;
                    grid.RowTemplate.Height = 34;
                    grid.AllowUserToResizeRows = false;
                    grid.DefaultCellStyle.BackColor = Color.White;
                    grid.DefaultCellStyle.ForeColor = Ink;
                    grid.DefaultCellStyle.SelectionForeColor = Ink;
                    grid.DefaultCellStyle.SelectionBackColor = Selected;
                    grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(249, 251, 254);
                    continue;
                }

                if (c is TextBox && !((TextBox)c).ReadOnly)
                    c.BackColor = Color.White;
                if (c is ListBox)
                {
                    ((ListBox)c).ItemHeight = 24;
                    c.BackColor = Surface;
                }

                if (c is PictureBox)
                    c.Resize += delegate
                    {
                        c.Invalidate();
                    };
                if (c is FlowLayoutPanel)
                {
                    var flow = (FlowLayoutPanel)c;
                    flow.WrapContents = false;
                    flow.AutoScroll = true;
                }

                if (c.HasChildren)
                    Style(c);
            }
        }
    }

    class Workspace : Form
    {
        internal Button Dismiss;
        internal bool CompactTest;
        static readonly Icon BrandIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        protected Workspace()
        {
            Icon = BrandIcon;
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.White;
        }

        protected override void OnLoad(EventArgs e)
        {
            bool main = this is App, small = this is Support;
            var area = Screen.FromControl(this).WorkingArea;
            var content = Controls[0];
            SuspendLayout();
            MinimumSize = new Size(Math.Min(area.Width, small ? 420 : 610), Math.Min(area.Height, small ? 300 : 440));
            if (!main)
            {
                var footer = new TableLayoutPanel
                {
                    Dock = DockStyle.Bottom,
                    Height = 56,
                    Padding = new Padding(18, 8, 18, 8),
                    BackColor = Palette.Surface,
                    RowCount = 1,
                    ColumnCount = 2
                };
                footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
                footer.Controls.Add(new Label
                {
                    Text = this is Live ? "Closing stops sampling and clears this session." : "Esc   ·   Close this window",
                    Dock = DockStyle.Fill,
                    TextAlign = ContentAlignment.MiddleLeft,
                    ForeColor = Palette.Muted
                },
                    0, 0);
                Dismiss = new Button
                {
                    Name = "ClosePanel",
                    Text = "Close",
                    AccessibleName = "Close this window",
                    Dock = DockStyle.Fill,
                    Margin = Padding.Empty
                };
                Dismiss.Click += delegate
                {
                    Close();
                };
                footer.Controls.Add(Dismiss, 1, 0);
                Controls.Add(footer);
                CancelButton = Dismiss;
            }

            var viewport = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true
            };
            Controls.Remove(content);
            Controls.Add(viewport);
            viewport.BringToFront();
            viewport.Controls.Add(content);
            content.Dock = DockStyle.None;
            content.Location = Point.Empty;
            Size needed = small ? new Size(600, 346) : new Size(1010, main ? 570 : 575);
            viewport.AutoScrollMinSize = needed;
            Action resize = () =>
            {
                content.Size = new Size(Math.Max(needed.Width, viewport.ClientSize.Width),
                    Math.Max(needed.Height, viewport.ClientSize.Height));
            };
            viewport.ClientSizeChanged += delegate
            {
                resize();
            };
            Palette.Style(this);
            Size = new Size(Math.Min(area.Width, Width), Math.Min(area.Height, Height));
            if (CompactTest)
                Size = new Size(760, 530);
            if (!CompactTest)
                Location = new Point(Math.Max(area.Left, Math.Min(Left, area.Right - Width)),
                    Math.Max(area.Top, Math.Min(Top, area.Bottom - Height)));
            ResumeLayout(true);
            resize();
            base.OnLoad(e);
        }

        protected override bool ProcessCmdKey(ref Message m, Keys keys)
        {
            if (keys == Keys.Escape && Dismiss != null)
            {
                Close();
                return true;
            }

            return base.ProcessCmdKey(ref m, keys);
        }

        internal void TestEscape()
        {
            Message m = new Message();
            ProcessCmdKey(ref m, Keys.Escape);
        }
    }
}
