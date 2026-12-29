// The Server Host's logo, drawn in code so it is sharp at any size. Same tile and amber ring as the
// Checkup tool's logo (so the two tools look like one set), with a server stack in the middle instead of a check mark.
// The same drawing makes app.ico (see tools/MakeIcon.cs), so the window and the file icon always match.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace TvServerHost
{
    public static class Logo
    {
        public static void Draw(Graphics g, float size)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            float r = size * 0.2f;
            using (var path = RoundRect(0, 0, size, size, r))
            using (var bg = new SolidBrush(TvStyle.HeaderBack))
                g.FillPath(bg, path);

            float ring = size < 24 ? size * 0.13f : size * 0.1f;
            float rad = size * 0.33f, c = size / 2f;
            using (var pen = new Pen(TvStyle.Accent, ring))
                g.DrawEllipse(pen, c - rad, c - rad, rad * 2, rad * 2);

            // Two server units: white bars with an amber light on each.
            float bw = size * 0.36f, bh = size < 24 ? size * 0.14f : size * 0.11f, gap = size < 24 ? size * 0.06f : size * 0.05f;
            float x = c - bw / 2f, y1 = c - gap / 2f - bh, y2 = c + gap / 2f;
            using (var white = new SolidBrush(Color.White))
            using (var amber = new SolidBrush(TvStyle.Accent))
                foreach (float yy in new[] { y1, y2 })
                {
                    using (var bar = RoundRect(x, yy, bw, bh, bh * 0.3f)) g.FillPath(white, bar);
                    if (size >= 24) { float d = bh * 0.45f; g.FillEllipse(amber, x + bw - bh * 0.5f - d / 2f, yy + bh / 2f - d / 2f, d, d); }
                }
        }

        public static Bitmap Render(int size)
        {
            var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp)) { g.Clear(Color.Transparent); Draw(g, size); }
            return bmp;
        }

        static GraphicsPath RoundRect(float x, float y, float w, float h, float r)
        {
            var p = new GraphicsPath(); float d = r * 2;
            p.AddArc(x, y, d, d, 180, 90);
            p.AddArc(x + w - d, y, d, d, 270, 90);
            p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            p.AddArc(x, y + h - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }
}
