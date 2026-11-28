using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace FFTodo
{
    /// <summary>
    /// 접기/펴기 애니메이션 전용 창. 오버레이를 한 번 찍어 둔 이미지를 크기·투명도만 바꿔 가며 보여 준다.
    /// 마우스 클릭은 통과(WS_EX_TRANSPARENT)하고, 애니메이션 중(약 0.1초)에만 화면에 나타난다.
    /// </summary>
    public class GhostForm : IconForm
    {
        private Bitmap snapshot;

        public GhostForm()
        {
            GetImage = () => null; GetIconSize = () => 1; GetHighlight = () => false;
        }

        protected override System.Windows.Forms.CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x00000020; // WS_EX_TRANSPARENT: 클릭 통과
                return cp;
            }
        }

        public void SetSnapshot(Bitmap bmp)
        {
            snapshot?.Dispose();
            snapshot = bmp;
        }

        /// <summary>(x,y) 를 좌상단 기준으로 scale 배율, alpha(0~1) 로 한 프레임 표시</summary>
        public void ShowFrame(int x, int y, double scale, double alpha)
        {
            if (snapshot == null) return;
            int w = Math.Max(1, (int)Math.Round(snapshot.Width * scale));
            int h = Math.Max(1, (int)Math.Round(snapshot.Height * scale));
            if (!Visible) { Bounds = new Rectangle(x, y, w, h); Show(); }
            Bounds = new Rectangle(x, y, w, h);
            using (var frame = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(frame))
                {
                    g.Clear(Color.Transparent);
                    g.InterpolationMode = InterpolationMode.Bilinear;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImage(snapshot, 0, 0, w, h);
                }
                PushBitmap(frame, (byte)Math.Max(0, Math.Min(255, Math.Round(alpha * 255))));
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { snapshot?.Dispose(); snapshot = null; }
            base.Dispose(disposing);
        }
    }
}
