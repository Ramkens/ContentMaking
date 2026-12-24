using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ContentMaker.Ui
{
    /// <summary>Векторные значки меню: рисуются кодом, поэтому чёткие при любом масштабе.</summary>
    public static class Icons
    {
        public static void Draw(Graphics g, string name, RectangleF r, Color color)
        {
            float x = r.X, y = r.Y, u = r.Width / 24f;
            using (var pen = new Pen(color, 1.9f * u))
            using (var fill = new SolidBrush(color))
            {
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
                Action<float[]> line = delegate(float[] p)
                {
                    var pts = new PointF[p.Length / 2];
                    for (int i = 0; i < pts.Length; i++) pts[i] = new PointF(x + p[i * 2] * u, y + p[i * 2 + 1] * u);
                    g.DrawLines(pen, pts);
                };
                Action<float, float, float, float, float> box = delegate(float bx, float by, float bw, float bh, float rad)
                {
                    using (GraphicsPath p = Theme.Round(new RectangleF(x + bx * u, y + by * u, bw * u, bh * u), rad * u)) g.DrawPath(pen, p);
                };
                switch (name)
                {
                    case "home":
                        line(new[] { 3f, 11f, 12f, 3.5f, 21f, 11f });
                        line(new[] { 5.5f, 9.5f, 5.5f, 20f, 18.5f, 20f, 18.5f, 9.5f });
                        line(new[] { 10f, 20f, 10f, 14f, 14f, 14f, 14f, 20f });
                        break;
                    case "style":
                        box(6, 2.5f, 12, 19, 3);
                        line(new[] { 9f, 7f, 15f, 7f });
                        box(8.7f, 10f, 6.6f, 5.5f, 1);
                        break;
                    case "cut":
                        g.DrawEllipse(pen, x + 3 * u, y + 3.5f * u, 5.5f * u, 5.5f * u);
                        g.DrawEllipse(pen, x + 3 * u, y + 15 * u, 5.5f * u, 5.5f * u);
                        line(new[] { 8f, 8f, 20.5f, 18.5f });
                        line(new[] { 8f, 16f, 20.5f, 5.5f });
                        break;
                    case "banner":
                        box(3, 4.5f, 18, 15, 2.5f);
                        line(new[] { 3.5f, 16.5f, 9f, 11.5f, 13f, 15.5f, 16f, 13f, 20.5f, 17f });
                        g.FillEllipse(fill, x + 14.5f * u, y + 7.5f * u, 3 * u, 3 * u);
                        break;
                    case "auto":
                        line(new[] { 13.5f, 2.5f, 5f, 13.5f, 11.5f, 13.5f, 10.5f, 21.5f, 19f, 10.5f, 12.5f, 10.5f, 13.5f, 2.5f });
                        break;
                    case "plan":
                        box(3.5f, 5, 17, 15.5f, 2.5f);
                        line(new[] { 3.5f, 10f, 20.5f, 10f });
                        line(new[] { 8f, 2.8f, 8f, 6.5f });
                        line(new[] { 16f, 2.8f, 16f, 6.5f });
                        line(new[] { 8.5f, 15f, 11f, 17.3f, 15.5f, 13f });
                        break;
                    case "export":
                        line(new[] { 12f, 3.5f, 12f, 15f });
                        line(new[] { 7.5f, 10.5f, 12f, 15f, 16.5f, 10.5f });
                        line(new[] { 4f, 15.5f, 4f, 20.5f, 20f, 20.5f, 20f, 15.5f });
                        break;
                    case "check":
                        line(new[] { 5f, 12.5f, 10f, 17.5f, 19.5f, 7f });
                        break;
                }
            }
        }
    }

    /// <summary>Логотип: градиентный квадрат с треугольником, название и подзаголовок.</summary>
    public class Logo : Painted
    {
        public Logo() { TabStop = false; }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = Prepare(e);
            var r = new RectangleF(0, Theme.Px(4), Theme.Px(38), Theme.Px(38));
            Theme.Gradient(g, r, Theme.Px(11));
            float cx = r.X + r.Width * 0.53f, cy = r.Y + r.Height / 2, s = r.Width * 0.2f;
            using (var b = new SolidBrush(Color.White))
                g.FillPolygon(b, new[] { new PointF(cx - s, cy - s * 1.25f), new PointF(cx + s * 1.2f, cy), new PointF(cx - s, cy + s * 1.25f) });
            int x = Theme.Px(48);
            Theme.Write(g, "ContentMaker", Theme.Section, Theme.Text, new Rectangle(x, Theme.Px(3), Width - x, Theme.Px(22)), TextFormatFlags.EndEllipsis);
            Theme.Write(g, "студия коротких видео", Theme.Small, Theme.Muted, new Rectangle(x, Theme.Px(24), Width - x, Theme.Px(18)), TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>Шаги на главном экране: сразу видно, что уже сделано и куда нажать дальше.</summary>
    public class StepTiles : Painted
    {
        public readonly string[] Titles = { "Видео", "Папка результата", "Стиль" };
        public readonly string[] Subs = { "", "", "" };
        public readonly bool[] Done = new bool[3];
        public event Action<int> Picked;
        int _over = -1;

        public StepTiles() { Height = Theme.Px(78); Cursor = Cursors.Hand; TabStop = false; }

        int At(int x) { return Math.Max(0, Math.Min(2, x * 3 / Math.Max(1, Width))); }
        protected override void OnMouseMove(MouseEventArgs e) { int i = At(e.X); if (i != _over) { _over = i; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseClick(MouseEventArgs e) { if (Picked != null) Picked(At(e.X)); base.OnMouseClick(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = Prepare(e);
            float gap = Theme.Px(12), w = (Width - gap * 2) / 3f;
            for (int i = 0; i < 3; i++)
            {
                var r = new RectangleF(i * (w + gap) + 1, 1, w - 2, Height - 3);
                Theme.Fill(g, Hover && _over == i ? Theme.CardHover : Theme.Surface, r, Theme.Px(14));
                Theme.Outline(g, Done[i] ? Theme.Border : Theme.Accent, r, Theme.Px(14), 1.4f);
                int d = Theme.Px(32);
                var c = new RectangleF(r.X + Theme.Px(14), r.Y + (r.Height - d) / 2, d, d);
                using (var b = new SolidBrush(Done[i] ? Theme.GoodSoft : Theme.AccentSoft)) g.FillEllipse(b, c);
                if (Done[i]) Icons.Draw(g, "check", RectangleF.Inflate(c, -d * 0.24f, -d * 0.24f), Theme.Good);
                else Theme.Write(g, (i + 1).ToString(), Theme.Bold, Theme.Accent, Rectangle.Round(c), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                int x = (int)c.Right + Theme.Px(12), tw = (int)r.Right - x - Theme.Px(8);
                Theme.Write(g, Titles[i], Theme.Bold, Theme.Text, new Rectangle(x, Theme.Px(19), tw, Theme.Px(20)), TextFormatFlags.EndEllipsis);
                Theme.Write(g, Subs[i], Theme.Small, Done[i] ? Theme.Muted : Theme.Accent, new Rectangle(x, Theme.Px(39), tw, Theme.Px(18)), TextFormatFlags.EndEllipsis);
            }
        }
    }

    public class RowItem
    {
        public string Title = "", Sub = "", Badge = "";
        public bool Good;          // зелёная метка вместо серой
        public Image Thumb;        // картинкой владеет тот, кто её создал
        public object Tag;
    }

    /// <summary>Список карточек с миниатюрами: очередь видео и план публикаций.</summary>
    public class RowList : Painted
    {
        readonly List<RowItem> _items = new List<RowItem>();
        readonly int _maxRows;
        int _selected = -1, _top, _over = -1;
        public string EmptyTitle = "", EmptySub = "";
        public event EventHandler SelectedChanged;
        public event EventHandler EmptyClick;

        public RowList(int maxRows) { _maxRows = maxRows; Height = Row * 2; Cursor = Cursors.Hand; }

        static int Row { get { return Theme.Px(66); } }
        int Fit { get { return Math.Max(1, Height / Row); } }
        public IList<RowItem> Items { get { return _items; } }
        public RowItem Selected { get { return _selected >= 0 && _selected < _items.Count ? _items[_selected] : null; } }

        /// <summary>Заменяет строки, сохраняя выделение по Tag. Возвращает true, если высота изменилась.</summary>
        public bool SetItems(IEnumerable<RowItem> items, object selectTag)
        {
            _items.Clear();
            _items.AddRange(items);
            _selected = _items.FindIndex(delegate(RowItem i) { return Equals(i.Tag, selectTag); });
            if (_selected < 0 && _items.Count > 0) _selected = 0;
            int old = Height;
            Height = Row * Math.Max(2, Math.Min(_maxRows, _items.Count));
            Show(_selected);
            Invalidate();
            return old != Height;
        }

        void Show(int index)
        {
            if (index >= 0 && index < _top) _top = index;
            if (index >= _top + Fit) _top = index - Fit + 1;
            _top = Math.Max(0, Math.Min(_top, _items.Count - Fit));
        }

        void Select(int index)
        {
            if (index < 0 || index >= _items.Count || index == _selected) return;
            _selected = index;
            Show(index);
            Invalidate();
            if (SelectedChanged != null) SelectedChanged(this, EventArgs.Empty);
        }

        protected override void OnMouseMove(MouseEventArgs e) { int i = _top + e.Y / Row; if (i != _over) { _over = i; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { _over = -1; base.OnMouseLeave(e); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            if (_items.Count == 0) { if (EmptyClick != null) EmptyClick(this, EventArgs.Empty); }
            else Select(_top + e.Y / Row);
            base.OnMouseDown(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            int top = Math.Max(0, Math.Min(_items.Count - Fit, _top - Math.Sign(e.Delta)));
            if (top != _top)
            {
                _top = top;
                Invalidate();
                var h = e as HandledMouseEventArgs;
                if (h != null) h.Handled = true;
            }
            else base.OnMouseWheel(e);   // список кончился - дальше крутится страница
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Up) Select(_selected - 1);
            if (e.KeyCode == Keys.Down) Select(_selected + 1);
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = Prepare(e);
            if (_items.Count == 0)
            {
                var z = new RectangleF(1, 1, Width - 3, Height - 3);
                if (Hover) Theme.Fill(g, Theme.Card, z, Theme.Px(12));
                using (GraphicsPath p = Theme.Round(z, Theme.Px(12)))
                using (var pen = new Pen(Hover ? Theme.Accent : Theme.Border, 1.5f) { DashStyle = DashStyle.Dash }) g.DrawPath(pen, p);
                const TextFormatFlags mid = TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis;
                Theme.Write(g, EmptyTitle, Theme.Bold, Theme.Text, new Rectangle(Theme.Px(10), Height / 2 - Theme.Px(22), Width - Theme.Px(20), Theme.Px(22)), mid);
                Theme.Write(g, EmptySub, Theme.Small, Theme.Muted, new Rectangle(Theme.Px(10), Height / 2 + Theme.Px(2), Width - Theme.Px(20), Theme.Px(20)), mid);
                return;
            }
            bool scroll = _items.Count > Fit;
            int right = Width - (scroll ? Theme.Px(12) : 0);
            for (int i = _top; i < Math.Min(_items.Count, _top + Fit + 1); i++)
            {
                RowItem item = _items[i];
                var r = new RectangleF(1, (i - _top) * Row + 1, right - 3, Row - Theme.Px(8));
                Theme.Fill(g, i == _selected ? Theme.AccentSoft : (Hover && i == _over ? Theme.CardHover : Theme.Card), r, Theme.Px(12));
                if (i == _selected) Theme.Outline(g, Theme.Accent, r, Theme.Px(12), 1.4f);
                float th = r.Height - Theme.Px(12), tw = th * 16 / 9;
                var t = new RectangleF(r.X + Theme.Px(6), r.Y + Theme.Px(6), tw, th);
                Theme.Fill(g, Theme.Back, t, Theme.Px(7));
                if (item.Thumb != null)
                {
                    using (GraphicsPath p = Theme.Round(t, Theme.Px(7)))
                    {
                        GraphicsState state = g.Save();
                        g.SetClip(p, CombineMode.Intersect);
                        float k = Math.Max(t.Width / item.Thumb.Width, t.Height / item.Thumb.Height), iw = item.Thumb.Width * k, ih = item.Thumb.Height * k;
                        g.DrawImage(item.Thumb, t.X + (t.Width - iw) / 2, t.Y + (t.Height - ih) / 2, iw, ih);
                        g.Restore(state);
                    }
                }
                int badge = 0;
                if (item.Badge.Length > 0)
                {
                    badge = TextRenderer.MeasureText(item.Badge, Theme.Small).Width + Theme.Px(16);
                    var b = new RectangleF(r.Right - badge - Theme.Px(12), r.Y + (r.Height - Theme.Px(24)) / 2, badge, Theme.Px(24));
                    Theme.Fill(g, item.Good ? Theme.GoodSoft : Theme.Border, b, b.Height / 2);
                    Theme.Write(g, item.Badge, Theme.Small, item.Good ? Theme.Good : Theme.Text, Rectangle.Round(b),
                                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    badge += Theme.Px(20);
                }
                int x = (int)t.Right + Theme.Px(12), w = (int)r.Right - x - badge - Theme.Px(8);
                Theme.Write(g, item.Title, Theme.Bold, Theme.Text, new Rectangle(x, (int)r.Y + Theme.Px(9), w, Theme.Px(20)), TextFormatFlags.EndEllipsis);
                Theme.Write(g, item.Sub, Theme.Small, Theme.Muted, new Rectangle(x, (int)r.Y + Theme.Px(30), w, Theme.Px(18)), TextFormatFlags.EndEllipsis);
            }
            if (scroll)
            {
                float h = Height * (float)Fit / _items.Count, y = (Height - h) * _top / Math.Max(1, _items.Count - Fit);
                Theme.Fill(g, Theme.Border, new RectangleF(Width - Theme.Px(6), y, Theme.Px(5), h), Theme.Px(3));
            }
        }
    }

    /// <summary>Полоса исходного видео с будущими разрезами.</summary>
    public class CutBar : Painted
    {
        public double Duration;
        public List<Segment> Parts = new List<Segment>();
        public string Note = "";

        public CutBar() { Height = Theme.Px(74); TabStop = false; }

        static string Clock(double sec)
        {
            TimeSpan t = TimeSpan.FromSeconds(Math.Round(sec));
            return t.TotalHours >= 1 ? (int)t.TotalHours + t.ToString(@"\:mm\:ss") : t.ToString(@"m\:ss");
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = Prepare(e);
            Theme.Write(g, Note, Theme.Bold, Theme.Text, new Rectangle(0, 0, Width, Theme.Px(20)), TextFormatFlags.EndEllipsis);
            float y = Theme.Px(26), h = Theme.Px(26), w = Width - 1;
            Theme.Fill(g, Theme.Card, new RectangleF(0, y, w, h), Theme.Px(6));
            if (Duration <= 0) return;
            for (int i = 0; i < Parts.Count; i++)
            {
                float x = (float)(Parts[i].Start / Duration) * w, pw = (float)(Parts[i].Length / Duration) * w;
                float gap = pw > 6 ? 2 : 0;
                Theme.Fill(g, i % 2 == 0 ? Theme.Accent : Theme.Accent2, new RectangleF(x, y, Math.Max(1, pw - gap), h), Theme.Px(5));
                if (pw > Theme.Px(24))
                    Theme.Write(g, (i + 1).ToString(), Theme.Bold, Color.White, new Rectangle((int)x, (int)y, (int)pw, (int)h),
                                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            Theme.Write(g, "0:00", Theme.Small, Theme.Muted, new Rectangle(0, Theme.Px(55), Theme.Px(80), Theme.Px(18)), TextFormatFlags.Left);
            Theme.Write(g, Clock(Duration), Theme.Small, Theme.Muted, new Rectangle(Width - Theme.Px(100), Theme.Px(55), Theme.Px(100), Theme.Px(18)), TextFormatFlags.Right);
        }
    }

    /// <summary>Тонкая тёмная полоса прокрутки вместо системной.</summary>
    public class ThinBar : Painted
    {
        public int Content, View, Offset;
        public event Action<int> Moved;
        int _grab = -1;

        public ThinBar() { TabStop = false; SetStyle(ControlStyles.Selectable, false); }

        float Thumb { get { return Math.Max(Theme.Px(36), Height * (float)View / Math.Max(1, Content)); } }
        float Pos { get { return (Height - Thumb) * Offset / Math.Max(1, Content - View); } }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            _grab = e.Y >= Pos && e.Y <= Pos + Thumb ? (int)(e.Y - Pos) : (int)(Thumb / 2);
            Drag(e.Y);
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e) { if (_grab >= 0) Drag(e.Y); base.OnMouseMove(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _grab = -1; Invalidate(); base.OnMouseUp(e); }
        void Drag(int y) { if (Moved != null) Moved((int)((y - _grab) / Math.Max(1, Height - Thumb) * (Content - View))); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = Prepare(e);
            Theme.Fill(g, Hover || _grab >= 0 ? Theme.Muted : Theme.Border, new RectangleF(1, Pos, Width - 3, Thumb - 1), Width / 2f);
        }
    }

    /// <summary>
    /// Страница настроек: строки идут сверху вниз, разделы лежат на карточках,
    /// часть строк можно скрывать по условию. Прокрутка своя, тёмная.
    /// </summary>
    public class Page : Panel
    {
        class Item { public Control Control; public Func<bool> When; public bool Head, Card; }
        readonly List<Item> _items = new List<Item>();
        readonly List<RectangleF> _cards = new List<RectangleF>();
        readonly ThinBar _bar = new ThinBar();
        public Func<bool> Condition;   // действует на всё, что добавляется дальше
        bool _layout, _card;
        int _offset, _content;

        public Page()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Back;
            Dock = DockStyle.Fill;
            _bar.Moved += delegate(int v) { ScrollTo(v); };
            Controls.Add(_bar);
        }

        public T Add<T>(T c) where T : Control { return Put(c, false); }

        /// <summary>Заголовок раздела: с него начинается новая карточка.</summary>
        public T AddHead<T>(T c) where T : Control { _card = true; return Put(c, true); }

        T Put<T>(T c, bool head) where T : Control
        {
            _items.Add(new Item { Control = c, When = Condition, Head = head, Card = _card });
            if (_card) c.BackColor = Theme.Surface;
            c.Enter += delegate { Reveal(c); };
            Controls.Add(c);
            return c;
        }

        public void ScrollTo(int offset)
        {
            int v = Math.Max(0, Math.Min(offset, _content - Height));
            if (v == _offset) return;
            _offset = v;
            Relayout();
        }

        /// <summary>Переход клавишей Tab не должен уводить за край экрана.</summary>
        void Reveal(Control c)
        {
            if (_layout || MouseButtons != MouseButtons.None) return;
            if (c.Top < 0) ScrollTo(_offset + c.Top - Theme.Px(20));
            else if (c.Bottom > Height && c.Height < Height) ScrollTo(_offset + c.Bottom - Height + Theme.Px(20));
        }

        public void Relayout()
        {
            if (_layout || Width < 10) return;
            _layout = true;
            SuspendLayout();
            Place();
            int max = Math.Max(0, _content - Height);
            if (_offset > max) { _offset = max; Place(); }
            _bar.Visible = _content > Height;
            _bar.Content = _content; _bar.View = Height; _bar.Offset = _offset;
            _bar.SetBounds(Width - Theme.Px(13), Theme.Px(6), Theme.Px(9), Math.Max(10, Height - Theme.Px(12)));
            _bar.BringToFront();
            _bar.Invalidate();
            ResumeLayout();
            Invalidate();
            _layout = false;
        }

        void Place()
        {
            int side = Theme.Px(24), pad = Theme.Px(20), gap = Theme.Px(8);
            int width = Math.Max(Theme.Px(240), Math.Min(Theme.Px(820), Width - side * 2));
            int y = Theme.Px(18) - _offset;
            float top = float.NaN;   // верх открытой карточки
            _cards.Clear();
            foreach (Item i in _items)
            {
                bool show = i.When == null || i.When();
                i.Control.Visible = show;
                if (!show) continue;
                if (i.Head)
                {
                    if (!float.IsNaN(top)) { _cards.Add(new RectangleF(side, top, width, y - top + Theme.Px(8))); y += Theme.Px(24); }
                    else y += Theme.Px(6);
                    top = y;
                    y += Theme.Px(14);
                }
                int inner = i.Card ? pad : 0;
                i.Control.SetBounds(side + inner, y, width - inner * 2, i.Control.Height);
                y += i.Control.Height + gap;
            }
            if (!float.IsNaN(top)) { _cards.Add(new RectangleF(side, top, width, y - top + Theme.Px(8))); y += Theme.Px(8); }
            _content = y + _offset + Theme.Px(18);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (RectangleF r in _cards)
            {
                if (r.Bottom < 0 || r.Top > Height) continue;
                Theme.Fill(e.Graphics, Theme.Surface, r, Theme.Px(16));
                Theme.Outline(e.Graphics, Theme.Line, r, Theme.Px(16), 1);
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            Wheel(e.Delta);
            var h = e as HandledMouseEventArgs;
            if (h != null) h.Handled = true;
        }

        public void Wheel(int delta) { ScrollTo(_offset - delta * Theme.Px(80) / 120); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Relayout(); }
    }
}
