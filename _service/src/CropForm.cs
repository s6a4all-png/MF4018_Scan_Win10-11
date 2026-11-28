using System;
using System.Drawing;
using System.Windows.Forms;

// Preview window with a simple draggable rectangle. The initial rectangle is
// auto-detected, so in most cases the user only has to press the green button.
internal sealed class CropForm : Form
{
    private sealed class CropBox : Control
    {
        public Bitmap Image;
        public Rectangle Selection;
        private bool _dragging;
        private Point _start, _current;
        private Rectangle _before;

        public CropBox()
        {
            DoubleBuffered = true;
            BackColor = Color.White;
        }

        private Rectangle ImageRect()
        {
            if (Image == null || Image.Width <= 0 || Image.Height <= 0)
                return Rectangle.Empty;
            double sx = (double)Width / Image.Width;
            double sy = (double)Height / Image.Height;
            double scale = Math.Min(sx, sy);
            int w = Math.Max(1, (int)(Image.Width * scale));
            int h = Math.Max(1, (int)(Image.Height * scale));
            return new Rectangle((Width - w) / 2, (Height - h) / 2, w, h);
        }

        private Point ToImage(Point p)
        {
            Rectangle r = ImageRect();
            if (r.IsEmpty) return Point.Empty;
            double scale = (double)r.Width / Image.Width;
            int x = (int)Math.Round((p.X - r.X) / scale);
            int y = (int)Math.Round((p.Y - r.Y) / scale);
            x = Math.Max(0, Math.Min(Image.Width - 1, x));
            y = Math.Max(0, Math.Min(Image.Height - 1, y));
            return new Point(x, y);
        }

        private static Rectangle RectFromPoints(Point a, Point b)
        {
            int x = Math.Min(a.X, b.X);
            int y = Math.Min(a.Y, b.Y);
            int w = Math.Abs(a.X - b.X) + 1;
            int h = Math.Abs(a.Y - b.Y) + 1;
            return new Rectangle(x, y, w, h);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.Clear(Color.White);
            Rectangle ir = ImageRect();
            if (ir.IsEmpty) return;
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.DrawImage(Image, ir);

            Rectangle sel = Selection.IsEmpty ? ir : Selection;
            double scale = (double)ir.Width / Image.Width;
            Rectangle sr = new Rectangle(
                ir.X + (int)(sel.X * scale),
                ir.Y + (int)(sel.Y * scale),
                Math.Max(2, (int)(sel.Width * scale)),
                Math.Max(2, (int)(sel.Height * scale)));

            using (SolidBrush fill = new SolidBrush(Color.FromArgb(45, 46, 204, 113)))
                g.FillRectangle(fill, sr);
            using (Pen pen = new Pen(Color.FromArgb(39, 174, 96), 3))
                g.DrawRectangle(pen, sr);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (Image == null || e.Button != MouseButtons.Left) return;
            _before = Selection;
            _dragging = true;
            _start = ToImage(e.Location);
            _current = _start;
            Selection = new Rectangle(_start.X, _start.Y, 1, 1);
            Capture = true;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!_dragging) return;
            _current = ToImage(e.Location);
            Selection = RectFromPoints(_start, _current);
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (!_dragging) return;
            _dragging = false;
            Capture = false;
            if (Selection.Width < 12 || Selection.Height < 12)
                Selection = _before;
            Invalidate();
        }
    }

    private readonly CropBox _box;

    public Rectangle SelectedRect { get; private set; }
    public bool UseWholePage { get; private set; }

    public CropForm(ScanImage preview)
    {
        if (preview == null) throw new ArgumentNullException("preview");

        Text = "Выберите кусочек для сканирования";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        Font = new Font("Segoe UI", 12F);
        ClientSize = new Size(820, 520);

        Label hint = new Label();
        hint.Text = "Обведите нужный кусочек прямоугольником. Если рамка уже правильная — ничего не трогайте.";
        hint.Location = new Point(20, 10);
        hint.Size = new Size(780, 30);
        hint.Font = new Font("Segoe UI", 13F);
        hint.ForeColor = Color.FromArgb(60, 60, 60);
        Controls.Add(hint);

        Bitmap bmp = ImageTools.ToBitmap(preview);
        _box = new CropBox();
        _box.Location = new Point(20, 44);
        _box.Size = new Size(780, 400);
        _box.Image = bmp;
        _box.Selection = ImageTools.AutoCrop(preview, 235);
        Controls.Add(_box);

        Button ok = new Button();
        ok.Text = "Сканировать выбранное";
        ok.Location = new Point(20, 458);
        ok.Size = new Size(330, 54);
        ok.Font = new Font("Segoe UI", 14F, FontStyle.Bold);
        ok.BackColor = Color.FromArgb(39, 174, 96);
        ok.ForeColor = Color.White;
        ok.FlatStyle = FlatStyle.Flat;
        ok.FlatAppearance.BorderSize = 0;
        ok.Click += delegate
        {
            SelectedRect = _box.Selection;
            UseWholePage = false;
            DialogResult = DialogResult.OK;
            Close();
        };
        Controls.Add(ok);

        Button all = new Button();
        all.Text = "Сканировать весь лист";
        all.Location = new Point(366, 458);
        all.Size = new Size(250, 54);
        all.Font = new Font("Segoe UI", 12F);
        all.Click += delegate
        {
            SelectedRect = new Rectangle(0, 0, bmp.Width, bmp.Height);
            UseWholePage = true;
            DialogResult = DialogResult.OK;
            Close();
        };
        Controls.Add(all);

        Button cancel = new Button();
        cancel.Text = "Отмена";
        cancel.Location = new Point(632, 458);
        cancel.Size = new Size(168, 54);
        cancel.Font = new Font("Segoe UI", 12F);
        cancel.Click += delegate
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };
        Controls.Add(cancel);
        CancelButton = cancel;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && _box != null && _box.Image != null)
            _box.Image.Dispose();
        base.Dispose(disposing);
    }
}
