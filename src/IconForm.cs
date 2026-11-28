using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FFTodo
{
    /// <summary>
    /// 접힌 상태의 아이콘 창. UpdateLayeredWindow 로 픽셀 단위 투명도를 사용하므로
    /// 이미지의 투명한 부분은 완전히 투명하고, 그림자도 이미지 모양을 따라 작게 그려진다.
    /// (투명한 부분은 클릭도 통과)
    /// </summary>
    public class IconForm : Form
    {
        public const int ShadowPad = 4;

        public Func<Image> GetImage;
        public Func<int> GetIconSize;
        public Func<bool> GetHighlight;
        /// <summary>true 면 드래그로 이동하지 않음 (클릭은 동작)</summary>
        public Func<bool> IsLocked;
        public event Action Clicked;
        /// <summary>드래그로 옮긴 뒤 아이콘 좌상단의 화면 좌표</summary>
        public event Action<Point> Moved;

        private byte alpha = 255;
        private bool dragging, moved;
        private Point downScreen, downLoc;

        public IconForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Text = "FF Todo Icon";
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x00080000 /*LAYERED*/ | 0x08000000 /*NOACTIVATE*/ | 0x00000080 /*TOOLWINDOW*/ | 0x00000008 /*TOPMOST*/;
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0021 /*WM_MOUSEACTIVATE*/) { m.Result = (IntPtr)3 /*MA_NOACTIVATE*/; return; }
            base.WndProc(ref m);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { int pref = 1 /*DONOTROUND*/; DwmSetWindowAttribute(Handle, 33, ref pref, 4); } catch { }
        }

        protected override void OnPaint(PaintEventArgs e) { }
        protected override void OnPaintBackground(PaintEventArgs e) { }

        /// <summary>아이콘 좌상단 위치</summary>
        public void PlaceAt(int x, int y)
        {
            int sz = GetIconSize();
            Bounds = new Rectangle(x - ShadowPad, y - ShadowPad, sz + ShadowPad * 2, sz + ShadowPad * 2);
        }

        public byte Alpha
        {
            get => alpha;
            set { alpha = value; Render(); }
        }

        /// <summary>접기/펴기 애니메이션용 배율 (가운데 기준)</summary>
        public new float Scale = 1f;

        public void SetFrame(float scale, byte a)
        {
            Scale = scale; alpha = a; Render();
        }

        public void Render()
        {
            if (!IsHandleCreated || IsDisposed) return;
            int sz = GetIconSize();
            int W = sz + ShadowPad * 2;
            using (var canvas = BuildCanvas(sz, W))
            {
                if (Scale >= 0.999f) { Push(canvas); return; }
                using (var scaled = new Bitmap(W, W, PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(scaled))
                    {
                        g.Clear(Color.Transparent);
                        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        float d = W * Scale, o = (W - d) / 2f;
                        g.DrawImage(canvas, o, o, d, d);
                    }
                    Push(scaled);
                }
            }
        }

        /// <summary>임의의 비트맵을 현재 위치(Left/Top)에 픽셀 단위 투명도로 표시</summary>
        internal void PushBitmap(Bitmap bmp, byte a)
        {
            alpha = a;
            Push(bmp);
        }

        // ------------------------------------------------------------
        private Bitmap BuildCanvas(int sz, int W)
        {
            // 1) 아이콘 본체
            var icon = new Bitmap(sz, sz, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(icon))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);
                var img = GetImage();
                if (img != null)
                {
                    g.DrawImage(img, new Rectangle(0, 0, sz, sz));
                }
                else
                {
                    // 기존 오버레이 기본 아이콘: 어두운 원 + 📝
                    using (var b = new SolidBrush(Color.FromArgb(200, 0, 0, 0))) g.FillEllipse(b, 0.5f, 0.5f, sz - 1f, sz - 1f);
                    int m = (int)Math.Round(sz * 0.5);
                    if (Icons.Memo != null) g.DrawImage(Icons.Memo, new Rectangle((sz - m) / 2, (sz - m) / 2, m, m));
                }
            }

            // 2) 그림자: 아이콘 알파를 살짝 흐리게 + 아래로 1px
            var canvas = new Bitmap(W, W, PixelFormat.Format32bppArgb);
            int[] a = new int[W * W];
            var ib = icon.LockBits(new Rectangle(0, 0, sz, sz), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var ipx = new int[sz * sz];
            Marshal.Copy(ib.Scan0, ipx, 0, ipx.Length);
            icon.UnlockBits(ib);
            for (int y = 0; y < sz; y++)
                for (int x = 0; x < sz; x++)
                {
                    int dy = y + ShadowPad + 1, dx = x + ShadowPad;
                    if (dy < W) a[dy * W + dx] = (ipx[y * sz + x] >> 24) & 0xFF;
                }
            a = BoxBlur(BoxBlur(a, W, 2), W, 2);

            // 3) 합성 (일반 알파 → 나중에 premultiply)
            var px = new int[W * W];
            for (int i = 0; i < px.Length; i++) px[i] = (int)(a[i] * 0.5) << 24; // 검은 그림자
            using (var g = Graphics.FromImage(canvas))
            {
                var cb = canvas.LockBits(new Rectangle(0, 0, W, W), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                Marshal.Copy(px, 0, cb.Scan0, px.Length);
                canvas.UnlockBits(cb);
                g.CompositingMode = CompositingMode.SourceOver;
                g.DrawImageUnscaled(icon, ShadowPad, ShadowPad);
                if (GetHighlight != null && GetHighlight())
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var p = new Pen(Color.FromArgb(255, 160, 60), 2.5f))
                        g.DrawEllipse(p, ShadowPad + 1.5f, ShadowPad + 1.5f, sz - 3f, sz - 3f);
                }
            }
            icon.Dispose();
            return canvas;
        }

        private static int[] BoxBlur(int[] src, int W, int r)
        {
            var tmp = new int[src.Length];
            var dst = new int[src.Length];
            for (int y = 0; y < W; y++)
                for (int x = 0; x < W; x++)
                {
                    int s = 0, n = 0;
                    for (int k = -r; k <= r; k++) { int xx = x + k; if (xx >= 0 && xx < W) { s += src[y * W + xx]; n++; } }
                    tmp[y * W + x] = s / n;
                }
            for (int y = 0; y < W; y++)
                for (int x = 0; x < W; x++)
                {
                    int s = 0, n = 0;
                    for (int k = -r; k <= r; k++) { int yy = y + k; if (yy >= 0 && yy < W) { s += tmp[yy * W + x]; n++; } }
                    dst[y * W + x] = s / n;
                }
            return dst;
        }

        private void Push(Bitmap bmp)
        {
            int W = bmp.Width, H = bmp.Height;
            var bd = bmp.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var px = new int[W * H];
            Marshal.Copy(bd.Scan0, px, 0, px.Length);
            bmp.UnlockBits(bd);
            for (int i = 0; i < px.Length; i++)
            {
                uint c = (uint)px[i];
                uint A = c >> 24;
                if (A == 255) continue;
                uint R = ((c >> 16) & 0xFF) * A / 255, G = ((c >> 8) & 0xFF) * A / 255, B = (c & 0xFF) * A / 255;
                px[i] = (int)((A << 24) | (R << 16) | (G << 8) | B);
            }

            IntPtr screenDc = GetDC(IntPtr.Zero);
            IntPtr memDc = CreateCompatibleDC(screenDc);
            var bi = new BITMAPINFO { biSize = 40, biWidth = W, biHeight = -H, biPlanes = 1, biBitCount = 32 };
            IntPtr hBmp = CreateDIBSection(screenDc, ref bi, 0, out IntPtr bits, IntPtr.Zero, 0);
            IntPtr old = IntPtr.Zero;
            try
            {
                Marshal.Copy(px, 0, bits, px.Length);
                old = SelectObject(memDc, hBmp);
                var size = new SIZE { cx = W, cy = H };
                var src = new POINT();
                var dst = new POINT { x = Left, y = Top };
                var blend = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = alpha, AlphaFormat = 1 };
                UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, 2 /*ULW_ALPHA*/);
            }
            finally
            {
                if (old != IntPtr.Zero) SelectObject(memDc, old);
                DeleteObject(hBmp);
                DeleteDC(memDc);
                ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        // ------------------------------------------------------------ 마우스
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            dragging = true; moved = false;
            downScreen = Cursor.Position; downLoc = Location;
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Cursor = Cursors.Hand;
            if (!dragging) return;
            var c = Cursor.Position;
            int dx = c.X - downScreen.X, dy = c.Y - downScreen.Y;
            if (IsLocked != null && IsLocked()) return;
            if (!moved && (Math.Abs(dx) > 3 || Math.Abs(dy) > 3)) moved = true;
            if (moved) Location = new Point(downLoc.X + dx, downLoc.Y + dy);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!dragging) return;
            dragging = false; Capture = false;
            if (moved) Moved?.Invoke(new Point(Left + ShadowPad, Top + ShadowPad));
            else Clicked?.Invoke();
        }

        // ------------------------------------------------------------ Win32
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int x, y; }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFO
        {
            public int biSize, biWidth, biHeight; public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
            public int bmiColors;
        }
        [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hDC);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr hObject);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    }
}
