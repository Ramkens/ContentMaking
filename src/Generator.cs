using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace ContentMaker
{
    /// <summary>
    /// Рисует "залипательные" ролики для удержания внимания. Всё считается на лету по случайному
    /// зерну: каждый ролик уникален и ни у кого не скопирован.
    /// </summary>
    public static class Generator
    {
        public static readonly string[] Styles = { "rings", "multiply", "grow", "lines", "plinko" };
        public static readonly string[] StyleNames = { "Шарик в кольцах", "Размножение шариков", "Растущий шар", "Паутина", "Плинко" };

        public static void Render(FFmpeg ff, string style, int width, int height, int fps, double seconds, int seed,
                                  string output, Action<double> onProgress)
        {
            width -= width % 2;
            height -= height % 2;
            int frames = Math.Max(1, (int)(seconds * fps));
            Scene scene = Create(style, width, height, new Random(seed));
            string temp = output + ".rendering.mp4";
            var args = new List<string> {
                "-hide_banner", "-y", "-v", "error", "-f", "rawvideo", "-pix_fmt", "bgr0", "-s", width + "x" + height,
                "-r", fps.ToString(), "-i", "pipe:0", "-an",
                "-vf", "scale=out_color_matrix=bt709:out_range=tv,format=yuv420p", "-c:v", "libx264", "-preset", "veryfast", "-crf", "18",
                "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709", "-movflags", "+faststart", temp };
            try
            {
                RunResult r = ff.Run(args, null, null, delegate(Stream input)
                {
                    using (var bmp = new Bitmap(width, height, PixelFormat.Format32bppRgb))
                    {
                        var bytes = new byte[width * height * 4];
                        for (int i = 0; i < frames; i++)
                        {
                            if (ff.Cancelled) throw new OperationCanceledException();
                            using (Graphics g = Graphics.FromImage(bmp))
                            {
                                g.SmoothingMode = SmoothingMode.AntiAlias;
                                g.Clear(Color.Black);
                                const int steps = 8;
                                for (int k = 0; k < steps; k++) scene.Step(1f / fps / steps);
                                scene.Draw(g);
                            }
                            BitmapData data = bmp.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                            try
                            {
                                for (int y = 0; y < height; y++)
                                    Marshal.Copy(new IntPtr(data.Scan0.ToInt64() + (long)y * data.Stride), bytes, y * width * 4, width * 4);
                            }
                            finally { bmp.UnlockBits(data); }
                            input.Write(bytes, 0, bytes.Length);
                            if (onProgress != null && i % 15 == 0) onProgress((double)i / frames);
                        }
                    }
                });
                if (r.ExitCode != 0 || !File.Exists(temp)) throw new Exception("не удалось создать ролик: " + r.Log);
                if (File.Exists(output)) File.Delete(output);
                File.Move(temp, output);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); }
                catch (Exception) { }
            }
        }

        static Scene Create(string style, int w, int h, Random r)
        {
            Scene s;
            if (style == "multiply") s = new MultiplyScene();
            else if (style == "grow") s = new GrowScene();
            else if (style == "lines") s = new LinesScene();
            else if (style == "plinko") s = new PlinkoScene();
            else s = new RingsScene();
            s.W = w; s.H = h; s.R = r;
            s.U = Math.Min(w, h);
            s.Start();
            return s;
        }

        // ---------------------------------------------------------------------

        class Ball
        {
            public float X, Y, Vx, Vy, Size;
            public float Hue;
            public Queue<PointF> Trail = new Queue<PointF>();
            float _trailTimer;

            public void Move(float dt, float gravity)
            {
                Vy += gravity * dt;
                X += Vx * dt;
                Y += Vy * dt;
                _trailTimer += dt;
                if (_trailTimer >= 0.012f)
                {
                    _trailTimer = 0;
                    Trail.Enqueue(new PointF(X, Y));
                    while (Trail.Count > 14) Trail.Dequeue();
                }
            }

            /// <summary>Отскок изнутри круга. Возвращает true, если было касание.</summary>
            public bool BounceInside(float cx, float cy, float radius, Random r, float minSpeed, float maxSpeed)
            {
                float dx = X - cx, dy = Y - cy;
                float d = (float)Math.Sqrt(dx * dx + dy * dy);
                if (d + Size < radius || d < 0.001f) return false;
                float nx = dx / d, ny = dy / d;
                X = cx + nx * (radius - Size);
                Y = cy + ny * (radius - Size);
                float vn = Vx * nx + Vy * ny;
                if (vn <= 0) return false;
                Vx -= 2 * vn * nx;
                Vy -= 2 * vn * ny;
                float jitter = (float)(r.NextDouble() - 0.5) * 0.16f;    // чтобы траектория не зацикливалась
                float cos = (float)Math.Cos(jitter), sin = (float)Math.Sin(jitter);
                float vx = Vx * cos - Vy * sin;
                Vy = Vx * sin + Vy * cos;
                Vx = vx;
                float speed = (float)Math.Sqrt(Vx * Vx + Vy * Vy);
                float target = Math.Max(minSpeed, Math.Min(maxSpeed, speed));
                if (speed > 0.001f) { Vx *= target / speed; Vy *= target / speed; }
                return true;
            }

            public void Draw(Graphics g, bool trail)
            {
                Color c = Hsv(Hue, 0.9f, 1f);
                if (trail)
                {
                    int i = 0, n = Trail.Count;
                    foreach (PointF p in Trail)
                    {
                        float k = (float)(++i) / (n + 1);
                        using (var b = new SolidBrush(Color.FromArgb((int)(110 * k), c))) Circle(g, b, p.X, p.Y, Size * k);
                    }
                }
                using (var glow = new SolidBrush(Color.FromArgb(60, c))) Circle(g, glow, X, Y, Size * 1.45f);
                using (var b = new SolidBrush(c)) Circle(g, b, X, Y, Size);
                using (var b = new SolidBrush(Color.FromArgb(170, Color.White))) Circle(g, b, X - Size * 0.3f, Y - Size * 0.3f, Size * 0.25f);
            }
        }

        abstract class Scene
        {
            public int W, H;
            public float U;
            public Random R;
            public abstract void Start();
            public abstract void Step(float dt);
            public abstract void Draw(Graphics g);
            protected float Rand(float a, float b) { return a + (float)R.NextDouble() * (b - a); }
            protected Ball NewBall(float x, float y, float size, float speed, float hue)
            {
                double a = R.NextDouble() * Math.PI * 2;
                return new Ball { X = x, Y = y, Size = size, Hue = hue, Vx = (float)Math.Cos(a) * speed, Vy = (float)Math.Sin(a) * speed };
            }
        }

        static void Circle(Graphics g, Brush b, float x, float y, float r) { g.FillEllipse(b, x - r, y - r, r * 2, r * 2); }

        static void Arc(Graphics g, float cx, float cy, float r, float start, float sweep, Color c, float width)
        {
            using (var glow = new Pen(Color.FromArgb(55, c), width * 2.8f)) g.DrawArc(glow, cx - r, cy - r, r * 2, r * 2, start, sweep);
            using (var pen = new Pen(c, width)) g.DrawArc(pen, cx - r, cy - r, r * 2, r * 2, start, sweep);
        }

        public static Color Hsv(float h, float s, float v)
        {
            h = ((h % 360) + 360) % 360;
            float c = v * s, x = c * (1 - Math.Abs(h / 60f % 2 - 1)), m = v - c;
            float r = 0, g = 0, b = 0;
            if (h < 60) { r = c; g = x; } else if (h < 120) { r = x; g = c; } else if (h < 180) { g = c; b = x; }
            else if (h < 240) { g = x; b = c; } else if (h < 300) { r = x; b = c; } else { r = c; b = x; }
            return Color.FromArgb((int)((r + m) * 255), (int)((g + m) * 255), (int)((b + m) * 255));
        }

        /// <summary>Шарик внутри вращающихся колец с прорезями: нашёл прорезь - кольцо разлетается.</summary>
        class RingsScene : Scene
        {
            class Ring { public float Radius, Angle, Speed, Gap; }
            class Spark { public float X, Y, Vx, Vy, Life; public Color C; }
            readonly List<Ring> _rings = new List<Ring>();
            readonly List<Spark> _sparks = new List<Spark>();
            Ball _ball;
            float _hue, _pause;

            public override void Start()
            {
                _rings.Clear();
                _hue = Rand(0, 360);
                float inner = U * 0.17f, outer = U * 0.47f;
                const int n = 14;
                float phase = Rand(0, 360), speed = Rand(35, 55) * (R.Next(2) == 0 ? 1 : -1);
                for (int i = 0; i < n; i++)
                    _rings.Add(new Ring { Radius = inner + (outer - inner) * i / (n - 1), Angle = phase + i * 11, Speed = speed * (1f - i * 0.025f), Gap = 58 - i * 1.2f });
                _ball = NewBall(W / 2f, H / 2f, U * 0.022f, U * 0.35f, _hue + 55);
            }

            public override void Step(float dt)
            {
                for (int i = _sparks.Count - 1; i >= 0; i--)
                {
                    Spark s = _sparks[i];
                    s.Life -= dt; s.Vy += U * 0.8f * dt; s.X += s.Vx * dt; s.Y += s.Vy * dt;
                    if (s.Life <= 0) _sparks.RemoveAt(i);
                }
                if (_rings.Count == 0)
                {
                    _pause -= dt;
                    if (_pause <= 0) Start();
                    return;
                }
                foreach (Ring ring in _rings) ring.Angle = (ring.Angle + ring.Speed * dt) % 360;
                _ball.Move(dt, U * 0.75f);
                Ring first = _rings[0];
                float cx = W / 2f, cy = H / 2f;
                float dx = _ball.X - cx, dy = _ball.Y - cy;
                float d = (float)Math.Sqrt(dx * dx + dy * dy);
                if (d + _ball.Size < first.Radius) return;
                double angle = Math.Atan2(dy, dx) * 180 / Math.PI;
                double rel = ((angle - first.Angle) % 360 + 360) % 360;      // прорезь занимает [0, Gap]
                double margin = Math.Asin(Math.Min(0.9, _ball.Size * 0.6 / first.Radius)) * 180 / Math.PI;
                if (rel > margin && rel < first.Gap - margin)
                {
                    Color c = Hsv(_hue, 0.8f, 1f);
                    for (int i = 0; i < 90; i++)
                    {
                        double a = (first.Angle + first.Gap + R.NextDouble() * (360 - first.Gap)) * Math.PI / 180;
                        _sparks.Add(new Spark { X = cx + (float)Math.Cos(a) * first.Radius, Y = cy + (float)Math.Sin(a) * first.Radius,
                            Vx = (float)Math.Cos(a) * Rand(0, U * 0.25f), Vy = (float)Math.Sin(a) * Rand(0, U * 0.25f), Life = Rand(0.3f, 0.9f), C = c });
                    }
                    _rings.RemoveAt(0);
                    _ball.Hue += 23;
                    _pause = 1.2f;
                }
                else _ball.BounceInside(cx, cy, first.Radius, R, U * 0.55f, U * 0.95f);
            }

            public override void Draw(Graphics g)
            {
                int i = 0;
                foreach (Ring ring in _rings)
                    Arc(g, W / 2f, H / 2f, ring.Radius, ring.Angle + ring.Gap, 360 - ring.Gap, Hsv(_hue + i++ * 2.5f, 0.78f, 0.95f), U * 0.0055f);
                foreach (Spark s in _sparks)
                    using (var b = new SolidBrush(Color.FromArgb((int)(255 * Math.Min(1, s.Life * 2)), s.C))) Circle(g, b, s.X, s.Y, U * 0.004f);
                _ball.Draw(g, true);
            }
        }

        /// <summary>Кольцо с прорезью: каждый сбежавший шарик превращается в два новых.</summary>
        class MultiplyScene : Scene
        {
            readonly List<Ball> _balls = new List<Ball>();
            float _angle, _speed, _full;

            public override void Start()
            {
                _balls.Clear();
                _speed = Rand(55, 90) * (R.Next(2) == 0 ? 1 : -1);
                _full = 0;
                _balls.Add(NewBall(W / 2f, H / 2f, U * 0.018f, U * 0.4f, Rand(0, 360)));
            }

            public override void Step(float dt)
            {
                _angle = (_angle + _speed * dt) % 360;
                float cx = W / 2f, cy = H / 2f, radius = U * 0.42f;
                const float gap = 54;
                int born = 0;
                for (int i = _balls.Count - 1; i >= 0; i--)
                {
                    Ball b = _balls[i];
                    b.Move(dt, U * 0.7f);
                    float dx = b.X - cx, dy = b.Y - cy;
                    float d = (float)Math.Sqrt(dx * dx + dy * dy);
                    if (d > radius + b.Size)
                    {
                        if (b.X < -U * 0.1f || b.X > W + U * 0.1f || b.Y > H + U * 0.1f || b.Y < -U * 0.4f) { _balls.RemoveAt(i); born += 2; }
                        continue;
                    }
                    if (d + b.Size < radius) continue;
                    double rel = ((Math.Atan2(dy, dx) * 180 / Math.PI - _angle) % 360 + 360) % 360;
                    if (rel > 3 && rel < gap - 3) continue;
                    if (d <= radius) b.BounceInside(cx, cy, radius, R, U * 0.5f, U * 0.9f);
                }
                for (int i = 0; i < born && _balls.Count < 90; i++)
                    _balls.Add(NewBall(cx, cy, U * 0.018f, U * Rand(0.2f, 0.5f), Rand(0, 360)));
                if (_balls.Count >= 80) _full += dt;
                if (_full > 8 || _balls.Count == 0) Start();
            }

            public override void Draw(Graphics g)
            {
                Arc(g, W / 2f, H / 2f, U * 0.42f, _angle + 54, 306, Color.White, U * 0.009f);
                foreach (Ball b in _balls) b.Draw(g, _balls.Count < 30);
                using (var f = new Font(FontFamily.GenericSansSerif, U * 0.07f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var br = new SolidBrush(Color.FromArgb(210, Color.White)))
                {
                    string text = _balls.Count.ToString();
                    g.DrawString(text, f, br, W / 2f - g.MeasureString(text, f).Width / 2, H / 2f - U * 0.04f);
                }
            }
        }

        /// <summary>С каждым ударом шар растёт, оставляя радужный след.</summary>
        class GrowScene : Scene
        {
            Ball _ball;
            readonly Queue<float[]> _ghosts = new Queue<float[]>();
            float _timer, _done;

            public override void Start()
            {
                _ghosts.Clear();
                _done = 0;
                _ball = NewBall(W / 2f + Rand(-U * 0.1f, U * 0.1f), H / 2f - U * 0.2f, U * 0.025f, U * 0.3f, Rand(0, 360));
            }

            public override void Step(float dt)
            {
                float radius = U * 0.45f;
                if (_done > 0)
                {
                    _done -= dt;
                    if (_done <= 0) Start();
                    return;
                }
                _ball.Move(dt, U * 1.1f);
                if (_ball.BounceInside(W / 2f, H / 2f, radius, R, U * 0.55f, U * 1.0f))
                {
                    _ball.Size += U * 0.0065f;
                    _ball.Hue += 11;
                    if (_ball.Size > radius * 0.88f) _done = 1.5f;
                }
                _timer += dt;
                if (_timer > 0.035f)
                {
                    _timer = 0;
                    _ghosts.Enqueue(new[] { _ball.X, _ball.Y, _ball.Size, _ball.Hue });
                    while (_ghosts.Count > 60) _ghosts.Dequeue();
                }
            }

            public override void Draw(Graphics g)
            {
                int i = 0, n = _ghosts.Count;
                foreach (float[] p in _ghosts)
                {
                    float k = (float)(++i) / (n + 1);
                    using (var pen = new Pen(Color.FromArgb((int)(200 * k), Hsv(p[3], 0.9f, 1f)), U * 0.004f))
                        g.DrawEllipse(pen, p[0] - p[2], p[1] - p[2], p[2] * 2, p[2] * 2);
                }
                _ball.Draw(g, false);
                Arc(g, W / 2f, H / 2f, U * 0.45f, 0, 360, Color.White, U * 0.008f);
            }
        }

        /// <summary>Каждая точка удара остаётся привязанной к шарику нитью.</summary>
        class LinesScene : Scene
        {
            Ball _ball;
            readonly List<PointF> _points = new List<PointF>();

            public override void Start()
            {
                _points.Clear();
                _ball = NewBall(W / 2f, H / 2f - U * 0.1f, U * 0.025f, U * 0.35f, Rand(0, 360));
            }

            public override void Step(float dt)
            {
                _ball.Move(dt, U * 0.8f);
                float cx = W / 2f, cy = H / 2f, radius = U * 0.45f;
                if (_ball.BounceInside(cx, cy, radius, R, U * 0.65f, U * 1.05f))
                {
                    float dx = _ball.X - cx, dy = _ball.Y - cy, d = (float)Math.Sqrt(dx * dx + dy * dy);
                    _points.Add(new PointF(cx + dx / d * radius, cy + dy / d * radius));
                    _ball.Hue += 7;
                    if (_points.Count > 130) Start();
                }
            }

            public override void Draw(Graphics g)
            {
                for (int i = 0; i < _points.Count; i++)
                    using (var pen = new Pen(Color.FromArgb(170, Hsv(i * 5 + _ball.Hue, 0.85f, 1f)), U * 0.0028f))
                        g.DrawLine(pen, _points[i], new PointF(_ball.X, _ball.Y));
                Arc(g, W / 2f, H / 2f, U * 0.45f, 0, 360, Color.White, U * 0.007f);
                _ball.Draw(g, false);
            }
        }

        /// <summary>Шарики сыплются через штырьки в лунки.</summary>
        class PlinkoScene : Scene
        {
            readonly List<PointF> _pegs = new List<PointF>();
            readonly List<Ball> _balls = new List<Ball>();
            const int Bins = 9;
            readonly int[] _count = new int[Bins];
            float _timer, _hue;

            public override void Start()
            {
                _pegs.Clear();
                _balls.Clear();
                Array.Clear(_count, 0, Bins);
                _hue = Rand(0, 360);
                const int rows = 9;
                float stepX = W / (float)Bins, stepY = H * 0.62f / rows;
                for (int row = 0; row < rows; row++)
                    for (int i = 0; i <= Bins; i++)
                    {
                        float x = i * stepX + (row % 2 == 0 ? 0 : stepX / 2);
                        if (x <= W) _pegs.Add(new PointF(x, H * 0.14f + row * stepY));
                    }
            }

            public override void Step(float dt)
            {
                float size = U * 0.018f, peg = U * 0.009f;
                _timer -= dt;
                if (_timer <= 0)
                {
                    _timer = 0.18f;
                    _balls.Add(new Ball { X = W / 2f + Rand(-U * 0.04f, U * 0.04f), Y = -size, Size = size, Hue = _hue += 9, Vx = Rand(-30, 30) });
                }
                for (int i = _balls.Count - 1; i >= 0; i--)
                {
                    Ball b = _balls[i];
                    b.Move(dt, H * 0.65f);
                    if (b.X < b.Size) { b.X = b.Size; b.Vx = Math.Abs(b.Vx); }
                    if (b.X > W - b.Size) { b.X = W - b.Size; b.Vx = -Math.Abs(b.Vx); }
                    foreach (PointF p in _pegs)
                    {
                        float dx = b.X - p.X, dy = b.Y - p.Y, min = b.Size + peg;
                        if (Math.Abs(dx) > min || Math.Abs(dy) > min) continue;
                        float d = (float)Math.Sqrt(dx * dx + dy * dy);
                        if (d >= min || d < 0.001f) continue;
                        float nx = dx / d, ny = dy / d, vn = b.Vx * nx + b.Vy * ny;
                        b.X = p.X + nx * min;
                        b.Y = p.Y + ny * min;
                        if (vn < 0) { b.Vx -= 1.55f * vn * nx; b.Vy -= 1.55f * vn * ny; b.Vx += Rand(-U * 0.05f, U * 0.05f); }
                    }
                    if (b.Y > H * 0.93f)
                    {
                        int bin = Math.Max(0, Math.Min(Bins - 1, (int)(b.X / W * Bins)));
                        _balls.RemoveAt(i);
                        if (++_count[bin] >= 40) { Start(); return; }
                    }
                }
            }

            public override void Draw(Graphics g)
            {
                using (var b = new SolidBrush(Color.White))
                    foreach (PointF p in _pegs) Circle(g, b, p.X, p.Y, U * 0.009f);
                float w = W / (float)Bins;
                for (int i = 0; i < Bins; i++)
                {
                    float h = H * 0.18f * _count[i] / 40f;
                    using (var b = new SolidBrush(Hsv(i * 36 + 10, 0.85f, 1f))) g.FillRectangle(b, i * w + 4, H - h - H * 0.015f, w - 8, h + H * 0.015f);
                }
                foreach (Ball b in _balls) b.Draw(g, true);
            }
        }
    }
}
