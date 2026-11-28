using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FFTodo
{
    /// <summary>
    /// 게임 위에 떠 있는 할일 오버레이 창.
    /// 클릭해도 포커스를 가져가지 않으므로(WS_EX_NOACTIVATE) 게임 입력이 끊기지 않는다.
    /// </summary>
    public class OverlayForm : Form
    {
        // ---------- 색상 ----------
        static readonly Color CBg = Color.FromArgb(18, 18, 20);
        static readonly Color CSection = Color.FromArgb(38, 38, 42);
        static readonly Color CSectionExpired = Color.FromArgb(26, 26, 28);
        static readonly Color CBorder = Color.FromArgb(70, 70, 76);
        static readonly Color CGold = Color.FromArgb(255, 215, 0);
        static readonly Color CText = Color.FromArgb(238, 238, 238);
        static readonly Color CMuted = Color.FromArgb(150, 150, 150);
        static readonly Color CDone = Color.FromArgb(110, 110, 110);
        static readonly Color CGreen = Color.FromArgb(76, 175, 80);
        static readonly Color CBlue = Color.FromArgb(136, 204, 255);
        static readonly Color CRed = Color.FromArgb(255, 107, 107);
        static readonly Color CHover = Color.FromArgb(60, 60, 66);
        static readonly Color COrange = Color.FromArgb(255, 160, 60);

        const int Pad = 8, HeaderH = 26, FooterH = 32, Grip = 14, FoldSize = 40;

        private readonly Store store;
        private readonly FateWatcher fate;
        private readonly Action openSettings;

        private Font fTitle, fItem, fItemStrike, fSmall, fSmallBold, fBtn, fIcon;

        private class Hit
        {
            public Rectangle Rect;
            public Action Click;
            public bool Button;
        }
        private readonly List<Hit> hits = new List<Hit>();

        private int scroll, contentH;
        private Rectangle listRect, sliderRect, foldBtnRect, settingsBtnRect, gripRect, scrollThumb;
        private Point mouse = new Point(-1, -1);
        private bool mouseInside;

        private enum Drag { None, Move, Resize, Slider, ScrollBar }
        private Drag drag = Drag.None;
        private Point dragStartScreen, dragStartLoc;
        private Size dragStartSize;
        private int dragStartScroll;
        private Hit pressedHit;
        
        private readonly Timer autoFoldTimer = new Timer();
        private readonly Timer tickTimer = new Timer { Interval = 500 };
        private readonly Timer animTimer = new Timer { Interval = 15 };
        private double animTarget; private Action animDone; private double animStep;

        private Image iconImage; private string iconLoadedFrom;
        private DateTime fateFlashUntil = DateTime.MinValue;
        private string flashText = "돌발임무 발생!";

        private readonly IconForm iconForm;

        private AlarmEngine alarms;
        /// <summary>플러그인이 연결 (알람 칸 표시용)</summary>
        public AlarmEngine Alarms
        {
            get => alarms;
            set
            {
                alarms = value;
                if (alarms != null)
                {
                    alarms.Changed += () => { if (!IsDisposed) { Invalidate(); FlashIconNow(); } };
                    alarms.Fired += a => { flashText = "알람: " + a.Name; fateFlashUntil = DateTime.Now.AddSeconds(15); };
                }
            }
        }
        private bool alarmPanelVisible;
        private string lastEtText = "";
        private bool shown = true;          // 호스트가 원하는 표시 여부 (설정 + 게임 활성 여부)
        private bool folding;               // 접기/펴기 애니메이션 중
        private Rectangle lastHoverRect = Rectangle.Empty;
        private bool lastSliderHot, lastInside;

        public OverlayForm(Store store, FateWatcher fate, Action openSettings)
        {
            this.store = store; this.fate = fate; this.openSettings = openSettings;

            iconForm = new IconForm
            {
                GetImage = GetIcon,
                GetIconSize = () => S.IconSize,
                IsLocked = () => S.Locked,
                GetHighlight = () => (DateTime.Now < fateFlashUntil && DateTime.Now.Millisecond < 500) || fate.Active.Values.Any(f => f.IsNew) || (alarms != null && alarms.AnyRinging && DateTime.Now.Millisecond < 500),
            };
            iconForm.Clicked += () => SetFolded(false);
            iconForm.Moved += p => { S.X = p.X; S.Y = p.Y; store.Save(); Location = new Point(S.X, S.Y); };

            Text = "FF Todo";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = CBg;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            MinimumSize = new Size(160, 120);

            BuildFonts();
            autoFoldTimer.Tick += (s, e) => { autoFoldTimer.Stop(); if (!S.Folded && !mouseInside) SetFolded(true); };
            tickTimer.Tick += (s, e) => OnTick();
            animTimer.Tick += (s, e) => AnimStep();
            tickTimer.Start();

            store.Changed += () => { if (!IsDisposed) Invalidate(); };
            fate.Changed += () => { if (!IsDisposed && Visible) Invalidate(); };
            fate.FateAdded += f => { if (!store.Cfg.Fate.Enabled) return; flashText = "돌발임무 발생!"; fateFlashUntil = DateTime.Now.AddSeconds(10); };
            fate.ForlornSpawned += n => { if (!store.Cfg.Fate.ForlornEnabled) return; flashText = "★ " + n + " 출현!"; fateFlashUntil = DateTime.Now.AddSeconds(20); };

            ApplyBounds();
        }

        // ================= 표시 / 숨김 =================
        /// <summary>호스트(플러그인)가 오버레이를 보여야 하는지 알려준다</summary>
        public void SetShown(bool v)
        {
            if (shown == v) return;
            shown = v;
            UpdateVisibility();
        }

        private void UpdateVisibility()
        {
            if (folding) return;
            bool wantMain = shown && !S.Folded;
            bool wantIcon = shown && S.Folded;
            if (wantIcon)
            {
                iconForm.PlaceAt(S.X, S.Y);
                if (!iconForm.Visible) { iconForm.Show(); }
                iconForm.Alpha = 255;
            }
            else if (iconForm.Visible) iconForm.Hide();

            if (wantMain)
            {
                if (!Visible) { Opacity = TargetOpacity(); Show(); }
            }
            else if (Visible) Hide();
        }

        private double TargetOpacity() => mouseInside ? Math.Min(1.0, S.Opacity + 0.2) : S.Opacity;

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            try { iconForm.Close(); iconForm.Dispose(); } catch { }
            try { ghost?.Close(); ghost?.Dispose(); } catch { }
        }

        private OverlaySettings S => store.Cfg.Overlay;

        // ================= 창 스타일 =================
        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x08000000 /*WS_EX_NOACTIVATE*/ | 0x00000080 /*WS_EX_TOOLWINDOW*/ | 0x00000008 /*WS_EX_TOPMOST*/;
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_MOUSEACTIVATE = 0x0021, MA_NOACTIVATE = 3;
            if (m.Msg == WM_MOUSEACTIVATE) { m.Result = (IntPtr)MA_NOACTIVATE; return; }
            base.WndProc(ref m);
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { int pref = 2; DwmSetWindowAttribute(Handle, 33 /*DWMWA_WINDOW_CORNER_PREFERENCE*/, ref pref, 4); } catch { }
        }

        // ================= 설정 반영 =================
        public void ApplySettings()
        {
            BuildFonts();
            iconLoadedFrom = null;
            ApplyBounds();
            UpdateVisibility();
            if (iconForm.Visible) { iconForm.PlaceAt(S.X, S.Y); iconForm.Render(); }
            Invalidate();
        }

        private void BuildFonts()
        {
            float sz = store.Cfg.Overlay.FontSize;
            const string face = "Malgun Gothic";
            fTitle?.Dispose(); fItem?.Dispose(); fItemStrike?.Dispose(); fSmall?.Dispose(); fSmallBold?.Dispose(); fBtn?.Dispose(); fIcon?.Dispose();
            fTitle = new Font(face, sz + 1.5f, FontStyle.Bold);
            fItem = new Font(face, sz);
            fItemStrike = new Font(face, sz, FontStyle.Strikeout);
            fSmall = new Font(face, Math.Max(7f, sz - 1.5f));
            fSmallBold = new Font(face, Math.Max(7f, sz - 1.5f), FontStyle.Bold);
            fBtn = new Font(face, Math.Max(7f, sz - 1.5f));
            fIcon = new Font("Segoe UI Symbol", 15f, FontStyle.Bold);
        }

        private void ApplyBounds()
        {
            var b = EnsureOnScreen(new Rectangle(S.X, S.Y, S.W, S.H));
            S.X = b.X; S.Y = b.Y;
            Bounds = b;
            if (!animTimer.Enabled) Opacity = TargetOpacity();
        }

        private static Rectangle EnsureOnScreen(Rectangle r)
        {
            foreach (var sc in Screen.AllScreens)
                if (sc.WorkingArea.IntersectsWith(new Rectangle(r.X, r.Y, Math.Min(r.Width, 40), 30))) return r;
            var wa = Screen.PrimaryScreen.WorkingArea;
            return new Rectangle(wa.X + 80, wa.Y + 120, r.Width, r.Height);
        }

        public void ResetPosition()
        {
            var wa = Screen.PrimaryScreen.WorkingArea;
            S.X = wa.X + 80; S.Y = wa.Y + 120; S.W = 300; S.H = 460;
            store.Save();
            ApplyBounds(); UpdateVisibility(); Invalidate();
        }

        private void SaveBounds()
        {
            S.X = Left; S.Y = Top;
            S.W = Width; S.H = Height;
            store.Save();
        }

        // ================= 접기 / 펴기 =================
        public void SetFolded(bool folded)
        {
            if (S.Folded == folded || folding) return;
            autoFoldTimer.Stop();
            S.Folded = folded;
            store.Save();

            if (!shown) { UpdateVisibility(); return; }

            if (!S.Animation)
            {
                UpdateVisibility();
                if (!folded) RestartAutoFold();
                return;
            }

            folding = true;
            autoFoldTimer.Stop();
            if (folded)
            {
                // 기존 오버레이처럼: 목록이 왼쪽 위 기준으로 작아지며 사라짐 → 아이콘이 살짝 커지며 나타남
                var snap = Snapshot();
                double a0 = Opacity;
                animTimer.Stop();
                Ghost.SetSnapshot(snap);
                Ghost.ShowFrame(S.X, S.Y, 1.0, a0);
                Hide();
                RunTween(110, e => Ghost.ShowFrame(S.X, S.Y, 1.0 - 0.8 * e, a0 * Math.Max(0, 1 - e * 1.35)), () =>
                {
                    Ghost.Hide();
                    iconForm.PlaceAt(S.X, S.Y);
                    iconForm.SetFrame(0.8f, 0);
                    iconForm.Show();
                    RunTween(100, e => iconForm.SetFrame(0.8f + 0.2f * (float)e, (byte)(255 * e)), () =>
                    {
                        iconForm.SetFrame(1f, 255);
                        folding = false; UpdateVisibility();
                    });
                });
            }
            else
            {
                // 아이콘이 작아지며 사라짐 → 목록이 왼쪽 위에서부터 커지며 나타남
                RunTween(80, e => iconForm.SetFrame(1f - 0.2f * (float)e, (byte)(255 * (1 - e))), () =>
                {
                    iconForm.Hide();
                    iconForm.SetFrame(1f, 255);
                    mouseInside = false;
                    ApplyBounds();
                    double target = TargetOpacity();
                    Ghost.SetSnapshot(Snapshot());
                    RunTween(110, e => Ghost.ShowFrame(S.X, S.Y, 0.2 + 0.8 * e, target * Math.Min(1, e * 1.35)), () =>
                    {
                        Opacity = target;
                        Show();
                        Update();
                        Ghost.Hide();
                        folding = false; UpdateVisibility(); RestartAutoFold();
                    });
                });
            }
        }

        // ---------- 접기/펴기 애니메이션 도우미 ----------
        private GhostForm ghost;
        private GhostForm Ghost => ghost ?? (ghost = new GhostForm());

        /// <summary>현재 오버레이 모습을 한 장의 이미지로 (둥근 모서리 바깥은 투명)</summary>
        private Bitmap Snapshot()
        {
            int w = Math.Max(1, Width), h = Math.Max(1, Height);
            var saved = mouse; mouse = new Point(-1, -1);
            var flat = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(flat)) OnPaint(new PaintEventArgs(g, new Rectangle(0, 0, w, h)));
            mouse = saved;
            var round = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(round))
            using (var tb = new TextureBrush(flat))
            using (var path = RoundPath(new Rectangle(0, 0, w, h), 8))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.FillPath(tb, path);
            }
            flat.Dispose();
            return round;
        }

        /// <summary>duration(ms) 동안 0→1 (ease-out) 진행값으로 frame 호출 후 done</summary>
        private void RunTween(int durationMs, Action<double> frame, Action done)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var t = new Timer { Interval = 10 };
            bool finished = false;
            void Step()
            {
                if (finished) return;
                double p = Math.Min(1.0, sw.ElapsedMilliseconds / (double)durationMs);
                double e = 1 - Math.Pow(1 - p, 3);
                try { frame(e); } catch { }
                if (p >= 1.0)
                {
                    finished = true; t.Stop(); t.Dispose();
                    try { done?.Invoke(); } catch { folding = false; UpdateVisibility(); }
                }
            }
            t.Tick += (o, ev) => Step();
            Step();
            if (!finished) t.Start();
        }

        /// <summary>Opacity 를 target 으로 부드럽게 이동</summary>
        private void Animate(double target, double step, Action done)
        {
            animTarget = target; animDone = done; animStep = step;
            if (!animTimer.Enabled) animTimer.Start();
        }

        private void AnimStep()
        {
            double o = Opacity;
            if (Math.Abs(o - animTarget) <= animStep) { Opacity = animTarget; animTimer.Stop(); var d = animDone; animDone = null; d?.Invoke(); return; }
            Opacity = o + (animTarget > o ? animStep : -animStep);
        }

        /// <summary>마우스 진입/이탈 시 투명도를 부드럽게 변경</summary>
        private void FadeToHover()
        {
            if (folding || drag == Drag.Slider) return;
            Animate(TargetOpacity(), 0.04, null);
        }

        private void RestartAutoFold()
        {
            autoFoldTimer.Stop();
            if (S.AutoFold && !S.Folded && !mouseInside)
            {
                autoFoldTimer.Interval = Math.Max(1, S.AutoFoldSec) * 1000;
                autoFoldTimer.Start();
            }
        }

        private void OnTick()
        {
            bool flashing = DateTime.Now < fateFlashUntil.AddSeconds(1) || fate.Active.Values.Any(f => f.IsNew) || (alarms != null && alarms.AnyRinging);
            if (alarmPanelVisible && Visible && !flashing) Invalidate(); // 남은 시간 갱신
            else if (S.ShowEt && Visible && !flashing && EorzeaTime.Format(DateTime.Now) != lastEtText) Invalidate(); // ET 분 바뀜
            if (flashing || DateTime.Now.Second == 0)
            {
                if (Visible) Invalidate();
                if (iconForm.Visible && !folding) iconForm.Render();
            }
        }

        public void FlashIconNow()
        {
            if (iconForm.Visible && !folding) iconForm.Render();
        }

        // ================= 그리기 =================
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(CBg);
            hits.Clear();

            g.SmoothingMode = SmoothingMode.AntiAlias;
            int w = ClientSize.Width, h = ClientSize.Height;

            // --- 헤더 ---
            foldBtnRect = new Rectangle(Pad, 5, 26, 18);
            sliderRect = new Rectangle(w - Pad - 80, 5, 80, 18);
            bool sliderHot = sliderRect.Contains(mouse) || drag == Drag.Slider;
            int sa = sliderHot ? 255 : 90;
            int ty = sliderRect.Y + sliderRect.Height / 2;
            int thumbX = sliderRect.X + 5 + (int)((sliderRect.Width - 10) * ((S.Opacity - 0.1) / 0.9));

            // --- 목록 ---
            // 알람 칸 높이 먼저 계산 (목록은 그만큼 줄어듦)
            var alarmViews = alarms?.Views() ?? new List<AlarmView>();
            int availH = h - HeaderH - FooterH - 4;
            int alarmShown, alarmH = AlarmPanelHeight(alarmViews, availH, out alarmShown);
            alarmPanelVisible = alarmH > 0;
            listRect = new Rectangle(Pad, HeaderH + 2, w - Pad * 2, availH - (alarmH > 0 ? alarmH + 6 : 0));
            int maxScroll = Math.Max(0, contentH - listRect.Height);
            if (scroll > maxScroll) scroll = maxScroll;
            if (scroll < 0) scroll = 0;

            var state = g.Save();
            g.SetClip(listRect);
            int innerW = listRect.Width; // 좌우 여백 동일 (스크롤바는 오른쪽 바깥 여백에 그림)
            int y = listRect.Y - scroll;
            int startY = y;
            y = DrawContent(g, listRect.X, y, innerW);
            contentH = y - startY;
            g.Restore(state);
            // TextRenderer 는 클립을 무시하므로 목록 밖으로 넘친 부분을 덮는다
            using (var b = new SolidBrush(CBg))
            {
                g.FillRectangle(b, 0, listRect.Bottom, w, h - listRect.Bottom);
                g.FillRectangle(b, 0, 0, w, listRect.Top);
            }
            DrawButton(g, foldBtnRect, "－", fSmallBold, Color.FromArgb(68, 68, 68), CText);
            using (var p = new Pen(Color.FromArgb(sa, 90, 90, 90), 4)) g.DrawLine(p, sliderRect.X + 5, ty, sliderRect.Right - 5, ty);
            using (var b = new SolidBrush(Color.FromArgb(sa, CGold))) g.FillEllipse(b, thumbX - 6, ty - 6, 12, 12);
            bool flashOn = DateTime.Now < fateFlashUntil && DateTime.Now.Millisecond < 500;
            if (!flashOn && S.ShowEt && !(DateTime.Now < fateFlashUntil))
            {
                lastEtText = EorzeaTime.Format(DateTime.Now);
                TextRenderer.DrawText(g, "ET " + lastEtText, fSmall, new Rectangle(foldBtnRect.Right + 6, 4, sliderRect.X - foldBtnRect.Right - 8, 20),
                    Color.FromArgb(170, 190, 220), TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
            }
            if (flashOn)
                TextRenderer.DrawText(g, flashText, fSmallBold, new Rectangle(foldBtnRect.Right + 6, 4, sliderRect.X - foldBtnRect.Right - 8, 20), COrange,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis);

            // 스크롤바
            scrollThumb = Rectangle.Empty;
            if (contentH > listRect.Height)
            {
                int trackH = listRect.Height;
                int thumbH = Math.Max(24, trackH * listRect.Height / contentH);
                int thumbY = listRect.Y + (int)((trackH - thumbH) * (scroll / (double)Math.Max(1, contentH - listRect.Height)));
                scrollThumb = new Rectangle(listRect.Right + 2, thumbY, 4, thumbH);
                if (mouseInside || drag == Drag.ScrollBar)
                    using (var b = new SolidBrush(Color.FromArgb(110, 255, 255, 255))) FillRound(g, b, scrollThumb, 2);
            }

            // --- 알람 칸 ---
            if (alarmH > 0) DrawAlarmPanel(g, new Rectangle(Pad, listRect.Bottom + 6, w - Pad * 2, alarmH), alarmViews, alarmShown);

            // --- 푸터 ---
            int fy = h - FooterH;
            using (var p = new Pen(Color.FromArgb(85, 85, 85))) g.DrawLine(p, Pad, fy, w - Pad, fy);
            string status = "FF Todo v" + Updater.Current;
            if (fate.Active.Count > 0 && store.Cfg.Fate.Enabled) status += "  ·  돌발 " + fate.Active.Count;
            TextRenderer.DrawText(g, status, fSmall, new Rectangle(Pad + 2, fy + 2, w / 2, FooterH - 4), CMuted, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            int sbW = IconButtonWidth("목록 수정", fBtn);
            settingsBtnRect = new Rectangle(w - Pad - Grip - sbW, fy + 6, sbW, FooterH - 11);
            DrawIconButton(g, settingsBtnRect, Icons.Gear, "목록 수정", fBtn, settingsBtnRect.Contains(mouse) ? Color.FromArgb(90, 90, 90) : Color.FromArgb(68, 68, 68), Color.FromArgb(220, 220, 220));
            hits.Add(new Hit { Rect = settingsBtnRect, Click = openSettings, Button = true });

            // 크기조절 그립
            gripRect = new Rectangle(w - Grip, h - Grip, Grip, Grip);
            if (!S.Locked)
                using (var b = new SolidBrush(Color.FromArgb(110, 110, 110)))
                    for (int i = 0; i < 3; i++) for (int j = 0; j <= i; j++)
                            g.FillRectangle(b, w - 4 - j * 4, h - 4 - (2 - i + j) * 4 + 0, 2, 2);
        }

        private Image GetIcon()
        {
            string src = S.IconPath ?? "";
            if (src == iconLoadedFrom) return iconImage;
            iconLoadedFrom = src;
            iconImage?.Dispose(); iconImage = null;
            if (string.IsNullOrWhiteSpace(src)) return null;
            try
            {
                if (src.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                {
                    int c = src.IndexOf(',');
                    var bytes = Convert.FromBase64String(src.Substring(c + 1));
                    using (var ms = new MemoryStream(bytes)) iconImage = new Bitmap(Image.FromStream(ms));
                }
                else if (File.Exists(src))
                {
                    using (var fs = File.OpenRead(src)) iconImage = new Bitmap(Image.FromStream(fs));
                }
            }
            catch { iconImage = null; }
            return iconImage;
        }

        // ---------- 콘텐츠 ----------
        private int DrawContent(Graphics g, int x, int y, int w)
        {
            var cfg = store.Cfg;
            bool any = false;

            // 돌발임무
            if (cfg.Fate.Enabled && cfg.Fate.ShowInOverlay && fate.Active.Count > 0)
            {
                y = DrawSection(g, x, y, w, "돌발임무", new[] { (fate.Active.Count + "개 진행중", COrange, Color.FromArgb(70, 40, 10)) },
                    Keys.FoldFate, false, null, null, (gg, draw, yy) => DrawFates(gg, draw, x + 10, yy, w - 20), Icons.Swords);
                any = true;
            }

            if (cfg.Todo.Daily.Count > 0)
            {
                y = DrawSection(g, x, y, w, "일일", null, Keys.FoldDaily, false, null, null,
                    (gg, draw, yy) => DrawTasks(gg, draw, x + 10, yy, w - 20, cfg.Todo.Daily, t => Keys.Daily(t)), Icons.Sun);
                any = true;
            }
            if (cfg.Todo.Weekly.Count > 0)
            {
                y = DrawSection(g, x, y, w, "주간", null, Keys.FoldWeekly, false, null, null,
                    (gg, draw, yy) => DrawTasks(gg, draw, x + 10, yy, w - 20, cfg.Todo.Weekly, t => Keys.Weekly(t)), Icons.Calendar);
                any = true;
            }

            var today = DateTime.Now;
            foreach (var grp in cfg.Todo.Groups.ToList())
            {
                var phase = Util.GetPhase(grp, today);
                if (phase == GroupPhase.Hidden) continue;
                bool hasContent = grp.Daily.Count + grp.Weekly.Count + grp.Once.Count + grp.Counters.Count > 0 || !string.IsNullOrWhiteSpace(grp.Url);
                if (!hasContent) continue;

                (string, Color, Color)[] tags;
                if (phase == GroupPhase.Expired) tags = new[] { ("기간 만료", Color.FromArgb(170, 170, 170), Color.FromArgb(80, 80, 80)) };
                else if (phase == GroupPhase.Permanent) tags = new[] { ("상시", Color.FromArgb(136, 255, 136), Color.FromArgb(0, 50, 0)) };
                else tags = new[] { (Util.DdayString(grp, today), CRed, Color.FromArgb(40, 0, 0)) };

                var gid = grp.Id;
                Action del = null;
                if (phase == GroupPhase.Expired)
                    del = () =>
                    {
                        if (MessageBox.Show(this, "'" + grp.Title + "' 그룹을 삭제하시겠습니까?", "FF Todo", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                            store.DeleteGroup(gid);
                    };

                y = DrawSection(g, x, y, w, grp.Title, tags, Keys.FoldGroup(gid), phase == GroupPhase.Expired, del, grp,
                    (gg, draw, yy) => DrawGroupBody(gg, draw, x + 10, yy, w - 20, grp));
                any = true;
            }

            if (!any)
            {
                var r = new Rectangle(x, y + 10, w, 60);
                TextRenderer.DrawText(g, "표시할 할일이 없습니다.\n[목록 수정]에서 추가하세요.", fSmall, r, CMuted, TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak);
                y += 70;
            }
            return y;
        }

        private delegate int BodyFn(Graphics g, bool draw, int y);

        private int DrawSection(Graphics g, int x, int y, int w, string title, (string text, Color fg, Color bg)[] tags,
            string foldKey, bool expired, Action onDelete, TodoGroup grp, BodyFn body, Image icon = null)
        {
            bool folded = store.IsFolded(foldKey);
            const int pad = 10;

            // 헤더 측정
            int rightW = 14; // 화살표
            var tagSizes = new List<Size>();
            if (tags != null) foreach (var t in tags) { var s = TextRenderer.MeasureText(t.text, fSmallBold); s.Width += 8; tagSizes.Add(s); rightW += s.Width + 6; }
            Rectangle delRect = Rectangle.Empty;
            if (onDelete != null) rightW += 24;
            int iconSz = icon != null ? fTitle.Height + 2 : 0;
            int iconGap = icon != null ? 6 : 0;
            int titleW = Math.Max(30, w - pad * 2 - rightW - iconSz - iconGap);
            var titleSize = TextRenderer.MeasureText(g, title, fTitle, new Size(titleW, 1000), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            int headH = Math.Max(titleSize.Height, 20);

            int bodyH = folded ? 0 : body(g, false, 0);
            int totalH = pad + headH + (folded ? 0 : 6 + bodyH) + pad;

            var box = new Rectangle(x, y, w, totalH);
            if (box.Bottom >= listRect.Top && box.Top <= listRect.Bottom)
            {
                bool hot = expired && box.Contains(mouse);
                var bg = expired && !hot ? CSectionExpired : CSection;
                using (var b = new SolidBrush(bg)) FillRound(g, b, box, 7);
                using (var p = new Pen(expired && !hot ? Color.FromArgb(55, 55, 55) : CBorder)) DrawRound(g, p, box, 7);

                var titleRect = new Rectangle(x + pad + iconSz + iconGap, y + pad, titleW, headH);
                var titleColor = expired && !hot ? Color.FromArgb(150, 130, 40) : CGold;
                if (icon != null) Icons.Draw(g, icon, new Rectangle(x + pad, y + pad - 1, iconSz, iconSz), expired && !hot ? 0.5f : 1f);
                TextRenderer.DrawText(g, title, fTitle, titleRect, titleColor, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);

                int rx = x + w - pad;
                // 화살표
                rx -= 12;
                TextRenderer.DrawText(g, folded ? "▶" : "▼", fSmall, new Rectangle(rx, y + pad, 12, 20), Color.FromArgb(170, 170, 170), TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
                rx -= 4;
                if (onDelete != null)
                {
                    rx -= 20;
                    delRect = new Rectangle(rx, y + pad + 2, 20, 16);
                    bool dh = delRect.Contains(mouse);
                    using (var b = new SolidBrush(dh ? Color.FromArgb(136, 68, 68) : Color.FromArgb(40, 20, 20))) FillRound(g, b, delRect, 3);
                    using (var p = new Pen(Color.FromArgb(136, 68, 68))) DrawRound(g, p, delRect, 3);
                    TextRenderer.DrawText(g, "X", fSmallBold, delRect, dh ? Color.White : Color.FromArgb(255, 102, 102), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    rx -= 6;
                }
                if (tags != null)
                    for (int i = tags.Length - 1; i >= 0; i--)
                    {
                        var s = tagSizes[i];
                        rx -= s.Width;
                        var tr = new Rectangle(rx, y + pad + 1, s.Width, 18);
                        using (var b = new SolidBrush(tags[i].bg)) FillRound(g, b, tr, 4);
                        TextRenderer.DrawText(g, tags[i].text, fSmallBold, tr, tags[i].fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                        rx -= 6;
                    }

                var headRect = new Rectangle(x, y, w, pad + headH + 3);
                if (delRect != Rectangle.Empty) AddHit(delRect, onDelete, true);
                AddHit(headRect, () => store.ToggleFold(foldKey), false);

                if (!folded) body(g, true, y + pad + headH + 6);
            }
            return y + totalH + 10;
        }

        private int DrawTasks(Graphics g, bool draw, int x, int y, int w, List<TaskItem> items, Func<string, string> key)
        {
            int y0 = y;
            foreach (var it in items) y += DrawTaskRow(g, draw, x, y, w, it, key(it.Text));
            return y - y0;
        }

        private int DrawTaskRow(Graphics g, bool draw, int x, int y, int w, TaskItem it, string key)
        {
            int iconW = fItem.Height + 6;
            var flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
            var sz = TextRenderer.MeasureText(g, it.Text, fItem, new Size(w - iconW - 4, 1000), flags);
            int h = Math.Max(sz.Height, fItem.Height) + 8;
            if (!draw) return h;

            var row = new Rectangle(x - 4, y, w + 8, h);
            if (row.Bottom < listRect.Top || row.Top > listRect.Bottom) return h;

            if (!it.Checkable)
            {
                TextRenderer.DrawText(g, it.Text, fItem, new Rectangle(x + iconW, y + 4, w - iconW, h - 4), Color.FromArgb(200, 200, 200), flags);
                return h;
            }

            bool done = store.IsChecked(key);
            if (row.Contains(mouse) && listRect.Contains(mouse))
                using (var b = new SolidBrush(CHover)) g.FillRectangle(b, row);
            using (var p = new Pen(Color.FromArgb(18, 255, 255, 255))) g.DrawLine(p, row.X, row.Bottom - 1, row.Right, row.Bottom - 1);

            int cb = Math.Max(12, fItem.Height - 4);
            DrawCheckBox(g, new Rectangle(x + 1, y + 4 + (fItem.Height - cb) / 2, cb, cb), done, row.Contains(mouse) && listRect.Contains(mouse));
            TextRenderer.DrawText(g, it.Text, done ? fItemStrike : fItem, new Rectangle(x + iconW + 4, y + 4, w - iconW - 4, h - 4), done ? CDone : CText, flags);
            AddHit(row, () => store.ToggleCheck(key), false);
            return h;
        }

        private int DrawSub(Graphics g, bool draw, int x, int y, string text)
        {
            int h = fSmall.Height + 6;
            if (draw)
            {
                var sz = TextRenderer.MeasureText(text, fSmall);
                TextRenderer.DrawText(g, text, fSmall, new Point(x, y + 4), Color.FromArgb(170, 170, 170));
                using (var p = new Pen(Color.FromArgb(85, 85, 85)) { DashStyle = DashStyle.Dash }) g.DrawLine(p, x, y + 3 + sz.Height, x + sz.Width, y + 3 + sz.Height);
            }
            return h + 2;
        }

        private int DrawGroupBody(Graphics g, bool draw, int x, int y, int w, TodoGroup grp)
        {
            int y0 = y;
            if (grp.Daily.Count > 0) { y += DrawSub(g, draw, x, y, "일일"); y += DrawTasks(g, draw, x, y, w, grp.Daily, t => Keys.GroupDaily(grp.Id, t)); }
            if (grp.Weekly.Count > 0) { y += DrawSub(g, draw, x, y, "주간"); y += DrawTasks(g, draw, x, y, w, grp.Weekly, t => Keys.GroupWeekly(grp.Id, t)); }
            if (grp.Once.Count > 0) { y += DrawSub(g, draw, x, y, "목표"); y += DrawTasks(g, draw, x, y, w, grp.Once, t => Keys.GroupOnce(grp.Id, t)); }
            foreach (var c in grp.Counters) y += DrawCounter(g, draw, x, y, w, grp, c);

            bool hasDate = !grp.NoDate && Util.TryParseDate(grp.End, out var end);
            bool hasUrl = !string.IsNullOrWhiteSpace(grp.Url);
            if (hasDate || hasUrl)
            {
                int fh = 26;
                if (draw)
                {
                    int fy = y + 6;
                    using (var p = new Pen(Color.FromArgb(68, 68, 68))) g.DrawLine(p, x, fy, x + w, fy);
                    int rx = x + w;
                    if (hasUrl)
                    {
                        int bwW = IconButtonWidth("WEB", fBtn);
                        var br = new Rectangle(rx - bwW, fy + 4, bwW, Math.Max(18, fBtn.Height + 6));
                        DrawIconButton(g, br, Icons.Globe, "WEB", fBtn, br.Contains(mouse) ? Color.FromArgb(51, 85, 136) : Color.FromArgb(34, 68, 102), Color.FromArgb(204, 221, 255), Color.FromArgb(68, 102, 136));
                        var url = grp.Url.Trim();
                        AddHit(br, () => OpenUrl(url), true);
                        rx = br.X - 10;
                    }
                    if (hasDate)
                    {
                        Util.TryParseDate(grp.End, out var e2);
                        string ds = "~ " + e2.ToString("yyyy.MM.dd") + " 종료";
                        var s = TextRenderer.MeasureText(ds, fSmall);
                        TextRenderer.DrawText(g, ds, fSmall, new Rectangle(rx - s.Width, fy + 4, s.Width, 18), Color.FromArgb(136, 136, 136), TextFormatFlags.VerticalCenter);
                    }
                }
                y += 6 + fh;
            }
            return y - y0;
        }

        private int DrawCounter(Graphics g, bool draw, int x, int y, int w, TodoGroup grp, CounterDef c)
        {
            string key = Keys.Counter(grp.Id, c.Id);
            int cur = store.GetCount(key);
            int target = c.Target;
            int pct = target > 0 ? Math.Max(0, Math.Min(100, (int)Math.Floor(cur * 100.0 / target))) : 0;
            bool done = target > 0 && cur >= target;
            bool showBar = store.Cfg.Overlay.ShowProgress && target > 0;

            string val = cur + " / " + target;
            string pctS = showBar ? " (" + pct + "%)" : "";
            var valSz = TextRenderer.MeasureText(val + pctS, fSmallBold);
            int labelW = Math.Max(30, w - 12 - valSz.Width - 6);
            var labelSz = TextRenderer.MeasureText(g, c.Label, fSmall, new Size(labelW, 1000), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            int line1 = Math.Max(labelSz.Height, valSz.Height);
            int btnH = 20;
            int h = 6 + line1 + (showBar ? 8 : 2) + 4 + btnH + 6;
            int top = y + 6;
            if (!draw) return h + 6;

            var box = new Rectangle(x, top, w, h);
            if (box.Bottom < listRect.Top || box.Top > listRect.Bottom) return h + 6;

            using (var b = new SolidBrush(done ? Color.FromArgb(20, 20, 20) : Color.FromArgb(28, 28, 30))) FillRound(g, b, box, 4);
            using (var p = new Pen(Color.FromArgb(68, 68, 68))) DrawRound(g, p, box, 4);

            int ix = x + 6, iy = top + 6;
            TextRenderer.DrawText(g, c.Label, done ? fItemStrikeSmall : fSmall, new Rectangle(ix, iy, labelW, line1), done ? Color.FromArgb(136, 136, 136) : CText, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            var vr = new Rectangle(x + w - 6 - valSz.Width, iy, valSz.Width, line1);
            TextRenderer.DrawText(g, val, fSmallBold, new Point(vr.X, vr.Y), done ? CGreen : CBlue);
            if (pctS.Length > 0)
            {
                var vs = TextRenderer.MeasureText(val, fSmallBold);
                TextRenderer.DrawText(g, pctS, fSmall, new Point(vr.X + vs.Width - 6, vr.Y), Color.FromArgb(170, 170, 170));
            }
            iy += line1 + 2;
            if (showBar)
            {
                var bar = new Rectangle(ix, iy + 1, w - 12, 4);
                using (var b = new SolidBrush(Color.FromArgb(10, 10, 10))) g.FillRectangle(b, bar);
                using (var b = new SolidBrush(CGreen)) g.FillRectangle(b, bar.X, bar.Y, bar.Width * pct / 100, bar.Height);
                iy += 8;
            }
            iy += 4;

            // 버튼 (오른쪽 정렬)
            int bx = x + w - 6;
            foreach (var step in c.ParseSteps().Reverse())
            {
                string t = (step > 0 ? "+" : "") + step;
                var s = TextRenderer.MeasureText(t, fBtn);
                int bw = Math.Max(30, s.Width + 10);
                bx -= bw;
                var br = new Rectangle(bx, iy, bw, btnH);
                bool hot = br.Contains(mouse) && listRect.Contains(mouse);
                if (step < 0) DrawButton(g, br, t, fBtn, hot ? Color.FromArgb(90, 50, 50) : Color.FromArgb(68, 34, 34), Color.FromArgb(255, 187, 170), Color.FromArgb(102, 68, 68));
                else DrawButton(g, br, t, fBtn, hot ? Color.FromArgb(68, 68, 85) : Color.FromArgb(51, 51, 68), Color.FromArgb(204, 221, 255), Color.FromArgb(85, 85, 102));
                int st = step;
                AddHit(br, () => store.AddCount(key, st), true);
                bx -= 4;
            }
            return h + 6;
        }

        private Font fItemStrikeSmallCache;
        private Font fItemStrikeSmall
        {
            get
            {
                if (fItemStrikeSmallCache == null || fItemStrikeSmallCache.Size != fSmall.Size)
                {
                    fItemStrikeSmallCache?.Dispose();
                    fItemStrikeSmallCache = new Font(fSmall, FontStyle.Strikeout);
                }
                return fItemStrikeSmallCache;
            }
        }

        private int DrawFates(Graphics g, bool draw, int x, int y, int w)
        {
            int y0 = y;
            int rowH = fSmall.Height + 8;
            foreach (var f in fate.Snapshot())
            {
                if (draw)
                {
                    var row = new Rectangle(x, y, w, rowH);
                    if (row.Bottom >= listRect.Top && row.Top <= listRect.Bottom)
                    {
                        bool isNew = f.IsNew;
                        var col = isNew ? COrange : CText;
                        int bw = Math.Max(24, Math.Min(70, w / 4));
                        string label = (isNew ? "NEW  " : "") + f.Name + (f.Level > 0 ? "  Lv" + f.Level : "");
                        TextRenderer.DrawText(g, label, isNew ? fSmallBold : fSmall, new Rectangle(x, y + 2, w - bw - 48, rowH - 4), col, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                        var bar = new Rectangle(x + w - bw - 40, y + rowH / 2 - 2, bw, 4);
                        using (var b = new SolidBrush(Color.FromArgb(10, 10, 10))) g.FillRectangle(b, bar);
                        using (var b = new SolidBrush(COrange)) g.FillRectangle(b, bar.X, bar.Y, bar.Width * f.Progress / 100, bar.Height);
                        TextRenderer.DrawText(g, f.Progress + "%", fSmall, new Rectangle(x + w - 36, y, 36, rowH), CMuted, TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
                    }
                }
                y += rowH;
            }
            return y - y0;
        }

        // ---------- 그리기 도우미 ----------
        private void AddHit(Rectangle r, Action a, bool button)
        {
            if (a == null) return;
            var vis = Rectangle.Intersect(r, listRect);
            if (vis.Width <= 0 || vis.Height <= 0) return;
            hits.Add(new Hit { Rect = vis, Click = a, Button = button });
        }

        // ---- 실제 글자 픽셀(잉크) 범위 측정: 한글 폰트의 위쪽 여백 때문에 생기는 쏠림 보정 ----
        private readonly Dictionary<string, Rectangle> inkCache = new Dictionary<string, Rectangle>();

        /// <summary>TextRenderer 로 (0,0)에 그렸을 때 실제로 칠해지는 영역</summary>
        private Rectangle InkBounds(string text, Font f)
        {
            string key = f.Name + "|" + f.Size + "|" + f.Style + "|" + text;
            if (inkCache.TryGetValue(key, out var r)) return r;
            var sz = TextRenderer.MeasureText(text, f, Size.Empty, TextFormatFlags.NoPadding);
            int w = sz.Width + 8, h = sz.Height + 8;
            using (var bmp = new Bitmap(w, h))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.White);
                    TextRenderer.DrawText(g, text, f, new Point(4, 4), Color.Black, Color.White, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                }
                int x0 = w, y0 = h, x1 = -1, y1 = -1;
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                        if (bmp.GetPixel(x, y).R < 200) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
                r = x1 < 0 ? new Rectangle(0, 0, sz.Width, sz.Height) : new Rectangle(x0 - 4, y0 - 4, x1 - x0 + 1, y1 - y0 + 1);
            }
            inkCache[key] = r;
            return r;
        }

        private const int IconBtnPadX = 8, IconBtnGap = 5;

        private int IconSizeFor(Font f) => f.Height - 2;

        // ================= 알람 칸 =================
        private int AlarmRowH => fSmall.Height + 12;
        private int AlarmToggleH => fSmall.Height + 4;

        private bool AlarmCanToggle(int count) => count > store.Cfg.AlarmPanelCount || store.Cfg.AlarmPanelExpanded;

        private int AlarmPanelHeight(List<AlarmView> views, int availH, out int shown)
        {
            shown = 0;
            if (views.Count == 0) return 0;
            var cfg = store.Cfg;
            int toggle = AlarmCanToggle(views.Count) ? AlarmToggleH : 0;
            int want = cfg.AlarmPanelExpanded ? views.Count : Math.Min(views.Count, cfg.AlarmPanelCount);
            int maxRows = Math.Max(1, (int)((availH * 0.6 - toggle - 8) / AlarmRowH));
            shown = Math.Max(1, Math.Min(want, maxRows));
            return 4 + shown * AlarmRowH + toggle + 4;
        }

        private void DrawAlarmPanel(Graphics g, Rectangle box, List<AlarmView> views, int shown)
        {
            var cfg = store.Cfg;
            using (var b = new SolidBrush(CSection)) FillRound(g, b, box, 7);
            using (var p = new Pen(CBorder)) DrawRound(g, p, box, 7);

            int ry = box.Y + 4;
            for (int i = 0; i < shown && i < views.Count; i++, ry += AlarmRowH)
                DrawAlarmRow(g, new Rectangle(box.X + 6, ry, box.Width - 12, AlarmRowH), views[i]);

            if (AlarmCanToggle(views.Count))
            {
                var tr = new Rectangle(box.X + 6, ry, box.Width - 12, AlarmToggleH);
                int hidden = views.Count - shown;
                string t = cfg.AlarmPanelExpanded ? "▲ 접기" : "▼ " + hidden + "개 더 보기";
                bool hot = tr.Contains(mouse);
                TextRenderer.DrawText(g, t, fSmall, tr, hot ? Color.White : Color.FromArgb(150, 150, 150),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                hits.Add(new Hit { Rect = tr, Click = () => { cfg.AlarmPanelExpanded = !cfg.AlarmPanelExpanded; store.Save(); Invalidate(); }, Button = true });
            }
        }

        private void DrawAlarmRow(Graphics g, Rectangle r, AlarmView v)
        {
            var a = v.Def;
            bool timer = a.Kind == AlarmDef.KindTimer;
            bool blink = v.Ringing && DateTime.Now.Millisecond < 500;
            if (v.Ringing)
                using (var b = new SolidBrush(blink ? Color.FromArgb(110, 70, 20) : Color.FromArgb(70, 45, 15))) FillRound(g, b, Rectangle.Inflate(r, 0, -1), 4);
            else if (r.Contains(mouse))
                using (var b = new SolidBrush(CHover)) FillRound(g, b, Rectangle.Inflate(r, 0, -1), 4);

            int isz = fSmall.Height + 2;
            var icon = v.Ringing ? Icons.Get("bell") : timer ? Icons.Get("stopwatch") : Icons.Get("alarm");
            Icons.Draw(g, icon, new Rectangle(r.X + 4, r.Y + (r.Height - isz) / 2, isz, isz));
            int rx = r.Right - 4;
            var vc = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;

            if (v.Ringing)
            {
                var bw = IconlessButtonWidth("끄기");
                var br = new Rectangle(rx - bw, r.Y + 3, bw, r.Height - 6);
                DrawButton(g, br, "끄기", fBtn, br.Contains(mouse) ? Color.FromArgb(200, 120, 40) : Color.FromArgb(160, 90, 30), Color.White, Color.FromArgb(220, 140, 60));
                string id = a.Id;
                hits.Add(new Hit { Rect = br, Click = () => alarms.StopRinging(id), Button = true });
                hits.Add(new Hit { Rect = r, Click = () => alarms.StopRinging(id) });
                rx = br.X - 6;
            }

            string right; Color rightColor = CMuted; Font rightFont = fSmall;
            if (timer)
            {
                right = a.UseEt ? "ET " + AlarmEngine.FormatSpan(EorzeaTime.EtFromReal(v.TimerRemaining), true)
                                : AlarmEngine.FormatSpan(v.TimerRemaining, true);
                rightColor = v.TimerRunning ? CBlue : Color.FromArgb(150, 150, 150);
                rightFont = fSmallBold;
                if (!v.Ringing)
                {
                    // ⟲ 초기화, ▶/❚❚ 시작/일시정지
                    int bs = r.Height - 6;
                    var rr = new Rectangle(rx - bs, r.Y + 3, bs, bs);
                    var pr = new Rectangle(rr.X - bs - 3, r.Y + 3, bs, bs);
                    string id = a.Id; bool running = v.TimerRunning;
                    DrawGlyphButton(g, pr, running ? 1 : 0);
                    DrawGlyphButton(g, rr, 2);
                    hits.Add(new Hit { Rect = pr, Click = () => { if (running) alarms.TimerPause(id); else alarms.TimerStart(id); }, Button = true });
                    hits.Add(new Hit { Rect = rr, Click = () => alarms.TimerReset(id), Button = true });
                    rx = pr.X - 6;
                }
            }
            else
            {
                if (v.When == DateTime.MaxValue) right = "";
                else
                {
                    var now = DateTime.Now;
                    string when = a.UseEt ? "ET " + (AlarmEngine.TryParseTime(a.Time, out var et12) ? TimeInput.Format12(et12) : a.Time)
                                : v.When.Date == now.Date ? TimeInput.Format12(v.When.TimeOfDay)
                                : v.When.Date == now.Date.AddDays(1) ? "내일 " + TimeInput.Format12(v.When.TimeOfDay)
                                : "일월화수목금토"[(int)v.When.DayOfWeek] + " " + TimeInput.Format12(v.When.TimeOfDay);
                    right = v.Ringing ? when : when + " · " + AlarmEngine.FormatSpan(v.When - now, false);
                }
            }
            if (right.Length > 0)
            {
                int rw = TextRenderer.MeasureText(right, rightFont, Size.Empty, TextFormatFlags.NoPadding).Width + 2;
                TextRenderer.DrawText(g, right, rightFont, new Rectangle(rx - rw, r.Y, rw, r.Height), rightColor, vc | TextFormatFlags.NoPadding | TextFormatFlags.Right);
                rx -= rw + 8;
            }
            int nx = r.X + 4 + isz + 6;
            TextRenderer.DrawText(g, a.Name, fSmall, new Rectangle(nx, r.Y, Math.Max(10, rx - nx), r.Height),
                v.Ringing ? Color.White : CText, vc | TextFormatFlags.EndEllipsis);
        }

        private int IconlessButtonWidth(string text) => TextRenderer.MeasureText(text, fBtn, Size.Empty, TextFormatFlags.NoPadding).Width + 16;

        /// <summary>0 = ▶, 1 = ❚❚, 2 = ⟲ (도형으로 직접 그림)</summary>
        private void DrawGlyphButton(Graphics g, Rectangle r, int kind)
        {
            bool hot = r.Contains(mouse);
            using (var b = new SolidBrush(hot ? Color.FromArgb(80, 80, 92) : Color.FromArgb(52, 52, 62))) FillRound(g, b, r, 3);
            using (var p = new Pen(Color.FromArgb(90, 90, 104))) DrawRound(g, p, r, 3);
            var sm = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f, u = r.Height / 2f;
            var col = Color.FromArgb(215, 225, 255);
            using (var br = new SolidBrush(col))
            using (var pen = new Pen(col, Math.Max(1.4f, u / 4.5f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                if (kind == 0)
                    g.FillPolygon(br, new[] { new PointF(cx - u * 0.35f, cy - u * 0.5f), new PointF(cx - u * 0.35f, cy + u * 0.5f), new PointF(cx + u * 0.5f, cy) });
                else if (kind == 1)
                {
                    float bw = u * 0.28f, bh = u * 1.0f;
                    g.FillRectangle(br, cx - u * 0.4f, cy - bh / 2, bw, bh);
                    g.FillRectangle(br, cx + u * 0.12f, cy - bh / 2, bw, bh);
                }
                else
                {
                    float rad = u * 0.5f;
                    g.DrawArc(pen, cx - rad, cy - rad, rad * 2, rad * 2, -60, 290);
                    // 화살촉
                    float ax = cx + rad * (float)Math.Cos(-60 * Math.PI / 180), ay = cy + rad * (float)Math.Sin(-60 * Math.PI / 180);
                    g.FillPolygon(br, new[] { new PointF(ax + u * 0.28f, ay - u * 0.02f), new PointF(ax - u * 0.12f, ay - u * 0.3f), new PointF(ax - u * 0.08f, ay + u * 0.2f) });
                }
            }
            g.SmoothingMode = sm;
        }

        private int IconButtonWidth(string text, Font f)
            => IconBtnPadX + IconSizeFor(f) + IconBtnGap + InkBounds(text, f).Width + IconBtnPadX;

        /// <summary>왼쪽에 컬러 이모지 아이콘이 붙은 버튼 (좌우 여백 동일, 글자 실제 모양 기준 세로 가운데)</summary>
        private void DrawIconButton(Graphics g, Rectangle r, Image icon, string text, Font f, Color bg, Color fg, Color? border = null)
        {
            using (var b = new SolidBrush(bg)) FillRound(g, b, r, 3);
            using (var p = new Pen(border ?? Color.FromArgb(102, 102, 102))) DrawRound(g, p, r, 3);
            var ink = InkBounds(text, f);
            int isz = Math.Min(IconSizeFor(f), r.Height - 6);
            int total = isz + IconBtnGap + ink.Width;
            int sx = r.X + (r.Width - total) / 2;
            int cy2 = r.Y * 2 + r.Height; // 가운데 y * 2 (반올림 오차 줄이기)
            Icons.Draw(g, icon, new Rectangle(sx, (cy2 - isz) / 2, isz, isz));
            int tx = sx + isz + IconBtnGap - ink.X;
            int ty = (cy2 - ink.Height) / 2 - ink.Y;
            TextRenderer.DrawText(g, text, f, new Point(tx, ty), fg, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }

        /// <summary>둥근 체크박스 (체크 시 초록 배경 + 흰 체크 표시)</summary>
        private static void DrawCheckBox(Graphics g, Rectangle r, bool on, bool hot)
        {
            var sm = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int rad = Math.Max(2, r.Width / 5);
            if (on)
            {
                using (var b = new SolidBrush(hot ? Color.FromArgb(96, 196, 100) : CGreen)) FillRound(g, b, r, rad);
                float w = r.Width, h = r.Height;
                using (var p = new Pen(Color.White, Math.Max(1.6f, w / 7f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    g.DrawLines(p, new[]
                    {
                        new PointF(r.X + w * 0.24f, r.Y + h * 0.53f),
                        new PointF(r.X + w * 0.43f, r.Y + h * 0.71f),
                        new PointF(r.X + w * 0.77f, r.Y + h * 0.32f),
                    });
            }
            else
            {
                using (var b = new SolidBrush(Color.FromArgb(hot ? 50 : 30, 255, 255, 255))) FillRound(g, b, r, rad);
                using (var p = new Pen(hot ? Color.FromArgb(210, 210, 210) : Color.FromArgb(150, 150, 150), 1.4f))
                using (var path = RoundPath(new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1), rad)) g.DrawPath(p, path);
            }
            g.SmoothingMode = sm;
        }

        private void DrawButton(Graphics g, Rectangle r, string text, Font f, Color bg, Color fg, Color? border = null)
        {
            using (var b = new SolidBrush(bg)) FillRound(g, b, r, 3);
            using (var p = new Pen(border ?? Color.FromArgb(102, 102, 102))) DrawRound(g, p, r, 3);
            TextRenderer.DrawText(g, text, f, r, fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        private static GraphicsPath RoundPath(Rectangle r, int rad)
        {
            var p = new GraphicsPath();
            int d = rad * 2;
            if (d <= 0 || r.Width < d || r.Height < d) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
        private static void FillRound(Graphics g, Brush b, Rectangle r, int rad) { using (var p = RoundPath(r, rad)) g.FillPath(b, p); }
        private static void DrawRound(Graphics g, Pen pen, Rectangle r, int rad) { using (var p = RoundPath(new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1), rad)) g.DrawPath(pen, p); }

        private void OpenUrl(string url)
        {
            try
            {
                if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    url = "https://" + url;
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex) { MessageBox.Show(this, "링크를 열 수 없습니다.\n" + ex.Message, "FF Todo"); }
        }

        // ================= 마우스 =================
        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            if (mouseInside) return;
            mouseInside = true;
            autoFoldTimer.Stop();
            FadeToHover();
            InvalidateIfHoverChanged(true);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (drag != Drag.None) return;
            HandleLeave();
        }

        private void HandleLeave()
        {
            if (!mouseInside) return;
            mouseInside = false;
            mouse = new Point(-1, -1);
            FadeToHover();
            RestartAutoFold();
            InvalidateIfHoverChanged(true);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            dragStartScreen = Cursor.Position; dragStartLoc = Location; dragStartSize = Size; dragStartScroll = scroll;
            Capture = true;

            if (sliderRect.Contains(e.Location)) { drag = Drag.Slider; animTimer.Stop(); UpdateSlider(e.X); return; }
            if (!S.Locked && gripRect.Contains(e.Location)) { drag = Drag.Resize; return; }
            if (scrollThumb != Rectangle.Empty && new Rectangle(scrollThumb.X - 4, scrollThumb.Y, scrollThumb.Width + 8, scrollThumb.Height).Contains(e.Location)) { drag = Drag.ScrollBar; return; }
            if (foldBtnRect.Contains(e.Location)) { pressedHit = new Hit { Rect = foldBtnRect, Click = () => SetFolded(true) }; return; }

            pressedHit = hits.LastOrDefault(h => h.Button && h.Rect.Contains(e.Location)) ?? hits.LastOrDefault(h => h.Rect.Contains(e.Location));
            if (pressedHit == null && !S.Locked && !listRect.Contains(e.Location)) drag = Drag.Move;
            else if (pressedHit == null && !S.Locked && e.Y < HeaderH) drag = Drag.Move;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            mouse = e.Location;
            if (!mouseInside && drag == Drag.None && ClientRectangle.Contains(e.Location)) OnMouseEnter(EventArgs.Empty);
            var cur = Cursor.Position;
            int dx = cur.X - dragStartScreen.X, dy = cur.Y - dragStartScreen.Y;
            switch (drag)
            {
                case Drag.Move:
                    Location = new Point(dragStartLoc.X + dx, dragStartLoc.Y + dy);
                    return;
                case Drag.Resize:
                    var ns = new Size(Math.Max(180, dragStartSize.Width + dx), Math.Max(140, dragStartSize.Height + dy));
                    if (ns != Size) Size = ns;
                    return;
                case Drag.Slider:
                    UpdateSlider(e.X);
                    return;
                case Drag.ScrollBar:
                    if (contentH > listRect.Height)
                    {
                        int thumbH = scrollThumb.Height;
                        double ratio = (contentH - listRect.Height) / (double)Math.Max(1, listRect.Height - thumbH);
                        scroll = dragStartScroll + (int)(dy * ratio);
                        Invalidate();
                    }
                    return;
            }
            var c = (!S.Locked && gripRect.Contains(e.Location)) ? Cursors.SizeNWSE
                   : (hits.Any(h => h.Rect.Contains(e.Location)) || foldBtnRect.Contains(e.Location)) ? Cursors.Hand
                   : Cursors.Default;
            if (Cursor != c) Cursor = c;
            InvalidateIfHoverChanged(false);
        }

        /// <summary>마우스 아래 대상이 바뀌었을 때만 다시 그린다 (불필요한 전체 다시그리기 방지)</summary>
        private void InvalidateIfHoverChanged(bool force)
        {
            var hr = Rectangle.Empty;
            if (foldBtnRect.Contains(mouse)) hr = foldBtnRect;
            else
            {
                var h = hits.LastOrDefault(x => x.Button && x.Rect.Contains(mouse)) ?? hits.LastOrDefault(x => x.Rect.Contains(mouse));
                if (h != null) hr = h.Rect;
            }
            bool sh = sliderRect.Contains(mouse);
            if (force || hr != lastHoverRect || sh != lastSliderHot || mouseInside != lastInside)
            {
                lastHoverRect = hr; lastSliderHot = sh; lastInside = mouseInside;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            Capture = false;
            var d = drag; drag = Drag.None;
            bool outside = !ClientRectangle.Contains(PointToClient(Cursor.Position));
            switch (d)
            {
                case Drag.Move:
                case Drag.Resize:
                    SaveBounds(); break;
                case Drag.Slider:
                    store.Save(); break;
                case Drag.ScrollBar:
                    break;
                default:
                    var ph = pressedHit; pressedHit = null;
                    if (ph != null && ph.Rect.Contains(e.Location)) ph.Click();
                    break;
            }
            if (d != Drag.None) { if (outside) HandleLeave(); else InvalidateIfHoverChanged(true); }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            scroll -= e.Delta / 120 * (fItem.Height * 3);
            Invalidate();
        }

        private void UpdateSlider(int mx)
        {
            double pct = (mx - sliderRect.X - 5) / (double)Math.Max(1, sliderRect.Width - 10);
            pct = Math.Max(0, Math.Min(1, pct));
            S.Opacity = 0.1 + pct * 0.9;
            Opacity = S.Opacity;
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                autoFoldTimer.Dispose(); tickTimer.Dispose(); animTimer.Dispose();
                iconImage?.Dispose();
                fTitle?.Dispose(); fItem?.Dispose(); fItemStrike?.Dispose(); fSmall?.Dispose(); fSmallBold?.Dispose(); fBtn?.Dispose(); fIcon?.Dispose();
                fItemStrikeSmallCache?.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}



