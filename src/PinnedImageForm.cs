using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Shiying
{
    sealed class PinnedImageForm : Form
    {
        static readonly List<PinnedImageForm> OpenPins = new List<PinnedImageForm>();
        static Bitmap _lastClosedImage;
        static Point _lastClosedLocation;

        readonly Bitmap _image;
        bool _imageDisposed;
        bool _dragging;
        Point _dragStart;
        Point _windowStart;

        public PinnedImageForm(Bitmap image, Point location)
        {
            _image = image ?? throw new ArgumentNullException(nameof(image));

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            TopMost = true;
            KeyPreview = true;
            DoubleBuffered = true;
            Cursor = Cursors.SizeAll;
            Location = location;
            ClientSize = image.Size;
            MinimumSize = new Size(1, 1);
            MaximumSize = image.Size;
        }

        public static int OpenCount
        {
            get { return OpenPins.Count; }
        }

        public static bool HasLastClosed
        {
            get { return _lastClosedImage != null; }
        }

        public static PinnedImageForm Pin(Bitmap image, Point location)
        {
            var form = new PinnedImageForm(image, location);
            form.Show();
            return form;
        }

        public static void RestoreLastClosed()
        {
            if (_lastClosedImage == null)
            {
                return;
            }

            Pin(new Bitmap(_lastClosedImage), _lastClosedLocation);
        }

        public static void CloseAll()
        {
            PinnedImageForm[] forms = OpenPins.ToArray();
            for (int i = 0; i < forms.Length; i++)
            {
                if (!forms[i].IsDisposed)
                {
                    forms[i].Close();
                }
            }
        }

        public static void ToggleAllVisible()
        {
            if (OpenPins.Count == 0)
            {
                return;
            }

            bool hide = false;
            for (int i = 0; i < OpenPins.Count; i++)
            {
                if (OpenPins[i].Visible)
                {
                    hide = true;
                    break;
                }
            }

            for (int i = 0; i < OpenPins.Count; i++)
            {
                if (OpenPins[i].IsDisposed)
                {
                    continue;
                }

                if (hide)
                {
                    OpenPins[i].Hide();
                }
                else
                {
                    OpenPins[i].Show();
                }
            }
        }

        public static PinnedImageForm[] Snapshot()
        {
            return OpenPins.ToArray();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.DrawImageUnscaled(_image, Point.Empty);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (!OpenPins.Contains(this))
            {
                OpenPins.Add(this);
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            OpenPins.Remove(this);
            if (!_imageDisposed && _image != null)
            {
                if (_lastClosedImage != null)
                {
                    _lastClosedImage.Dispose();
                }

                _lastClosedImage = new Bitmap(_image);
                _lastClosedLocation = Location;
            }

            base.OnFormClosed(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Right)
            {
                Close();
                return;
            }

            if (e.Button == MouseButtons.Left)
            {
                _dragging = true;
                _dragStart = Cursor.Position;
                _windowStart = Location;
                Capture = true;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_dragging)
            {
                return;
            }

            Point now = Cursor.Position;
            Location = new Point(
                _windowStart.X + now.X - _dragStart.X,
                _windowStart.Y + now.Y - _dragStart.Y);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left)
            {
                _dragging = false;
                Capture = false;
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                Close();
                return true;
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_imageDisposed)
            {
                _imageDisposed = true;
                _image.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
