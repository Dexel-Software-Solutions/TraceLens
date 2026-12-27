using System;
using System.Windows.Forms;
using System.Drawing;
using System.Linq;

namespace TraceLens
{
    static class WindowChecks
    {
        public static int RunDiagnostics(string[] args)
        {
            if (args.Length == 1 && args[0] == "--live-test")
            {
                using (var win = new Live())
                using (var clock = new System.Windows.Forms.Timer
                {
                    Interval = 3500
                })
                {
                    clock.Tick += (s, e) =>
                    {
                        clock.Stop();
                        if (win.Samples >= 1)
                            win.TestReplay();
                        win.Close();
                    };
                    clock.Start();
                    Application.Run(win);
                    return win.Samples >= 2 ? 0 : 1;
                }
            }

            if (args.Length == 1 && args[0] == "--test")
            {
                try
                {
                    Checks.Run();
                    using (var support = new Support())
                    {
                        bool ok = false;
                        support.Shown += (s, e) => support.BeginInvoke(new Action(() =>
                        {
                            var fields = support.Controls.OfType<Panel>().SelectMany(x => x.Controls.OfType<TableLayoutPanel>())
                                .SelectMany(x => x.Controls.OfType<TextBox>()).ToArray();
                            ok = fields.Length == 2 && fields.All(x => x.Visible && x.ReadOnly) &&
                                fields[0].Text == Credits.GitHub && fields[1].Text == Credits.Facebook;
                            support.Close();
                        }));
                        support.ShowDialog();
                        if (!ok)
                            return 2;
                    }

                    using (var p = new PathView(new PathReport()))
                    using (var v = new CompareView(new Comparison()))
                    {
                        p.CreateControl();
                        v.CreateControl();
                    }

                    using (var app = new App())
                    {
                        app.Shown += (s, e) => app.BeginInvoke(new Action(app.Close));
                        Application.Run(app);
                    }

                    return 0;
                }
                catch
                {
                    return 1;
                }
            }

            return 1;
        }

        static Workspace Make(int id)
        {
            switch (id)
            {
                case 0:
                    return new Support();
                case 1:
                    return new CompareView(new Comparison());
                case 2:
                    return new PathView(new PathReport());
                case 3:
                    var t = new Timeline();
                    t.Rows.Add(new Slice());
                    return new Replay(t, true);
                case 4:
                    return new Live(false);
                default:
                    return new App();
            }
        }

        static int CheckLayout(Workspace window, bool compact)
        {
            var viewport = window.Controls.OfType<Panel>().Single(panel => panel.GetType() == typeof(Panel));
            viewport.AutoScrollPosition = new Point(900, 900);
            window.PerformLayout();
            if (window.BackColor != Color.White) return 1;
            if (window is App) return 0;

            var close = window.Dismiss;
            if (close == null || !close.Visible || !close.Enabled || close.Text != "Close") return 2;

            var bounds = window.RectangleToClient(close.RectangleToScreen(close.ClientRectangle));
            if (!window.ClientRectangle.Contains(bounds) || bounds.Width < 80 ||
                bounds.Height < 28 || viewport.Bottom > bounds.Top) return 3;

            if (compact) window.TestEscape();
            else close.PerformClick();
            return window.DialogResult != DialogResult.None || !window.Visible ? 0 : 4;
        }

        static int CheckWindow(int id, bool compact)
        {
            using (var window = Make(id))
            {
                int result = 5;
                window.CompactTest = compact;
                window.ShowInTaskbar = false;
                window.Opacity = 0;
                window.Shown += delegate
                {
                    window.BeginInvoke(new Action(() =>
                    {
                        try { result = CheckLayout(window, compact); }
                        finally { if (window.Visible) window.Close(); }
                    }));
                };
                window.ShowDialog();
                return result == 0 ? 0 : 100 * result + 10 + 2 * id + (compact ? 1 : 0);
            }
        }

        public static int Run()
        {
            for (int id = 0; id < 6; id++)
            {
                int standard = CheckWindow(id, false);
                if (standard != 0) return standard;
                int compact = CheckWindow(id, true);
                if (compact != 0) return compact;
            }
            return 0;
        }
    }
}

