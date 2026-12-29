using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Yakuza RUS Team")]
[assembly: AssemblyProduct("Yakuza RUS Team")]
[assembly: AssemblyDescription("Установка и обновление фанатского перевода")]
[assembly: AssemblyVersion(YakuzaRu.App.Version)]
[assembly: AssemblyFileVersion(YakuzaRu.App.Version)]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace YakuzaRu
{
    static class Look
    {
        public static readonly Color Ink = Color.FromArgb(0x14, 0x14, 0x14), Paper = Color.White, Red = Color.FromArgb(0xA9, 0, 0), RedHot = Color.FromArgb(0xC4, 0x0E, 0x0E),
            Muted = Color.FromArgb(0x5E, 0x5E, 0x5E), Line = Color.FromArgb(0xC9, 0xC9, 0xC9), Bad = Red, Good = Ink;
        public static float K = 1; // масштаб экрана
        public static int S(double v) { return (int)Math.Round(v * K); }
        static string Pick(params string[] names)
        {
            foreach (string n in names) using (Font f = new Font(n, 10)) if (f.Name.Equals(n, StringComparison.OrdinalIgnoreCase)) return n;
            return FontFamily.GenericSansSerif.Name;
        }
        static string head, body;
        public static Font Head(float px) { if (head == null) head = Pick("Segoe UI Semibold", "Open Sans"); return new Font(head, px * K, FontStyle.Regular, GraphicsUnit.Pixel); }
        public static Font Body(float px) { if (body == null) body = Pick("Segoe UI", "Open Sans"); return new Font(body, px * K, FontStyle.Regular, GraphicsUnit.Pixel); }
    }

    /// Полоса прогресса: сухой мазок туши, по которому слева направо ложится красный. Каждая щетинка идёт со своей скоростью.
    class InkBar : Control
    {
        const int Q = 3; // рисуем крупнее и сжимаем, чтобы края были мягкими
        double val; Bitmap track, done, page; float[] front;
        public InkBar() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true); TabStop = false; AccessibleRole = AccessibleRole.ProgressBar; }
        public double Value { get { return val; } set { value = Math.Max(0, Math.Min(1, value)); if (Math.Abs(value - val) < 0.0005 && value != 1 && value != 0) return; val = value; AccessibleName = "Готово " + (int)(val * 100) + "%"; Invalidate(); } }

        static void Spike(Graphics g, Brush b, float x, float y, float len, float t) { g.FillPolygon(b, new PointF[] { new PointF(x, y - t), new PointF(x + len * 0.55f, y - t * 0.7f), new PointF(x + len, y), new PointF(x + len * 0.55f, y + t * 0.7f), new PointF(x, y + t) }); }
        static Bitmap Draw(int w, int h, Color c)
        {
            Bitmap m = new Bitmap(w, h); Random n = new Random(23);
            using (Graphics g = Graphics.FromImage(m)) using (Brush b = new SolidBrush(c)) using (Brush paper = new SolidBrush(Look.Paper))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Look.Paper); float l = h * 1.3f, r = w - h * 3.2f; List<PointF> p = new List<PointF>(); int k = 26;
                // Тело мазка: к концу кисть приподнимается, и след становится тоньше.
                for (int i = 0; i <= k; i++) { float f = (float)i / k; p.Add(new PointF(l + (r - l) * f, h * (0.07f + 0.09f * f + 0.05f * (float)n.NextDouble()))); }
                for (int i = k; i >= 0; i--) { float f = (float)i / k; p.Add(new PointF(l + (r - l) * f, h * (0.95f - 0.07f * f - 0.05f * (float)n.NextDouble()))); }
                g.FillClosedCurve(b, p.ToArray(), FillMode.Winding, 0.4f);
                for (int i = 0; i < 9; i++) { float y = h * (0.13f + 0.76f * i / 8); Spike(g, b, l + h * 0.6f, y, -h * (0.9f + 0.9f * (float)n.NextDouble()), h * 0.085f); }
                for (int i = 0; i < 13; i++) { float y = h * (0.20f + 0.64f * i / 12); Spike(g, b, r - h * 0.8f, y, h * (1.6f + 2.3f * (float)n.NextDouble()), h * 0.055f); }
                // Просветы от сухой щетины: длинные, тонкие, гуще к концу.
                for (int i = 0; i < 22; i++)
                {
                    float f = 1 - (float)Math.Pow(n.NextDouble(), 1.7) * 0.75f, len = h * (2.5f + 6f * (float)n.NextDouble()), x = l + (r - l) * f - len * 0.5f, y = h * (0.2f + 0.62f * (float)n.NextDouble()), t = h * (0.012f + 0.022f * (float)n.NextDouble());
                    g.FillPolygon(paper, new PointF[] { new PointF(x, y), new PointF(x + len * 0.4f, y - t), new PointF(x + len, y + h * 0.02f), new PointF(x + len * 0.45f, y + t) });
                }
            }
            return m;
        }
        void Prepare()
        {
            Free(); int w = Width * Q, h = Height * Q; track = Draw(w, h, Look.Ink); done = Draw(w, h, Look.Red); page = new Bitmap(w, h); Random n = new Random(5); front = new float[13]; for (int i = 0; i < front.Length; i++) front[i] = h * (i % 2 == 0 ? -0.5f * (float)n.NextDouble() : 0.5f + 1.1f * (float)n.NextDouble());
        }
        void Free() { if (track != null) { track.Dispose(); done.Dispose(); page.Dispose(); track = null; } }
        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 8 || Height < 4) return; if (track == null || track.Width != Width * Q || track.Height != Height * Q) Prepare();
            using (Graphics g = Graphics.FromImage(page)) using (GraphicsPath edge = new GraphicsPath())
            {
                g.DrawImage(track, 0, 0, page.Width, page.Height); float x = (float)val * page.Width; List<PointF> p = new List<PointF>(); p.Add(new PointF(0, 0));
                for (int i = 0; i < front.Length; i++) p.Add(new PointF(val >= 1 ? page.Width : Math.Max(0, x + front[i]), page.Height * (float)i / (front.Length - 1)));
                p.Add(new PointF(0, page.Height)); edge.AddPolygon(p.ToArray());
                if (val > 0) { g.SetClip(edge); g.DrawImage(done, 0, 0, page.Width, page.Height); }
            }
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic; e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality; e.Graphics.DrawImage(page, ClientRectangle);
        }
        protected override void Dispose(bool d) { if (d) Free(); base.Dispose(d); }
    }

    /// Мазок кисти: рваные края и просветы от щетины. Форма зависит только от размера.
    static class Ink
    {
        public static void Stroke(Graphics g, RectangleF q, Color c, Color back, int seed)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias; Random n = new Random(seed); float h = q.Height, m = Math.Min(h * 0.42f, q.Width * 0.06f); List<PointF> p = new List<PointF>();
            int top = Math.Max(6, (int)(q.Width / h * 3)), side = Math.Max(5, (int)(h / (3 * Look.K)));
            for (int i = 0; i <= top; i++) p.Add(new PointF(q.X + m + (q.Width - 2 * m) * i / top, q.Y + h * 0.07f * (float)n.NextDouble()));
            for (int i = 0; i <= side; i++) p.Add(new PointF(q.Right - m * (float)Math.Pow(n.NextDouble(), 0.8), q.Y + h * (0.05f + 0.9f * i / side)));
            for (int i = top; i >= 0; i--) p.Add(new PointF(q.X + m + (q.Width - 2 * m) * i / top, q.Bottom - h * 0.07f * (float)n.NextDouble()));
            for (int i = side; i >= 0; i--) p.Add(new PointF(q.X + m * (float)Math.Pow(n.NextDouble(), 0.8), q.Y + h * (0.05f + 0.9f * i / side)));
            using (Brush b = new SolidBrush(c)) g.FillPolygon(b, p.ToArray());
            for (int i = 0; i < 5; i++)
            {
                bool left = i % 2 == 0; float len = q.Width * (0.05f + 0.10f * (float)n.NextDouble()), y = q.Y + h * (i < 3 ? 0.10f + 0.07f * i : 0.80f + 0.06f * (i - 3)), x = left ? q.X + m * 0.6f : q.Right - m * 0.6f - len, t = Math.Max(1f, h * 0.022f);
                using (Brush b = new SolidBrush(back)) g.FillPolygon(b, new PointF[] { new PointF(x, y - (left ? t : 0)), new PointF(x + len, y - (left ? 0 : t)), new PointF(x + len, y + (left ? 0 : t)), new PointF(x, y + (left ? t : 0)) });
            }
        }
    }

    /// Вкладка игры: крупное название, под открытой мазок кисти.
    class Tab : RadioButton
    {
        public Tab(string t) : this(t, 29) { }
        public Tab(string t, float size) { SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true); Text = t; UseMnemonic = false; Appearance = Appearance.Button; FlatStyle = FlatStyle.Flat; Cursor = Cursors.Hand; Font = Look.Head(size); pad = Look.S(size > 20 ? 26 : 14); }
        readonly int pad;
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.Clear(Look.Paper); int gap = pad;
            TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width - gap, Height - Look.S(8)), Checked ? Look.Ink : Color.FromArgb(0x8A, 0x8A, 0x8A), TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            if (Checked) Ink.Stroke(g, new RectangleF(0, Height - Look.S(8), Width - gap, Look.S(6)), Look.Red, Look.Paper, 5);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, new Rectangle(0, 0, Width - gap, Height - Look.S(9)));
        }
    }

    class Btn : Button
    {
        readonly bool main; bool hot;
        public Btn(string t, bool main)
        {
            this.main = main; if (main) SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
            Text = t; FlatStyle = FlatStyle.Flat; UseMnemonic = false; Cursor = Cursors.Hand; Font = main ? Look.Head(18) : Look.Body(13.5f);
            FlatAppearance.BorderSize = main ? 0 : Look.S(1); FlatAppearance.BorderColor = Look.Ink; BackColor = Look.Paper; ForeColor = Look.Ink;
            FlatAppearance.MouseOverBackColor = Color.FromArgb(0xF0, 0xF0, 0xF0); FlatAppearance.MouseDownBackColor = Color.FromArgb(0xDD, 0xDD, 0xDD);
            MouseEnter += delegate { hot = true; Invalidate(); }; MouseLeave += delegate { hot = false; Invalidate(); };
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            if (!main) { FlatAppearance.BorderColor = Enabled ? Look.Ink : Look.Line; base.OnPaint(e); if (Focused && ShowFocusCues) using (Pen p = new Pen(Look.Red, Look.S(2))) g.DrawRectangle(p, Look.S(2), Look.S(2), Width - Look.S(5), Height - Look.S(5)); return; }
            g.Clear(Look.Paper); Ink.Stroke(g, new RectangleF(0, 0, Width, Height), !Enabled ? Color.FromArgb(0xE2, 0xE2, 0xE2) : hot ? Look.RedHot : Look.Red, Look.Paper, 11);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, Enabled ? Color.White : Look.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            if (Focused && ShowFocusCues) using (Pen p = new Pen(Color.White, 1)) { p.DashStyle = DashStyle.Dash; g.DrawRectangle(p, Look.S(14), Look.S(8), Width - Look.S(28), Height - Look.S(16)); }
        }
    }

    /// Кнопка окна: свернуть или закрыть.
    class Cap : Button
    {
        readonly bool close; bool hot;
        public Cap(bool close) { this.close = close; SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true); TabStop = false; AccessibleName = close ? "Закрыть" : "Свернуть"; MouseEnter += delegate { hot = true; Invalidate(); }; MouseLeave += delegate { hot = false; Invalidate(); }; }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.Clear(!hot ? Look.Paper : close ? Look.Red : Color.FromArgb(0xEC, 0xEC, 0xEC)); g.SmoothingMode = SmoothingMode.AntiAlias; float x = Width / 2f, y = Height / 2f, d = 6 * Look.K;
            using (Pen p = new Pen(hot && close ? Color.White : Look.Ink, 1.6f * Look.K)) if (close) { g.DrawLine(p, x - d, y - d, x + d, y + d); g.DrawLine(p, x - d, y + d, x + d, y - d); } else g.DrawLine(p, x - d, y + d / 2, x + d, y + d / 2);
        }
    }

    public class MainForm : Form
    {
        readonly InkBar bar = new InkBar(); Image art;
        // Окно без системной рамки: тень, сворачивание с панели задач и перетаскивание за верх.
        protected override CreateParams CreateParams { get { CreateParams p = base.CreateParams; p.Style |= 0x20000 | 0x80000; p.ClassStyle |= 0x20000; return p; } }
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == 0x84 && (int)m.Result == 1) { long v = m.LParam.ToInt64(); if (PointToClient(new Point((short)(v & 0xFFFF), (short)((v >> 16) & 0xFFFF))).Y < Look.S(48)) m.Result = (IntPtr)2; }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.Clear(Look.Paper); g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            int h = ClientSize.Height, w = (int)((long)h * art.Width / art.Height); g.DrawImage(art, new Rectangle(ClientSize.Width - w, 0, w, h)); g.PixelOffsetMode = PixelOffsetMode.Default;
            using (Pen p = new Pen(Look.Line)) g.DrawRectangle(p, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        }
        readonly Label src = new Label(), srcState = new Label(), dst = new Label(), dstState = new Label(), status = new Label(), emu = new Label(), bannerText = new Label();
        readonly RadioButton beta = new RadioButton(), nightly = new RadioButton(), local = new RadioButton(); readonly Panel tabs = new Panel(); readonly List<string> games = Checker.All(); readonly CheckBox auto = new CheckBox(); readonly LinkLabel news = new LinkLabel(), check = new LinkLabel(), emuPick = new LinkLabel(); readonly Panel langs = new Panel(); Tab ru, en; string rpcs3; bool emuDone;
        readonly Panel banner = new Panel(); Btn pickSrc, pickDst, pickZip, go, play, stop, upd;
        readonly string cfg = Path.Combine(App.Data, "settings.json"); Dictionary<string, object> set = new Dictionary<string, object>();
        Game game; bool verified; Build bBeta, bNight, bLocal; string netMsg; bool netOk, loading; LauncherInfo fresh; Ctl job; bool closing; string failed, info;

        public MainForm()
        {
            Text = "Yakuza RUS Team"; BackColor = Look.Paper; ForeColor = Look.Ink; Font = Look.Body(13.5f); AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None; DoubleBuffered = true; using (Stream a = Assembly.GetExecutingAssembly().GetManifestResourceStream("dragon.jpg")) using (Image t = Image.FromStream(a)) art = new Bitmap(t); MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen; ClientSize = new Size(Look.S(1120), Look.S(660)); AllowDrop = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }
            Cap min = Add(new Cap(false), 1020, 1, 49, 40), cls = Add(new Cap(true), 1070, 1, 49, 40); min.Click += delegate { WindowState = FormWindowState.Minimized; }; cls.Click += delegate { Close(); };
            Label ver = new Label(); ver.Text = "Лаунчер " + App.Version; ver.ForeColor = Look.Muted; ver.TextAlign = ContentAlignment.MiddleRight; Add(ver, 915, 1, 100, 40);
            Label brand = new Label(); brand.Text = "Yakuza RUS Team"; brand.Font = Look.Head(17); brand.ForeColor = Look.Red; Add(brand, 56, 22, 300, 26);
            tabs.SetBounds(Look.S(56), Look.S(48), Look.S(620), Look.S(54)); tabs.BackColor = Look.Paper; Controls.Add(tabs); int tx = 0;
            foreach (string t in games)
            {
                string json = t; Tab b = new Tab(Json.Str(Json.Parse(t), "name")); int w = TextRenderer.MeasureText(b.Text, b.Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width + Look.S(30); b.SetBounds(tx, 0, w, Look.S(54)); tx += w; tabs.Controls.Add(b);
                b.CheckedChanged += delegate { if (b.Checked && !loading) Open(json); };
            }

            Head("Оригинал игры", 118); pickSrc = Add(new Btn("Выбрать образ", false), 536, 118, 140, 34); Lab(src, 56, 145, 465, 22, false); Lab(srcState, 56, 168, 620, 44, true);
            Head("Папка установки", 220); pickDst = Add(new Btn("Выбрать папку", false), 536, 220, 140, 34); Lab(dst, 56, 247, 465, 22, false); Lab(dstState, 56, 270, 620, 40, true);
            Head("Сборка", 318); Radio(beta, 346, 465); Radio(nightly, 372, 465); Radio(local, 398, 465); local.AutoEllipsis = true; pickZip = Add(new Btn("Выбрать архив", false), 536, 392, 140, 34);
            langs.SetBounds(Look.S(300), Look.S(314), Look.S(376), Look.S(32)); langs.BackColor = Look.Paper; Controls.Add(langs); ru = new Tab("Русский", 15); en = new Tab("English", 15);
            int lx = langs.Width + Look.S(14); foreach (Tab t in new Tab[] { en, ru }) { int w = TextRenderer.MeasureText(t.Text, t.Font, Size.Empty, TextFormatFlags.NoPadding).Width + Look.S(16); lx -= w; t.SetBounds(lx, 0, w, Look.S(32)); }
            langs.Controls.Add(ru); langs.Controls.Add(en); ru.AccessibleName = "Перевод на русский"; en.AccessibleName = "Перевод на английский";
            auto.Text = "Обновлять перевод при запуске"; auto.SetBounds(Look.S(56), Look.S(432), Look.S(330), Look.S(24)); Controls.Add(auto);
            Link(news, "Что нового", 576, 100); Link(check, "Сверить файлы", 446, 120);

            banner.BackColor = Look.Ink; banner.SetBounds(Look.S(56), Look.S(464), Look.S(620), Look.S(40)); banner.Visible = false; Controls.Add(banner);
            bannerText.ForeColor = Color.White; bannerText.SetBounds(Look.S(14), 0, Look.S(420), Look.S(40)); bannerText.TextAlign = ContentAlignment.MiddleLeft; banner.Controls.Add(bannerText);
            upd = new Btn("Обновить лаунчер", false); upd.SetBounds(Look.S(454), Look.S(5), Look.S(160), Look.S(30)); upd.FlatAppearance.BorderSize = 0; banner.Controls.Add(upd);

            Lab(status, 56, 512, 620, 42, true); status.AutoEllipsis = true; Add(bar, 56, 562, 620, 18); emu.UseMnemonic = false; emu.AutoEllipsis = true; emu.ForeColor = Look.Muted; Add(emu, 56, 562, 500, 22); Link(emuPick, "Выбрать", 556, 120); emuPick.Top = Look.S(562);
            go = Add(new Btn("Установить перевод", true), 52, 596, 310, 50); play = Add(new Btn("Играть", false), 410, 600, 125, 42); play.Font = Look.Head(17); stop = Add(new Btn("Отмена", false), 551, 600, 125, 42);

            try { if (File.Exists(cfg)) set = Json.Parse(File.ReadAllText(cfg)); } catch (Exception e) { App.Log("настройки: " + e.Message); }
            LoadGame(Json.Str(set, "tab"));
            EventHandler lg = delegate(object o, EventArgs e) { if (loading || !((Tab)o).Checked) return; Save(Checker.Id + ".lang", o == en ? "en" : "ru"); LoadGame(Checker.Id); Redraw(); Begin(); }; ru.CheckedChanged += lg; en.CheckedChanged += lg;
            emuPick.LinkClicked += delegate { PickEmu(); Redraw(); };
            pickZip.Click += delegate { PickArchive(); }; pickSrc.Click += delegate { PickSource(); }; pickDst.Click += delegate { PickTarget(); }; go.Click += delegate { if (!netOk && !local.Checked) Check(); else Install(); };
            stop.Click += delegate { if (job != null) { job.Cancel = true; stop.Enabled = false; status.Text = "Останавливаю…"; } };
            play.Click += delegate { Play(); }; upd.Click += delegate { UpdateSelf(); };
            news.LinkClicked += delegate
            {
                Shell(Chosen != null && Chosen.Channel == "release" ? App.RuReleasePage
                    : "https://github.com/" + App.Repo + "/blob/main/CHANGELOG.md");
            };
            check.LinkClicked += delegate { string r = null, t = Target; Run(delegate(Ctl c) { r = Installer.Verify(t, c); }, delegate { info = r; }); };
            EventHandler ch = delegate(object o, EventArgs e) { if (loading) return; if (!((RadioButton)o).Checked) return; SaveChannel(); failed = null; info = null; Redraw(); if (local.Checked && bLocal == null) PickArchive(); }; beta.CheckedChanged += ch; nightly.CheckedChanged += ch; local.CheckedChanged += ch;
            auto.CheckedChanged += delegate { if (!loading) Set("auto", auto.Checked); };
            DragEnter += delegate(object o, DragEventArgs e) { e.Effect = job == null && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; };
            DragDrop += delegate(object o, DragEventArgs e) { string[] f = e.Data.GetData(DataFormats.FileDrop) as string[]; if (job == null && f != null && f.Length > 0) { if (f[0].EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) UseArchive(f[0], null); else UseSource(f[0]); } };
            Shown += delegate { FindEmu(); Begin(); };
            FormClosing += delegate(object o, FormClosingEventArgs e)
            {
                if (job == null) return; e.Cancel = true;
                if (closing || MessageBox.Show(this, "Работа ещё идёт. Остановить и выйти? Продолжить можно будет с того же файла.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                closing = true; if (job != null) job.Cancel = true; else Close();
            };
            Redraw();
        }
        T Add<T>(T c, int x, int y, int w, int h) where T : Control { c.SetBounds(Look.S(x), Look.S(y), Look.S(w), Look.S(h)); Controls.Add(c); return c; }
        void Head(string t, int y) { Label l = new Label(); l.Text = t; l.Font = Look.Head(19); Add(l, 56, y - 3, 420, 28); }
        void Lab(Label l, int x, int y, int w, int h, bool wrap) { l.UseMnemonic = false; if (!wrap) l.AutoEllipsis = true; Add(l, x, y, w, h); }
        void Link(LinkLabel l, string t, int x, int w) { l.Text = t; l.LinkColor = Look.Ink; l.ActiveLinkColor = Look.Red; l.DisabledLinkColor = Look.Muted; l.AutoSize = true; Add(l, x, 435, w, 24); l.Left = Look.S(x + w) - l.PreferredWidth; }
        void Radio(RadioButton r, int y, int w) { r.UseMnemonic = false; Add(r, 56, y, w, 24); }

        // ── настройки ──
        // У каждой игры свои настройки: ключи вида "y12.source".
        void LoadGame(string id)
        {
            loading = true; int n = Math.Max(0, games.FindIndex(delegate(string g) { return Json.Str(Json.Parse(g), "id") == id; }));
            Checker.Load(games[n]); ((Tab)tabs.Controls[n]).Checked = true; game = null; verified = false; bBeta = bNight = bLocal = null; netOk = false; netMsg = failed = info = null;
            Checker.Lang = Get("lang") == "en" ? "en" : "ru"; ru.Checked = Checker.Lang == "ru"; en.Checked = !ru.Checked;
            string c = Get(Lk("channel")); nightly.Checked = c == "nightly"; local.Checked = c == "local"; beta.Checked = !nightly.Checked && !local.Checked; auto.Checked = Json.Bool(set, Checker.Id + ".auto", true);
            string s = Get("source"); if (s != null) try { game = Checker.Quick(s); verified = game.Signature(Checker.Names) == Get("verified"); } catch (Exception e) { App.Log("образ: " + e.Message); failed = Msg(e); }
            loading = false;
        }
        void Open(string json) { LoadGame(Json.Str(Json.Parse(json), "id")); Save("tab", Checker.Id); Redraw(); Begin(); }
        /// При открытии вкладки: сначала архив с компьютера, если выбран он, потом GitHub.
        void Begin()
        {
            string z = Get(Lk("archive")); if (z != null && File.Exists(z)) { UseArchive(z, Check); return; }
            if (local.Checked) { loading = true; beta.Checked = true; loading = false; }
            Check();
        }
        // Настройки версии 1.0 были без имени игры.
        string Get(string k) { return Json.Str(set, Checker.Id + "." + k) ?? (Checker.Id == "y12" ? Json.Str(set, k) : null); }
        void Set(string k, object v) { Save(Checker.Id + "." + k, v); }
        // Сборка и архив выбираются для каждого языка отдельно, образ и папка общие.
        static string Lk(string k) { return Checker.Lang == "ru" ? k : Checker.Lang + "." + k; }
        void SaveChannel() { Set(Lk("channel"), local.Checked ? "local" : nightly.Checked ? "nightly" : "beta"); }
        void Save(string k, object v) { set[k] = v; try { Directory.CreateDirectory(App.Data); Json.Save(cfg, set); } catch (IOException e) { App.Log(e.Message); } catch (UnauthorizedAccessException e) { App.Log(e.Message); } }
        string Target { get { return Get("target"); } }

        // ── фоновая работа ──
        void Run(Action<Ctl> work, Action done)
        {
            if (job != null) return; Ctl c = new Ctl(); job = c; failed = null; info = null;
            c.Report = delegate(string t, double v) { Post(delegate { if (job != c || c.Cancel) return; status.ForeColor = Look.Ink; status.Text = t + ". " + (int)(v * 100) + "%"; bar.Value = v; }); };
            Redraw();
            Thread th = new Thread(delegate()
            {
                Exception er = null; try { work(c); } catch (Exception e) { er = e; }
                Post(delegate
                {
                    job = null; if (closing) { Close(); return; }
                    if (er == null) done(); else if (er is OperationCanceledException) failed = "Остановлено. Готовые файлы сохранены, при следующем запуске работа продолжится."; else { App.Log(er.ToString()); failed = Msg(er); }
                    Redraw();
                });
            }); th.IsBackground = true; th.Start();
        }
        void Post(MethodInvoker a) { try { BeginInvoke(a); } catch (InvalidOperationException) { } }
        static string Msg(Exception e)
        {
            AggregateException a = e as AggregateException; if (a != null) e = a.Flatten().InnerException;
            if (e is UserError) return e.Message;
            if (e is UnauthorizedAccessException) return "Нет доступа к файлу. " + e.Message;
            return "Ошибка: " + e.Message + " Подробности в файле " + Path.Combine(App.Data, "log.txt");
        }

        // ── действия ──
        void Check()
        {
            Build b = null, n = null; LauncherInfo l = null;
            string er = null, keep = failed, said = info;
            Run(delegate(Ctl c)
            {
                c.Text = "Ищу обновления"; c.Step(0);
                try { b = Net.Latest("beta"); } catch (UserError e) { er = e.Message; }
                try { n = Net.Latest("nightly"); } catch (UserError e) { er = er ?? e.Message; }
                if (b == null && n == null && er == null)
                    er = "Сборок на GitHub пока нет. Можно выбрать ZIP с переводом.";
                try { l = Net.Launcher(); } catch (UserError e) { App.Log("лаунчер: " + e.Message); }
            }, delegate
            {
                failed = keep; info = said; netMsg = er; netOk = b != null || n != null; bBeta = b; bNight = n; fresh = l != null && Net.Newer(l.Version, App.Version) ? l : null;
                loading = true; if (netOk && Chosen == null && !local.Checked) { if (b == null) nightly.Checked = true; else beta.Checked = true; } loading = false;
                if (auto.Checked && !local.Checked && verified && !Blocked && SameKind() && NeedsUpdate()) Post(Install);
            });
        }
        bool Blocked { get { return fresh != null && Net.Newer(fresh.Min, App.Version); } }
        Build Chosen { get { return local.Checked ? bLocal : nightly.Checked ? bNight : bBeta; } }
        // Сам лаунчер обновляет только то, что уже стоит: язык и вид сборки меняет игрок кнопкой.
        bool SameKind() { Installed i = Installed.Read(Target); return i != null && Chosen != null && i.Lang == Checker.Lang && (i.Channel == Chosen.Channel || (i.Channel == null && Chosen.Channel != "release")); }
        bool NeedsUpdate() { Installed i = Installed.Read(Target); return Chosen != null && (i == null || i.Sha != Chosen.Sha || !i.Intact(Target)); }

        void PickArchive()
        {
            using (OpenFileDialog d = new OpenFileDialog()) { d.Title = "Архив со сборкой перевода"; d.Filter = "Архив перевода|*.zip"; if (d.ShowDialog(this) == DialogResult.OK) { UseArchive(d.FileName, null); return; } }
            if (bLocal == null && local.Checked) beta.Checked = true;
        }
        /// then == null: архив выбрал игрок, переключаемся на него. Иначе это запуск, выбор сборки не трогаем.
        void UseArchive(string path, Action then)
        {
            Build b = null; string er = null, keep = failed;
            Run(delegate(Ctl c) { try { b = Installer.Local(path, c); } catch (OperationCanceledException) { throw; } catch (Exception e) { App.Log(path + ": " + e); er = Msg(e); } }, delegate
            {
                bool user = then == null;
                if (b != null && b.Lang == null) b.Lang = Checker.Lang; // в старых сборках язык не указан: верим выбору
                if (b != null && b.Lang != Checker.Lang)
                {
                    if (!user) b = null; else { Save(Checker.Id + ".lang", b.Lang); LoadGame(Checker.Id); }
                } if (b != null || !user) bLocal = b;
                if (b != null) Set(Lk("archive"), path); failed = user || local.Checked ? er ?? keep : keep;
                loading = true; if (b != null && user) local.Checked = true; else if (bLocal == null && local.Checked) beta.Checked = true; loading = false;
                if (user) { if (b != null) failed = null; SaveChannel(); } else Post(delegate { then(); });
            });
        }
        void PickSource()
        {
            using (OpenFileDialog d = new OpenFileDialog()) { d.Title = "Образ игры или PS3_DISC.SFB из распакованной папки"; d.Filter = "Образ ISO или PS3_DISC.SFB|*.iso;PS3_DISC.SFB|Все файлы|*.*"; if (d.ShowDialog(this) == DialogResult.OK) UseSource(d.FileName); }
        }
        public void UseSource(string path)
        {
            game = null; verified = false; failed = null;
            try { game = Checker.Quick(path); } catch (Exception e) { App.Log(path + ": " + e.Message); failed = Msg(e); src.Text = path; Redraw(); return; }
            Set("source", game.Location);
            if (Target == null || Installed.Read(Target) == null) Set("target", Path.Combine(Path.GetDirectoryName(game.Location) ?? game.Location, Checker.Folder));
            Verify(null);
        }
        void Verify(Action then)
        {
            Game g = game; string sig = null;
            Run(delegate(Ctl c) { Checker.Content(g, c); sig = g.Signature(Checker.Names); }, delegate { verified = true; Set("verified", sig); if (then != null) Post(delegate { then(); }); });
        }
        void PickTarget()
        {
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = "Папка для русской версии: новая, пустая или с уже установленным переводом. Нужно около 23 ГБ."; if (Target != null && Directory.Exists(Target)) d.SelectedPath = Target;
                if (d.ShowDialog(this) != DialogResult.OK) return; failed = null;
                try { Installer.CheckTarget(game, d.SelectedPath); Set("target", d.SelectedPath); } catch (Exception e) { failed = Msg(e); }
                Redraw();
            }
        }
        void Install()
        {
            if (game == null || Chosen == null || job != null) return;
            try { verified = verified && game.Signature(Checker.Names) == Get("verified"); } catch (Exception e) { failed = Msg(e); verified = false; Redraw(); return; }
            if (!verified) { Verify(Install); return; }
            Game g = game; Build b = Chosen; string t = Target, r = null;
            Run(delegate(Ctl c) { Installer.CheckTarget(g, t); c.Text = b.File == null ? "Скачиваю перевод" : "Читаю архив"; c.Step(0); string z = b.File; if (z == null) z = Net.Download(b.Url, b.Name, b.Sha, c); else if (Installer.Local(z, c).Sha != b.Sha) throw new UserError("Архив изменился. Выберите его ещё раз."); r = Installer.Apply(g, z, b, t, c); }, delegate { info = r; });
        }
        void Play()
        {
            if ((rpcs3 == null || !File.Exists(rpcs3)) && !PickEmu()) return; string exe = rpcs3;
            try { ProcessStartInfo p = new ProcessStartInfo(exe, "\"" + Installed.Native(Target, "PS3_GAME/USRDIR/EBOOT.BIN") + "\""); p.UseShellExecute = false; p.WorkingDirectory = Path.GetDirectoryName(exe); Process.Start(p); }
            catch (Exception e) { failed = "Не удалось запустить RPCS3: " + e.Message; Save("rpcs3", null); rpcs3 = null; Redraw(); }
        }
        bool PickEmu()
        {
            using (OpenFileDialog d = new OpenFileDialog()) { d.Title = "Где лежит rpcs3.exe"; d.Filter = "RPCS3|rpcs3.exe"; if (rpcs3 != null) d.InitialDirectory = Path.GetDirectoryName(rpcs3); if (d.ShowDialog(this) != DialogResult.OK) return false; rpcs3 = d.FileName; Save("rpcs3", rpcs3); return true; }
        }
        /// Сначала то, что выбрал игрок, потом обычные места.
        void FindEmu()
        {
            string s = Json.Str(set, "rpcs3"); if (s != null && File.Exists(s)) { rpcs3 = s; emuDone = true; Redraw(); return; }
            Thread t = new Thread(delegate() { string f = null; try { f = Rpcs3.Find(); } catch (Exception e) { App.Log("поиск RPCS3: " + e.Message); } Post(delegate { if (rpcs3 == null) rpcs3 = f; emuDone = true; App.Log("RPCS3: " + (f ?? "не найден")); Emu(); }); }); t.IsBackground = true; t.Start();
        }
        void Emu()
        {
            bool busy = job != null; bar.Visible = busy; emu.Visible = emuPick.Visible = !busy; string t = rpcs3 != null ? "Изменить" : "Указать rpcs3.exe";
            emu.Text = rpcs3 != null ? "Эмулятор: " + rpcs3 : emuDone ? "Эмулятор RPCS3 не найден в обычных местах." : "Ищу эмулятор RPCS3…"; if (emuPick.Text != t) { emuPick.Text = t; emuPick.Left = Look.S(676) - emuPick.PreferredWidth; }
        }
        void UpdateSelf()
        {
            LauncherInfo l = fresh; string exe = Application.ExecutablePath, f = null; if (l == null) return;
            Run(delegate(Ctl c) { c.Text = "Скачиваю лаунчер " + l.Version; c.Step(0); f = Net.Download(App.Self + l.File, l.File, l.Sha, c); }, delegate
            {
                try { SelfUpdate.Replace(exe, f); } catch (UserError e) { failed = e.Message; return; }
                try { Program.Release(); Process.Start(new ProcessStartInfo(exe, Program.Args) { UseShellExecute = false }); closing = true; Post(Close); }
                catch (Exception e) { App.Log(e.ToString()); SelfUpdate.Rollback(exe); failed = "Новый лаунчер не запустился, вернул прежний: " + e.Message; }
            });
        }
        static void Shell(string u) { try { Process.Start(new ProcessStartInfo(u) { UseShellExecute = true }); } catch (Exception e) { App.Log(e.Message); } }

        // ── вид ──
        void Redraw()
        {
            bool busy = job != null; Installed inst = null; bool whole = false; string t = Target;
            try { inst = Installed.Read(t); whole = inst != null && inst.Intact(t); } catch (Exception e) { App.Log(e.Message); }
            if (game != null) src.Text = game.Location; else if (failed == null && !busy) src.Text = "Не выбран";
            srcState.ForeColor = game == null ? Look.Muted : verified ? Look.Good : Look.Muted;
            srcState.Text = game == null ? "Перетащите сюда расшифрованный ISO или PS3_DISC.SFB из папки игры. Нужен оригинал " + Checker.GameId + "." : verified ? "Оригинал " + Checker.GameId + " проверен." : busy ? "Издание верное. Сверяю содержимое файлов." : "Издание верное, содержимое ещё не сверено.";
            dst.Text = t ?? "Появится после выбора образа"; dstState.ForeColor = whole ? Look.Good : Look.Muted;
            string il = inst != null && inst.Lang == "en" ? "Английский перевод" : "Русский перевод";
            dstState.Text = whole ? il + ", " + (inst.Channel == "local" ? "архив " : inst.Channel == "nightly" ? "ночная сборка " : inst.Channel == "release" ? "" : "проверенная сборка ") + Build.Phrase(inst.Zip) + "." : inst != null ? "Установка не закончена или файлы изменены." : t == null ? "" : "Нужно около 23 ГБ. Оригинал останется без изменений.";
            beta.Text = "Проверенная" + (bBeta != null ? ", " + Build.Phrase(bBeta.Name) : ""); nightly.Text = "Ночная, в игре не проверена" + (bNight != null ? ", " + Build.Phrase(bNight.Name) : "");
            local.Text = "Архив с компьютера" + (bLocal != null ? ", " + bLocal.Name : ""); local.Enabled = !busy; pickZip.Enabled = !busy; tabs.Enabled = !busy; beta.Enabled = !busy && (!netOk || bBeta != null); nightly.Enabled = !busy && (!netOk || bNight != null); auto.Enabled = !busy && !local.Checked;
            pickSrc.Enabled = !busy; pickDst.Enabled = !busy && game != null; stop.Visible = busy; stop.Enabled = busy && !job.Cancel; upd.Enabled = !busy;
            banner.Visible = fresh != null; if (fresh != null) bannerText.Text = "Вышел лаунчер " + fresh.Version + (Blocked ? ". Без него новые сборки не встанут." : ".");
            bool ready = Chosen != null, retry = !netOk && !local.Checked; bool need = game != null && ready && (!whole || inst.Sha != Chosen.Sha);
            go.Text = retry && !busy ? "Повторить" : inst == null ? "Установить перевод" : !whole ? "Продолжить установку" : need ? inst.Lang != Checker.Lang ? (Checker.Lang == "en" ? "Поставить английский" : "Поставить русский") : (local.Checked ? "Поставить из архива" : "Обновить перевод") : "Перевод установлен";
            go.Enabled = !busy && (retry || (need && (!Blocked || local.Checked))); play.Enabled = !busy && whole; check.Visible = inst != null; check.Enabled = !busy;
            news.Enabled = !busy; langs.Enabled = !busy; Emu(); if (busy) return;
            bar.Value = 0; status.ForeColor = failed != null ? Look.Bad : Look.Ink;
            if (failed != null) status.Text = failed;
            else if (retry) status.Text = netMsg ?? "Нет данных о сборках.";
            else if (game == null) status.Text = "Начните с выбора образа.";
            else if (!ready) status.Text = "Выберите архив с переводом.";
            else if (!need) status.Text = info ?? "У вас последняя сборка.";
            else if (whole && inst.Lang != Checker.Lang)
                status.Text = "Перевод заменит установленный. Чтобы сохранить оба языка, выберите другую папку.";
            else if (local.Checked) status.Text = "Перевод из ZIP не обновляется автоматически.";
            else if (whole) status.Text = "Доступно обновление. Запишутся только отличия.";
            else status.Text = "Нажмите «Установить перевод». Лаунчер сам скачает и проверит архив.";
        }
    }

    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        static Mutex one; public static string Args = "";
        public static void Release() { if (one != null) { one.ReleaseMutex(); one.Dispose(); one = null; } }
        [STAThread]
        static void Main(string[] a)
        {
            // Start отдельно: так сюда попадают и ошибки загрузки библиотек.
            try { Start(a); }
            catch (Exception e)
            {
                string log = Path.Combine(Path.GetTempPath(), "YakuzaRU-error.txt");
                try { File.WriteAllText(log, e.ToString()); } catch (Exception) { }
                MessageBox.Show("Лаунчер не запустился: " + e.Message + "\n\nПришлите автору файл " + log, "Yakuza RUS Team", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void Start(string[] a)
        {
            if (Environment.OSVersion.Platform == PlatformID.Win32NT) try { SetProcessDPIAware(); } catch (EntryPointNotFoundException) { }
            for (int i = 0; i + 1 < a.Length; i += 2)
            {
                if (a[i] == "--base") { App.Base = a[i + 1].TrimEnd('/', '\\') + "/"; App.Self = App.Base + "launcher/"; Args += "--base \"" + a[i + 1].TrimEnd('\\') + "\" "; }
                if (a[i] == "--data") { App.Data = Path.GetFullPath(a[i + 1]); Args += "--data \"" + a[i + 1].TrimEnd('\\') + "\" "; }
            }
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            bool mine; one = new Mutex(true, "YakuzaRU-Launcher", out mine);
            if (!mine) { bool got; try { got = one.WaitOne(3000); } catch (AbandonedMutexException) { got = true; } if (!got) { one = null; MessageBox.Show("Лаунчер уже запущен."); return; } }
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) Look.K = Math.Max(1f, g.DpiX / 96f);
            Rectangle wa = Screen.PrimaryScreen.WorkingArea; Look.K = Math.Min(Look.K, Math.Min(wa.Width / 1130f, wa.Height / 670f));
            App.Log("запуск " + App.Version); ThreadPool.QueueUserWorkItem(delegate { SelfUpdate.Clean(Application.ExecutablePath); });
            Application.ThreadException += delegate(object o, ThreadExceptionEventArgs e) { App.Log(e.Exception.ToString()); MessageBox.Show("Ошибка: " + e.Exception.Message + "\nПодробности: " + Path.Combine(App.Data, "log.txt")); };
            Application.Run(new MainForm()); Release();
        }
    }
}
