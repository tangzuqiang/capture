using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Shiying
{
    // 屏幕左侧弹出的音量 OSD：大数字 + 进度条，停留一段时间后自动隐藏。
    // 不激活、不进任务栏，连续按键时刷新数字并重新计时。
    sealed class VolumeOsdForm : Form
    {
        const int HideDelayMs = 1800;

        readonly Timer _hideTimer;
        int _percent;

        public VolumeOsdForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            DoubleBuffered = true;
            BackColor = Theme.Surface;
            Size = new Size(196, 92);
            Padding = new Padding(0);

            _hideTimer = new Timer();
            _hideTimer.Interval = HideDelayMs;
            _hideTimer.Tick += (s, e) => Hide();

            Location = LeftCenterLocation(Size);
        }

        public void ShowVolume(int percent)
        {
            _percent = Math.Max(0, Math.Min(100, percent));

            if (!Visible)
            {
                Location = LeftCenterLocation(Size);
                Show();
            }

            _hideTimer.Stop();
            _hideTimer.Start();
            Invalidate();
        }

        static Point LeftCenterLocation(Size size)
        {
            Rectangle area = Screen.PrimaryScreen != null
                ? Screen.PrimaryScreen.WorkingArea
                : new Rectangle(0, 0, 1280, 720);
            int x = 24;
            int y = area.Y + (area.Height - size.Height) / 2;
            return new Point(x, y);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible)
            {
                _hideTimer.Stop();
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.RoundCorners(Handle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Surface);

            var card = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath path = Theme.Round(card, 16))
            {
                using (var fill = new SolidBrush(Theme.Surface))
                {
                    g.FillPath(fill, path);
                }

                using (var border = new Pen(Theme.Line, 1f))
                {
                    g.DrawPath(border, path);
                }
            }

            DrawSpeaker(g, new Rectangle(20, 26, 34, 40), Theme.Text, _percent > 0);

            var numberRect = new Rectangle(66, 18, 112, 30);
            using (var numberFont = new Font("Microsoft YaHei UI", 17f, FontStyle.Bold, GraphicsUnit.Point))
            {
                TextRenderer.DrawText(
                    g,
                    _percent + "%",
                    numberFont,
                    numberRect,
                    Color.White,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            }

            var track = new RectangleF(20, 68, 156, 7);
            using (var back = new SolidBrush(Theme.SurfaceHigh))
            {
                using (GraphicsPath backPath = Theme.Round(track, 3.5f))
                {
                    g.FillPath(back, backPath);
                }
            }

            if (_percent > 0)
            {
                float fillWidth = track.Width * _percent / 100f;
                var fillRect = new RectangleF(track.X, track.Y, fillWidth, track.Height);
                using (GraphicsPath fillPath = Theme.Round(fillRect, 3.5f))
                using (LinearGradientBrush brush = Theme.AccentBrush(fillRect))
                {
                    g.FillPath(brush, fillPath);
                }
            }
        }

        static void DrawSpeaker(Graphics g, Rectangle bounds, Color color, bool on)
        {
            // 振膜矩形
            var body = new Rectangle(bounds.X, bounds.Y + bounds.Height / 2 - 7, 9, 14);
            using (var brush = new SolidBrush(color))
            {
                g.FillRectangle(brush, body);

                // 号角三角
                var horn = new GraphicsPath();
                horn.AddLine(body.Right, body.Top + 1, bounds.Right, bounds.Y + 2);
                horn.AddLine(bounds.Right, bounds.Y + 2, bounds.Right, bounds.Bottom - 2);
                horn.AddLine(bounds.Right, bounds.Bottom - 2, body.Right, body.Bottom - 1);
                horn.CloseFigure();
                g.FillPath(brush, horn);

                if (on)
                {
                    // 声波弧线
                    int cx = bounds.Right - 2;
                    g.DrawArc(new Pen(color, 1.6f), cx - 4, bounds.Y + 6, 12, bounds.Height - 12, -55, 110);
                    g.DrawArc(new Pen(color, 1.6f), cx - 1, bounds.Y + 2, 18, bounds.Height - 4, -55, 110);
                }
            }
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
                cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
                return cp;
            }
        }
    }
}
