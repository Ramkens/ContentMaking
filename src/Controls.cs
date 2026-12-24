using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ContentMaker.Ui
{
    /// <summary>Цвета, шрифты и масштаб интерфейса.</summary>
    public static class Theme
    {
        public static float Scale = 1f;
        public static readonly Color Back = Color.FromArgb(12, 13, 18);
        public static readonly Color Panel = Color.FromArgb(18, 20, 27);
        public static readonly Color Surface = Color.FromArgb(24, 27, 36);     // карточка раздела
        public static readonly Color Line = Color.FromArgb(35, 39, 51);        // её граница
        public static readonly Color Card = Color.FromArgb(36, 40, 53);        // поля и кнопки
        public static readonly Color CardHover = Color.FromArgb(46, 51, 67);
        public static readonly Color Border = Color.FromArgb(56, 62, 80);
        public static readonly Color Text = Color.FromArgb(240, 242, 246);
        public static readonly Color Muted = Color.FromArgb(150, 158, 176);
        public static readonly Color Accent = Color.FromArgb(255, 45, 85);
        public static readonly Color Accent2 = Color.FromArgb(255, 122, 61);
        public static readonly Color AccentSoft = Color.FromArgb(62, 27, 42);
        public static readonly Color Good = Color.FromArgb(74, 222, 146);
        public static readonly Color GoodSoft = Color.FromArgb(24, 58, 46);

        public static Font Normal = new Font("Segoe UI", 9.5f);
        public static Font Small = new Font("Segoe UI", 8.5f);
        public static Font Bold = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        public static Font Title = new Font("Segoe UI", 17f, FontStyle.Bold);
        public static Font Section = new Font("Segoe UI", 11f, FontStyle.Bold);

        public static int Px(int v) { return (int)Math.Round(v * Scale); }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            float d = Math.Max(1, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Fill(Graphics g, Color c, RectangleF r, float radius)
        {
            using (GraphicsPath p = Round(r, radius))
            using (var b = new SolidBrush(c)) g.FillPath(b, p);
        }

        /// <summary>Фирменная заливка: от розового к оранжевому.</summary>
        public static void Gradient(Graphics g, RectangleF r, float radius)
        {
            if (r.Width < 1 || r.Height < 1) return;
            using (GraphicsPath p = Round(r, radius))
            using (var b = new LinearGradientBrush(RectangleF.Inflate(r, 1, 1), Accent, Accent2, LinearGradientMode.Horizontal)) g.FillPath(b, p);
        }

        public static void Outline(Graphics g, Color c, RectangleF r, float radius, float width)
        {
            using (GraphicsPath p = Round(r, radius))
            using (var pen = new Pen(c, width)) g.DrawPath(pen, p);
        }

        public static void Write(Graphics g, string text, Font f, Color c, Rectangle r, TextFormatFlags flags)
        {
            TextRenderer.DrawText(g, text, f, r, c, flags | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>Базовый самодельный элемент: без мерцания, с наведением и клавиатурой.</summary>
    public class Painted : Control
    {
        protected bool Hover;

        public Painted()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Font = Theme.Normal;
            ForeColor = Theme.Text;
        }

        protected override void OnMouseEnter(EventArgs e) { Hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { Hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected Graphics Prepare(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);   // берётся у родителя, если не задан свой
            g.SmoothingMode = SmoothingMode.AntiAlias;
            return g;
        }
    }

    public class FlatButton : Painted
    {
        public bool Primary;

        public FlatButton(string text, int width)
        {
            Text = text;
            Size = new Size(Theme.Px(width), Theme.Px(34));
            Cursor = Cursors.Hand;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = Prepare(e);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            float radius = Theme.Px(Primary ? 14 : 9);
            if (Primary && Enabled)
            {
                Theme.Gradient(g, r, radius);
                if (Hover || Focused) Theme.Fill(g, Color.FromArgb(34, 255, 255, 255), r, radius);
            }
            else
            {
                Theme.Fill(g, !Enabled ? BackColor : Hover ? Theme.CardHover : Theme.Card, r, radius);
                Theme.Outline(g, !Enabled ? Theme.Line : Focused ? Theme.Accent : Theme.Border, r, radius, 1);
            }
            Theme.Write(g, Text, Primary ? Theme.Section : Theme.Normal, Enabled ? Theme.Text : Theme.Muted, ClientRectangle,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) OnClick(EventArgs.Empty);
            base.OnKeyDown(e);
        }
    }

    public class NavButton : Painted
    {
        public string Icon = "";
        public bool Active;
        public string Sub = "";

        public NavButton() { Height = Theme.Px(54); Cursor = Cursors.Hand; }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = Prepare(e);
            var r = new RectangleF(Theme.Px(10), Theme.Px(2), Width - Theme.Px(20), Height - Theme.Px(4));
            if (Active) Theme.Fill(g, Theme.AccentSoft, r, Theme.Px(12));
            else if (Hover) Theme.Fill(g, Theme.Surface, r, Theme.Px(12));
            if (Focused && !Active) Theme.Outline(g, Theme.Border, r, Theme.Px(12), 1);
            int d = Theme.Px(22);
            Icons.Draw(g, Icon, new RectangleF(Theme.Px(24), (Height - d) / 2f, d, d), Active ? Theme.Accent : Hover ? Theme.Text : Theme.Muted);
            int x = Theme.Px(58);
            Theme.Write(g, Text, Theme.Bold, Theme.Text, new Rectangle(x, Theme.Px(8), Width - x - Theme.Px(12), Theme.Px(20)), TextFormatFlags.EndEllipsis);
            Theme.Write(g, Sub, Theme.Small, Theme.Muted, new Rectangle(x, Theme.Px(28), Width - x - Theme.Px(12), Theme.Px(18)), TextFormatFlags.EndEllipsis);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) OnClick(EventArgs.Empty);
            base.OnKeyDown(e);
        }
    }

    public class Toggle : Painted
    {
        bool _checked;
        public string Hint = "";
        public event EventHandler CheckedChanged;

        public bool Checked
        {
            get { return _checked; }
            set { if (_checked == value) return; _checked = value; Invalidate(); if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty); }
        }

        public Toggle(string text, string hint)
        {
            Text = text;
            Hint = hint ?? "";
            Height = Theme.Px(Hint.Length > 0 ? 48 : 34);
            Cursor = Cursors.Hand;
        }

        protected override void OnClick(EventArgs e) { Focus(); Checked = !Checked; base.OnClick(e); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space) Checked = !Checked;
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = Prepare(e);
            var track = new RectangleF(Width - Theme.Px(44), (Height - Theme.Px(24)) / 2f, Theme.Px(42), Theme.Px(23));
            if (_checked && Enabled) Theme.Gradient(g, track, track.Height / 2);
            else Theme.Fill(g, _checked ? Theme.AccentSoft : Theme.Card, track, track.Height / 2);
            if (!_checked || Focused || Hover) Theme.Outline(g, Focused || Hover ? Theme.Muted : Theme.Border, track, track.Height / 2, 1);
            float d = track.Height - Theme.Px(6);
            float x = _checked ? track.Right - d - Theme.Px(3) : track.X + Theme.Px(3);
            using (var b = new SolidBrush(_checked ? Color.White : Theme.Muted)) g.FillEllipse(b, x, track.Y + Theme.Px(3), d, d);
            int w = Width - Theme.Px(58);
            Theme.Write(g, Text, Theme.Normal, Enabled ? Theme.Text : Theme.Muted, new Rectangle(0, Theme.Px(6), w, Theme.Px(21)),
                        TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            if (Hint.Length > 0)
                Theme.Write(g, Hint, Theme.Small, Theme.Muted, new Rectangle(0, Theme.Px(27), w, Theme.Px(18)), TextFormatFlags.EndEllipsis);
        }
    }

    public class Slider : Painted
    {
        public double Min, Max, Step = 1;
        public Func<double, string> Format;
        public string Hint = "";
        public event EventHandler ValueChanged;
        double _value;
        bool _drag;

        public Slider(string text, double min, double max, double step, Func<double, string> format, string hint)
        {
            Text = text; Min = min; Max = max; Step = step; Format = format; Hint = hint ?? "";
            Height = Theme.Px(Hint.Length > 0 ? 68 : 50);
            Cursor = Cursors.Hand;
        }

        public double Value
        {
            get { return _value; }
            set
            {
                double v = Math.Max(Min, Math.Min(Max, Math.Round((value - Min) / Step) * Step + Min));
                v = Math.Round(v, 3);
                if (Math.Abs(v - _value) < 1e-9) return;
                _value = v;
                Invalidate();
                if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
            }
        }

        int Pad { get { return Theme.Px(9); } }

        void FromMouse(int x) { Value = Min + (Max - Min) * Math.Max(0, Math.Min(1, (double)(x - Pad) / Math.Max(1, Width - Pad * 2))); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            // Тянуть можно только за полосу - случайный клик по названию значение не меняет.
            if (e.Button == MouseButtons.Left && e.Y > Theme.Px(20) && e.Y < Theme.Px(48)) { Focus(); _drag = true; FromMouse(e.X); }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e) { if (_drag) FromMouse(e.X); base.OnMouseMove(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _drag = false; base.OnMouseUp(e); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left) Value -= Step;
            if (e.KeyCode == Keys.Right) Value += Step;
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = Prepare(e);
            Theme.Write(g, Text, Theme.Normal, Enabled ? Theme.Text : Theme.Muted, new Rectangle(0, 0, Width - Theme.Px(110), Theme.Px(20)), TextFormatFlags.EndEllipsis);
            string v = Format != null ? Format(_value) : _value.ToString("0.##");
            Theme.Write(g, v, Theme.Bold, Theme.Text, new Rectangle(Width - Theme.Px(150), 0, Theme.Px(150), Theme.Px(20)), TextFormatFlags.Right);
            float y = Theme.Px(33), w = Width - Pad * 2;
            float k = (float)((_value - Min) / Math.Max(1e-9, Max - Min));
            Theme.Fill(g, Theme.Card, new RectangleF(Pad, y - Theme.Px(3), w, Theme.Px(6)), Theme.Px(3));
            if (k > 0.001f) Theme.Gradient(g, new RectangleF(Pad, y - Theme.Px(3), Math.Max(Theme.Px(6), w * k), Theme.Px(6)), Theme.Px(3));
            float d = Theme.Px(Hover || Focused || _drag ? 18 : 15);
            using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, Pad + w * k - d / 2, y - d / 2, d, d);
            if (Hint.Length > 0)
                Theme.Write(g, Hint, Theme.Small, Theme.Muted, new Rectangle(0, Theme.Px(46), Width, Theme.Px(20)), TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>Переключатель из нескольких кнопок в ряд.</summary>
    public class Segments : Painted
    {
        readonly string[] _labels;
        int _index;
        int _over = -1;
        public event EventHandler IndexChanged;

        public Segments(string title, string[] labels)
        {
            Text = title ?? "";
            _labels = labels;
            Height = Theme.Px(Text.Length > 0 ? 60 : 38);
            Cursor = Cursors.Hand;
        }

        public int Index
        {
            get { return _index; }
            set
            {
                int v = Math.Max(0, Math.Min(_labels.Length - 1, value));
                if (v == _index) return;
                _index = v; Invalidate();
                if (IndexChanged != null) IndexChanged(this, EventArgs.Empty);
            }
        }

        int Top0 { get { return Theme.Px(Text.Length > 0 ? 23 : 1); } }
        int At(int x) { return Math.Max(0, Math.Min(_labels.Length - 1, x * _labels.Length / Math.Max(1, Width))); }
        protected override void OnMouseMove(MouseEventArgs e) { int i = At(e.X); if (i != _over) { _over = i; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Y >= Top0) { Focus(); Index = At(e.X); } base.OnMouseDown(e); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left) Index--;
            if (e.KeyCode == Keys.Right) Index++;
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = Prepare(e);
            if (Text.Length > 0) Theme.Write(g, Text, Theme.Normal, Theme.Text, new Rectangle(0, 0, Width, Theme.Px(20)), TextFormatFlags.EndEllipsis);
            var all = new RectangleF(0.5f, Top0, Width - 1.5f, Theme.Px(34));
            Theme.Fill(g, Theme.Card, all, Theme.Px(8));
            Theme.Outline(g, Focused ? Theme.Muted : Theme.Border, all, Theme.Px(8), 1);
            float w = all.Width / _labels.Length;
            for (int i = 0; i < _labels.Length; i++)
            {
                var r = new RectangleF(all.X + i * w + 2, all.Y + 2, w - 4, all.Height - 4);
                if (i == _index) Theme.Fill(g, Theme.Accent, r, Theme.Px(7));
                else if (Hover && i == _over) Theme.Fill(g, Theme.CardHover, r, Theme.Px(7));
                Theme.Write(g, _labels[i], i == _index ? Theme.Bold : Theme.Normal, Theme.Text, Rectangle.Round(r),
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }
        }
    }

    /// <summary>Три большие карточки выбора режима с мини-схемой кадра.</summary>
    public class ModeCards : Painted
    {
        static readonly string[] Keys_ = { "classic", "split", "facecam" };
        static readonly string[] Names = { "Классика", "Как в ленте", "Стрим" };
        static readonly string[] Subs = { "название + PART", "видео + залипалка", "вебка + игра" };
        string _value = "classic";
        int _over = -1;
        public event EventHandler ValueChanged;

        public ModeCards() { Height = Theme.Px(214); Cursor = Cursors.Hand; }

        public string Value
        {
            get { return _value; }
            set { if (_value == value) return; _value = value; Invalidate(); if (ValueChanged != null) ValueChanged(this, EventArgs.Empty); }
        }

        int At(int x) { return Math.Max(0, Math.Min(2, x * 3 / Math.Max(1, Width))); }
        protected override void OnMouseMove(MouseEventArgs e) { int i = At(e.X); if (i != _over) { _over = i; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseDown(MouseEventArgs e) { Focus(); Value = Keys_[At(e.X)]; base.OnMouseDown(e); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            int i = Array.IndexOf(Keys_, _value);
            if (e.KeyCode == Keys.Left) Value = Keys_[Math.Max(0, i - 1)];
            if (e.KeyCode == Keys.Right) Value = Keys_[Math.Min(2, i + 1)];
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = Prepare(e);
            float gap = Theme.Px(10), w = (Width - gap * 2) / 3f;
            for (int i = 0; i < 3; i++)
            {
                bool on = Keys_[i] == _value;
                var r = new RectangleF(i * (w + gap) + 1, 1, w - 2, Height - 3);
                Theme.Fill(g, on ? Theme.AccentSoft : (Hover && _over == i ? Theme.CardHover : Theme.Card), r, Theme.Px(12));
                Theme.Outline(g, on ? Theme.Accent : Theme.Border, r, Theme.Px(12), on ? 2 : 1);
                float ph = Theme.Px(140), pw = ph * 9 / 16;
                var p = new RectangleF(r.X + (r.Width - pw) / 2, r.Y + Theme.Px(12), pw, ph);
                Theme.Fill(g, Color.Black, p, Theme.Px(6));
                Color video = Color.FromArgb(84, 132, 255), fun = Color.FromArgb(80, 220, 140), text = Color.White;
                if (i == 0)
                {
                    Box(g, video, p, 0.04f, 0.34f, 0.92f, 0.32f);
                    Box(g, text, p, 0.15f, 0.17f, 0.7f, 0.035f);
                    Box(g, text, p, 0.25f, 0.23f, 0.5f, 0.035f);
                    Box(g, Color.FromArgb(255, 230, 0), p, 0.3f, 0.74f, 0.4f, 0.055f);
                }
                else if (i == 1)
                {
                    Box(g, video, p, 0.04f, 0.02f, 0.92f, 0.5f);
                    Box(g, text, p, 0.15f, 0.1f, 0.7f, 0.035f);
                    Box(g, text, p, 0.22f, 0.16f, 0.56f, 0.035f);
                    using (var pen = new Pen(fun, Theme.Px(2)))
                    {
                        float c = p.Width * 0.34f, cx = p.X + p.Width / 2, cy = p.Y + p.Height * 0.76f;
                        g.DrawArc(pen, cx - c, cy - c, c * 2, c * 2, 30, 300);
                        using (var b = new SolidBrush(fun)) g.FillEllipse(b, cx - c * 0.2f, cy + c * 0.2f, c * 0.35f, c * 0.35f);
                    }
                }
                else
                {
                    Box(g, Color.FromArgb(255, 160, 60), p, 0.04f, 0.02f, 0.92f, 0.34f);
                    Box(g, video, p, 0.04f, 0.39f, 0.92f, 0.59f);
                    Box(g, text, p, 0.2f, 0.355f, 0.6f, 0.045f);
                }
                Theme.Write(g, Names[i], Theme.Bold, Theme.Text, new Rectangle((int)r.X, (int)p.Bottom + Theme.Px(6), (int)r.Width, Theme.Px(20)),
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis);
                Theme.Write(g, Subs[i], Theme.Small, Theme.Muted, new Rectangle((int)r.X, (int)p.Bottom + Theme.Px(26), (int)r.Width, Theme.Px(18)),
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis);
            }
        }

        static void Box(Graphics g, Color c, RectangleF p, float x, float y, float w, float h)
        {
            Theme.Fill(g, c, new RectangleF(p.X + p.Width * x, p.Y + p.Height * y, p.Width * w, p.Height * h), Theme.Px(2));
        }
    }

    public class ProgressLine : Painted
    {
        double _value;
        public double Value { get { return _value; } set { _value = Math.Max(0, Math.Min(1, value)); Invalidate(); } }
        public ProgressLine() { Height = Theme.Px(10); TabStop = false; }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = Prepare(e);
            var r = new RectangleF(0, 0, Width - 1, Height - 1);
            Theme.Fill(g, Theme.Card, r, Height / 2f);
            if (_value > 0.001) Theme.Gradient(g, new RectangleF(0, 0, Math.Max(Height, r.Width * (float)_value), r.Height), Height / 2f);
        }
    }

    /// <summary>Картинка предпросмотра в "телефоне".</summary>
    public class PhoneView : Painted
    {
        Image _image;
        public string Message = "Выбери папку с видео -\nздесь появится предпросмотр";
        public bool Busy;
        public bool SafeZones;   // показать, где в TikTok лежат кнопки и описание

        public PhoneView() { TabStop = false; }

        public void SetImage(Image img)
        {
            if (_image != null) _image.Dispose();
            _image = img;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = Prepare(e);
            float h = Height - 2, w = h * 9 / 16;
            if (w > Width - 2) { w = Width - 2; h = w * 16 / 9; }
            var r = new RectangleF((Width - w) / 2, (Height - h) / 2, w, h);
            Theme.Fill(g, Color.Black, r, Theme.Px(22));
            if (_image != null)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                var screen = new RectangleF(r.X + Theme.Px(5), r.Y + Theme.Px(5), r.Width - Theme.Px(10), r.Height - Theme.Px(10));
                using (GraphicsPath p = Theme.Round(screen, Theme.Px(17)))
                {
                    GraphicsState state = g.Save();
                    g.SetClip(p, CombineMode.Intersect);
                    g.DrawImage(_image, screen);
                    if (SafeZones) Zones(g, screen);
                    g.Restore(state);
                }
            }
            Theme.Outline(g, Theme.Border, r, Theme.Px(22), Theme.Px(2));
            string note = Busy ? "Обновляю..." : (_image == null ? Message : "");
            if (note.Length > 0)
            {
                Rectangle box = Rectangle.Round(new RectangleF(r.X + Theme.Px(10), r.Y + r.Height / 2 - Theme.Px(45), r.Width - Theme.Px(20), Theme.Px(90)));
                Theme.Fill(g, Color.FromArgb(215, 22, 25, 32), box, Theme.Px(10));
                Theme.Write(g, note, Theme.Normal, Theme.Text, box,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            }
        }

        /// <summary>Примерные места кнопок и описания: важный текст туда лучше не ставить.</summary>
        static void Zones(Graphics g, RectangleF s)
        {
            Color shade = Color.FromArgb(120, 0, 0, 0), ink = Color.FromArgb(225, 255, 255, 255);
            Theme.Fill(g, shade, new RectangleF(s.X, s.Y + s.Height * 0.82f, s.Width, s.Height * 0.18f), 1);
            Theme.Fill(g, ink, new RectangleF(s.X + s.Width * 0.05f, s.Y + s.Height * 0.85f, s.Width * 0.3f, s.Height * 0.014f), 3);
            Theme.Fill(g, ink, new RectangleF(s.X + s.Width * 0.05f, s.Y + s.Height * 0.885f, s.Width * 0.62f, s.Height * 0.012f), 3);
            Theme.Fill(g, ink, new RectangleF(s.X + s.Width * 0.05f, s.Y + s.Height * 0.912f, s.Width * 0.45f, s.Height * 0.012f), 3);
            float d = s.Width * 0.12f;
            for (int i = 0; i < 5; i++)
            {
                var c = new RectangleF(s.Right - d * 1.25f, s.Y + s.Height * (0.44f + i * 0.085f), d, d);
                using (var b = new SolidBrush(shade)) g.FillEllipse(b, c);
                using (var pen = new Pen(ink, Theme.Px(2))) g.DrawEllipse(pen, RectangleF.Inflate(c, -d * 0.18f, -d * 0.18f).X, c.Y + d * 0.18f, d * 0.64f, d * 0.64f);
            }
        }
    }
}
