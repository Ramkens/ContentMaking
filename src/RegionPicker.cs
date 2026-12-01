using System;
using System.Drawing;
using System.Windows.Forms;
using ContentMaker.Ui;

namespace ContentMaker
{
    /// <summary>Окно, в котором мышкой обводят область кадра. Результат - прямоугольник в процентах кадра.</summary>
    public class RegionPicker : Form
    {
        public RectangleF Region_;
        readonly Image _frame;
        readonly Painted _canvas = new Canvas();
        Point _from;
        RectangleF _start;
        bool _drag, _move;

        class Canvas : Painted { }

        public RegionPicker(Image frame, RectangleF current, string title)
        {
            _frame = frame;
            Region_ = current;
            Text = title + "  (рамку можно перетаскивать)";
            BackColor = Theme.Back;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.None;
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            double k = Math.Min(area.Width * 0.75 / frame.Width, area.Height * 0.7 / frame.Height);
            var size = new Size((int)(frame.Width * k), (int)(frame.Height * k));
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ClientSize = new Size(size.Width, size.Height + Theme.Px(56));
            _canvas.SetBounds(0, 0, size.Width, size.Height);
            _canvas.Cursor = Cursors.Cross;
            var ok = new FlatButton("Готово", 140) { Primary = true };
            var cancel = new FlatButton("Отмена", 110);
            ok.SetBounds(size.Width - ok.Width - Theme.Px(12), size.Height + Theme.Px(10), ok.Width, Theme.Px(36));
            cancel.SetBounds(ok.Left - cancel.Width - Theme.Px(10), ok.Top, cancel.Width, Theme.Px(36));
            ok.Click += delegate { DialogResult = DialogResult.OK; };
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; };
            var all = new FlatButton("Весь кадр", 110);
            all.SetBounds(Theme.Px(12), ok.Top, all.Width, Theme.Px(36));
            all.Click += delegate { Region_ = new RectangleF(0, 0, 100, 100); _canvas.Invalidate(); };
            Controls.AddRange(new Control[] { _canvas, ok, cancel, all });

            _canvas.Paint += delegate(object o, PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.DrawImage(_frame, 0, 0, _canvas.Width, _canvas.Height);
                var r = new RectangleF(Region_.X * _canvas.Width / 100, Region_.Y * _canvas.Height / 100,
                                       Region_.Width * _canvas.Width / 100, Region_.Height * _canvas.Height / 100);
                using (var shade = new SolidBrush(Color.FromArgb(120, 0, 0, 0)))
                {
                    g.FillRectangle(shade, 0, 0, _canvas.Width, r.Top);
                    g.FillRectangle(shade, 0, r.Bottom, _canvas.Width, _canvas.Height - r.Bottom);
                    g.FillRectangle(shade, 0, r.Top, r.Left, r.Height);
                    g.FillRectangle(shade, r.Right, r.Top, _canvas.Width - r.Right, r.Height);
                }
                using (var pen = new Pen(Theme.Accent, Theme.Px(3))) g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
            };
            _canvas.MouseDown += delegate(object o, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                _drag = true;
                _from = e.Location;
                _start = Region_;
                // Нажали внутри рамки - двигаем её; снаружи (или рамка на весь кадр) - рисуем новую.
                _move = Region_.Contains(e.X * 100f / _canvas.Width, e.Y * 100f / _canvas.Height) && (Region_.Width < 99 || Region_.Height < 99);
            };
            _canvas.MouseUp += delegate { _drag = false; };
            _canvas.MouseMove += delegate(object o, MouseEventArgs e)
            {
                if (!_drag) return;
                if (_move)
                {
                    float nx = _start.X + (e.X - _from.X) * 100f / _canvas.Width, ny = _start.Y + (e.Y - _from.Y) * 100f / _canvas.Height;
                    Region_ = new RectangleF(Math.Max(0, Math.Min(100 - _start.Width, nx)), Math.Max(0, Math.Min(100 - _start.Height, ny)),
                                             _start.Width, _start.Height);
                }
                else
                {
                    int x = Math.Max(0, Math.Min(_canvas.Width, e.X)), y = Math.Max(0, Math.Min(_canvas.Height, e.Y));
                    float w = Math.Abs(x - _from.X) * 100f / _canvas.Width, h = Math.Abs(y - _from.Y) * 100f / _canvas.Height;
                    if (w < 5 || h < 5) return;
                    Region_ = new RectangleF(Math.Min(x, _from.X) * 100f / _canvas.Width, Math.Min(y, _from.Y) * 100f / _canvas.Height, w, h);
                }
                _canvas.Invalidate();
            };
        }
    }
}
