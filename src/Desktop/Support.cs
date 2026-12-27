using System.Drawing;
using System.Windows.Forms;

namespace TraceLens
{
    sealed class Support : Workspace
    {
        public Support()
        {
            Text = "About TraceLens   /   Help and support";
            BackColor = Color.White;
            ForeColor = Palette.Ink;
            Font = new Font("Segoe UI", 11);
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = MaximizeBox = false;
            ClientSize = new Size(650, 416);
            var mint = Palette.Blue;
            var page = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(24),
                ColumnCount = 1,
                RowCount = 7
            };
            page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int h in new[]
            {
                58,
                48,
                30,
                48,
                30,
                48,
                42
            })
                page.RowStyles.Add(new RowStyle(SizeType.Absolute, h));
            Controls.Add(page);
            page.Controls.Add(new Label
            {
                Text = "TraceLens   v" + Credits.Version,
                ForeColor = mint,
                Font = new Font("Segoe UI", 22, FontStyle.Bold),
                Dock = DockStyle.Fill
            });
            page.Controls.Add(new Label { Text = Credits.By, Dock = DockStyle.Fill });
            foreach (string url in new[]
            {
                Credits.GitHub,
                Credits.Facebook
            })
            {
                page.Controls.Add(new Label
                {
                    Text = url == Credits.GitHub ? "GitHub support" : "Facebook support",
                    ForeColor = Palette.Muted,
                    Dock = DockStyle.Fill
                });
                var address = new TextBox
                {
                    Text = url,
                    ReadOnly = true,
                    BackColor = BackColor,
                    ForeColor = mint,
                    BorderStyle = BorderStyle.None,
                    Dock = DockStyle.Fill
                };
                address.Click += (s, e) => address.SelectAll();
                page.Controls.Add(address);
            }

            page.Controls.Add(new Label
            {
                Text = "Select an address and press Ctrl+C to copy it.",
                ForeColor = Palette.Muted,
                Dock = DockStyle.Fill
            });
        }
    }
}
