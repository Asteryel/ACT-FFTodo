using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace FFTodo
{
    /// <summary>
    /// 기존 HTML 오버레이와 같은 Windows 컬러 이모지(Segoe UI Emoji)를 미리 PNG 로 렌더링해 내장한 아이콘.
    /// (WinForms 텍스트 렌더링은 컬러 이모지를 그리지 못하므로 이미지로 사용)
    /// </summary>
    public static class Icons
    {
        private static readonly Dictionary<string, Image> cache = new Dictionary<string, Image>();

        public static Image Get(string name)
        {
            if (cache.TryGetValue(name, out var img)) return img;
            try
            {
                var s = typeof(Icons).Assembly.GetManifestResourceStream("FFTodo.emoji." + name + ".png");
                img = s == null ? null : new Bitmap(s);
            }
            catch { img = null; }
            cache[name] = img;
            return img;
        }

        public static Image Sun => Get("sun");
        public static Image Calendar => Get("calendar");
        public static Image Gear => Get("gear");
        public static Image Globe => Get("globe");
        public static Image Memo => Get("memo");
        public static Image Swords => Get("swords");
        public static Image Star => Get("star");

        public static void Draw(Graphics g, Image img, Rectangle r, float alpha = 1f)
        {
            if (img == null) return;
            var im = g.InterpolationMode; var pm = g.PixelOffsetMode;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            if (alpha >= 0.999f) g.DrawImage(img, r);
            else
            {
                using (var ia = new ImageAttributes())
                {
                    var cm = new ColorMatrix { Matrix33 = alpha };
                    ia.SetColorMatrix(cm);
                    g.DrawImage(img, r, 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, ia);
                }
            }
            g.InterpolationMode = im; g.PixelOffsetMode = pm;
        }
    }
}
