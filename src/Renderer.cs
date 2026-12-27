using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

// Desenha o widget: vidro, textos e barras. É usado pelo widget e pela prévia dos ajustes, então os dois são idênticos.
// As medidas estão em "em" (14 px x tamanho x DPI), como no projeto de design.
class Renderer : IDisposable
{
    const float PadX = 1.35f, PadY = 1.25f, RowGap = 0.95f, Label = 1.25f, BarGap = 0.42f, BarHeight = 0.5f, Title = 1.38f, DetailGap = 0.38f, DetailLine = 1.0f;

    readonly Settings s;
    readonly double dpi;
    readonly float em;
    readonly Font bold, detail, title;
    readonly StringFormat format = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter };
    readonly Bitmap ruler = new Bitmap(1, 1);
    readonly Graphics measure;
    Bitmap glass;
    Rectangle glassArea;
    float[] shadowNear, shadowFar, shadowTmp;
    bool dark;

    public Renderer(Settings settings, double dpi)
    {
        s = settings;
        this.dpi = dpi;
        em = (float)(14 * s.Scale * dpi);
        measure = Graphics.FromImage(ruler);
        measure.TextRenderingHint = TextRenderingHint.AntiAlias;
        bold = new Font("Segoe UI Semibold", em, FontStyle.Regular, GraphicsUnit.Pixel);
        detail = new Font("Segoe UI", em * 0.82f, FontStyle.Regular, GraphicsUnit.Pixel);
        title = new Font("Segoe UI", em * 1.15f, FontStyle.Bold, GraphicsUnit.Pixel);
    }

    public void Dispose()
    {
        bold.Dispose();
        detail.Dispose();
        title.Dispose();
        format.Dispose();
        measure.Dispose();
        ruler.Dispose();
        if (glass != null) glass.Dispose();
    }

    bool HasDetail(Metric m) { return s.ShowDetails && m.Detail != null; }

    float TextWidth(string value, Font font) { return measure.MeasureString(value, font, PointF.Empty, format).Width; }

    float Inner { get { return (float)(s.Width * s.Scale * dpi) - PadX * em * 2; } }

    // Linhas sem barra (rede, tempo ligado) passam o valor para a linha de baixo quando não cabem na largura.
    bool Wraps(Metric m)
    {
        if (m.Fraction >= 0) return false;
        string longest = m.Key == "net" ? "↓ 999,9  ↑ 999,9 MB/s" : m.Value; // fixo na rede, para a altura não ficar mudando
        return TextWidth(m.Name, bold) + TextWidth(longest, bold) + em * 0.5f > Inner;
    }

    float RowHeight(Metric m)
    {
        return Label * (Wraps(m) ? 2 : 1) + (m.Fraction >= 0 ? BarGap + BarHeight : 0) + (HasDetail(m) ? DetailGap + DetailLine : 0);
    }

    public Size Measure(List<Metric> data)
    {
        float h = PadY * 2, rows = 0;
        if (s.ShowTitle) { h += Title; rows++; }
        if (data.Count == 0) { h += Label; rows++; }
        foreach (var m in data) { h += RowHeight(m); rows++; }
        h += Math.Max(0, rows - 1) * RowGap;
        return new Size((int)Math.Round(s.Width * s.Scale * dpi), (int)Math.Round(h * em));
    }

    // at = posição do vidro sobre o fundo. newGlass força recalcular o vidro mesmo que a área seja a mesma.
    public Bitmap Compose(Backdrop back, Point at, List<Metric> data, bool newGlass)
    {
        var area = new Rectangle(at, Measure(data));
        if (newGlass || glass == null || area != glassArea)
        {
            double lum;
            int[] px = Glass.Render(back, area.X, area.Y, area.Width, area.Height, dpi, s, out lum);
            if (glass != null) glass.Dispose();
            glass = ToBitmap(px, area.Width, area.Height);
            glassArea = area;
            // Margem entre os dois limites para o texto não ficar trocando de cor durante o arraste.
            dark = s.TextMode == "dark" || s.TextMode != "light" && lum > (dark ? 0.58 : 0.64);
        }
        var bmp = (Bitmap)glass.Clone();
        if (!dark) TextShadow(bmp, data);
        using (var g = Graphics.FromImage(bmp)) Draw(g, data, dark ? Color.FromArgb(11, 13, 20) : Color.White, true);
        return bmp;
    }

    // Sombra em volta do widget; "margin" recebe quanto a imagem passa do vidro.
    public Bitmap Shadow(Size size, out int margin)
    {
        margin = (int)Math.Ceiling(62 * dpi);
        double rad = Math.Min(s.Radius * s.Scale * dpi, Math.Min(size.Width, size.Height) / 2.0);
        return ToBitmap(Glass.Shadow(size.Width, size.Height, margin, rad, dpi), size.Width + margin * 2, size.Height + margin * 2);
    }

    public static Bitmap ToBitmap(int[] px, int w, int h)
    {
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        var d = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        Marshal.Copy(px, 0, d.Scan0, px.Length);
        bmp.UnlockBits(d);
        return bmp;
    }

    // Halo escuro atrás do texto claro, para continuar legível sobre nuvens e outras áreas claras.
    unsafe void TextShadow(Bitmap bmp, List<Metric> data)
    {
        int w = bmp.Width, h = bmp.Height, n = w * h, drop = Math.Max(1, (int)Math.Round(dpi));
        if (shadowNear == null || shadowNear.Length != n) { shadowNear = new float[n]; shadowFar = new float[n]; shadowTmp = new float[n]; }
        var all = new Rectangle(0, 0, w, h);
        using (var mask = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
        {
            using (var g = Graphics.FromImage(mask)) Draw(g, data, Color.White, false);
            var m = mask.LockBits(all, ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            byte* p = (byte*)m.Scan0;
            for (int i = 0; i < n; i++) shadowNear[i] = shadowFar[i] = p[i * 4 + 3] / 255f;
            mask.UnlockBits(m);
        }
        Glass.Blur(shadowNear, w, h, dpi, shadowTmp);
        Glass.Blur(shadowFar, w, h, 3 * dpi, shadowTmp);
        var d = bmp.LockBits(all, ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
        byte* q = (byte*)d.Scan0;
        for (int i = 0; i < n; i++)
        {
            float far = i >= drop * w ? shadowFar[i - drop * w] : 0;
            float a = 1 - (1 - shadowNear[i] * 0.55f) * (1 - far * 0.55f), cover = q[i * 4 + 3] / 255f;
            if (a < 0.004f) continue;
            q[i * 4] = (byte)(q[i * 4] * (1 - a) + 40 * a * cover);
            q[i * 4 + 1] = (byte)(q[i * 4 + 1] * (1 - a) + 10 * a * cover);
            q[i * 4 + 2] = (byte)(q[i * 4 + 2] * (1 - a) + 6 * a * cover);
        }
        bmp.UnlockBits(d);
    }

    void Draw(Graphics g, List<Metric> data, Color ink, bool bars)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        float x = PadX * em, y = PadY * em, w = Inner;
        using (var text = new SolidBrush(ink))
        using (var soft = new SolidBrush(Color.FromArgb(215, ink)))
        using (var track = new SolidBrush(dark ? Color.FromArgb(46, 0, 0, 0) : Color.FromArgb(107, 6, 10, 40)))
        {
            if (s.ShowTitle) { Text(g, Metrics.PcName, title, text, x, y, w, Title); y += (Title + RowGap) * em; }
            if (data.Count == 0) Text(g, "Clique duas vezes para ajustar", bold, text, x, y, w, Label);
            foreach (var m in data)
            {
                float vw = TextWidth(m.Value, bold), row = y;
                if (Wraps(m))
                {
                    Text(g, m.Name, bold, text, x, y, w, Label);
                    Text(g, m.Value, vw > w ? detail : bold, text, x, y + Label * em, w + 2, Label);
                }
                else
                {
                    Text(g, m.Value, bold, text, x + w - vw, y, vw + 2, Label);
                    Text(g, m.Name, bold, text, x, y, w - vw - em * 0.5f, Label);
                }
                row += Label * em;
                if (m.Fraction >= 0)
                {
                    row += BarGap * em;
                    if (bars)
                    {
                        Pill(g, track, x, row, w, BarHeight * em);
                        int color = s.Alerts && m.Fraction >= 0.90 ? 0xFF453A : s.Alerts && m.Fraction >= 0.75 ? 0xFFD60A : Settings.Rgb(s.Accent, 0x8CAAEE);
                        using (var fill = new SolidBrush(Color.FromArgb(255 << 24 | color)))
                            Pill(g, fill, x, row, Math.Max(BarHeight * em, w * (float)m.Fraction), BarHeight * em);
                    }
                    row += BarHeight * em;
                }
                if (HasDetail(m)) Text(g, m.Detail, detail, soft, x, row + DetailGap * em, w, DetailLine);
                y += (RowHeight(m) + RowGap) * em;
            }
        }
    }

    // Centraliza a linha de texto na altura pedida (em "em").
    void Text(Graphics g, string value, Font font, Brush brush, float x, float y, float w, float line)
    {
        float h = font.GetHeight(g);
        g.DrawString(value, font, brush, new RectangleF(x, y + (line * em - h) / 2, w, h + 1), format);
    }

    static void Pill(Graphics g, Brush b, float x, float y, float w, float h)
    {
        using (var p = new GraphicsPath())
        {
            p.AddArc(x, y, h, h, 90, 180);
            p.AddArc(x + w - h, y, h, h, 270, 180);
            p.CloseFigure();
            g.FillPath(b, p);
        }
    }
}
