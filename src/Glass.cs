using System;
using System.Threading.Tasks;

// Copia um retângulo da imagem que está atrás do vidro (papel de parede ou prévia) para três canais.
delegate void Backdrop(int x, int y, int w, int h, float[] r, float[] g, float[] b);

// Vidro líquido: desfoca o fundo, curva a imagem na faixa da borda, separa as cores, aplica cor, granulado e o aro.
// Lente e aro seguem o projeto "Ajustes do monitor em Liquid Glass". Ver THIRD-PARTY.md.
static class Glass
{
    // Devolve pixels já multiplicados pela transparência. scale = tamanho do widget x DPI da tela.
    public static int[] Render(Backdrop back, int x, int y, int w, int h, double dpi, Settings s, out double luminance)
    {
        double k = s.Scale * dpi, blur = Math.Max(0, s.Blur * dpi);
        int pad = (int)Math.Ceiling(blur * 3) + 2, cw = w + pad * 2, ch = h + pad * 2;
        float[] r = new float[cw * ch], g = new float[cw * ch], b = new float[cw * ch];
        back(x - pad, y - pad, cw, ch, r, g, b);
        if (blur > 0.3) Parallel.Invoke(() => Blur(r, cw, ch, blur, null), () => Blur(g, cw, ch, blur, null), () => Blur(b, cw, ch, blur, null));

        double hw = w / 2.0, hh = h / 2.0, half = Math.Min(hw, hh);
        double rad = Math.Max(0.01, Math.Min(s.Radius * k, half));
        double edge = Math.Max(1, Math.Min(s.Edge * k, half)), refr = s.Refraction * k, rimWidth = 1.5 * dpi, grain = Clamp(s.Noise * 2.5);
        int tint = Settings.Rgb(s.TintColor, 0x1E2030), tr = tint >> 16 & 255, tg = tint >> 8 & 255, tb = tint & 255;
        var px = new int[w * h];
        var rowLum = new double[h];

        Parallel.For(0, h, j =>
        {
            double sum = 0;
            for (int i = 0; i < w; i++)
            {
                double dx = i + 0.5 - hw, dy = j + 0.5 - hh;
                double qx = Math.Abs(dx) - hw + rad, qy = Math.Abs(dy) - hh + rad;
                double ox = Math.Max(qx, 0), oy = Math.Max(qy, 0), len = Math.Sqrt(ox * ox + oy * oy);
                double sd = Math.Min(Math.Max(qx, qy), 0) + len - rad;
                double cover = Clamp(0.5 - sd);
                if (cover <= 0) continue;

                double nx, ny;
                if (len > 0) { nx = ox / len; ny = oy / len; }
                else if (qx > qy) { nx = 1; ny = 0; }
                else { nx = 0; ny = 1; }
                if (dx < 0) nx = -nx;
                if (dy < 0) ny = -ny;

                // Perfil circular da borda: forte no limite, zero quando a faixa acaba.
                double dist = Math.Max(0, -sd), t = Clamp(1 - dist / edge);
                double push = refr * (1 - Math.Sqrt(1 - t * t)), cx = i + pad, cy = j + pad;
                double pr = push * (1 - s.Chroma), pb = push * (1 + s.Chroma);
                double R = Sample(r, cw, ch, cx - nx * pr, cy - ny * pr);
                double G = Sample(g, cw, ch, cx - nx * push, cy - ny * push);
                double B = Sample(b, cw, ch, cx - nx * pb, cy - ny * pb);

                double lum = 0.2126 * R + 0.7152 * G + 0.0722 * B;
                R = Byte(lum + (R - lum) * s.Saturation); G = Byte(lum + (G - lum) * s.Saturation); B = Byte(lum + (B - lum) * s.Saturation);
                R += (tr - R) * s.Tint; G += (tg - G) * s.Tint; B += (tb - B) * s.Tint;

                if (grain > 0)
                {
                    double n = 0.5 + (Hash(i, j) + Hash(i + 57, j + 131) - 1) * 0.4;
                    R += (Overlay(R / 255, n) * 255 - R) * grain;
                    G += (Overlay(G / 255, n) * 255 - G) * grain;
                    B += (Overlay(B / 255, n) * 255 - B) * grain;
                }

                double rim = Clamp(rimWidth - dist + 0.5) * Rim((dx + dy) / (w + h) + 0.5) * s.Glow;
                R += (255 - R) * rim; G += (255 - G) * rim; B += (255 - B) * rim;

                sum += (0.2126 * Byte(R) + 0.7152 * Byte(G) + 0.0722 * Byte(B)) / 255;
                px[j * w + i] = (int)(cover * 255 + 0.5) << 24 | (int)(Byte(R) * cover) << 16 | (int)(Byte(G) * cover) << 8 | (int)(Byte(B) * cover);
            }
            rowLum[j] = sum / w;
        });

        double total = 0;
        foreach (double v in rowLum) total += v;
        luminance = total / h;
        return px;
    }

    // Sombra externa em volta do vidro, com o miolo recortado. A imagem tem "margin" pixels a mais de cada lado.
    public static int[] Shadow(int w, int h, int margin, double radius, double dpi)
    {
        int sw = w + margin * 2, sh = h + margin * 2;
        float[] far = new float[sw * sh], near = new float[sw * sh];
        var px = new int[sw * sh];
        Parallel.Invoke(
            () => { Fill(far, sw, sh, w, h, margin, margin + 14 * dpi, radius); Blur(far, sw, sh, 20 * dpi, null); },
            () => { Fill(near, sw, sh, w, h, margin, margin + 2 * dpi, radius); Blur(near, sw, sh, 3 * dpi, null); });
        for (int i = 0; i < px.Length; i++)
        {
            double a = 1 - (1 - far[i] * 0.34) * (1 - near[i] * 0.18);
            a *= 1 - Cover(i % sw + 0.5 - margin - w / 2.0, i / sw + 0.5 - margin - h / 2.0, w / 2.0, h / 2.0, radius);
            px[i] = (int)(a * 255 + 0.5) << 24 | (int)(4 * a) << 16 | (int)(8 * a) << 8 | (int)(30 * a);
        }
        return px;
    }

    static void Fill(float[] c, int sw, int sh, int w, int h, double left, double top, double radius)
    {
        for (int i = 0; i < c.Length; i++)
            c[i] = (float)Cover(i % sw + 0.5 - left - w / 2.0, i / sw + 0.5 - top - h / 2.0, w / 2.0, h / 2.0, radius);
    }

    // Quanto de um pixel está dentro do retângulo arredondado.
    static double Cover(double dx, double dy, double hw, double hh, double rad)
    {
        double qx = Math.Abs(dx) - hw + rad, qy = Math.Abs(dy) - hh + rad, ox = Math.Max(qx, 0), oy = Math.Max(qy, 0);
        return Clamp(0.5 - (Math.Min(Math.Max(qx, qy), 0) + Math.Sqrt(ox * ox + oy * oy) - rad));
    }

    // Aro em diagonal: claro nos cantos superior esquerdo e inferior direito.
    static readonly double[] RimAt = { 0, 0.28, 0.50, 0.74, 1 }, RimAlpha = { 1, 0.25, 0.06, 0.30, 1 };

    static double Rim(double t)
    {
        t = Clamp(t);
        int i = 0;
        while (i < 3 && t > RimAt[i + 1]) i++;
        return RimAlpha[i] + (RimAlpha[i + 1] - RimAlpha[i]) * (t - RimAt[i]) / (RimAt[i + 1] - RimAt[i]);
    }

    static double Overlay(double b, double n) { return b < 0.5 ? 2 * b * n : 1 - 2 * (1 - b) * (1 - n); }
    static double Clamp(double v) { return v < 0 ? 0 : v > 1 ? 1 : v; }
    static double Byte(double v) { return v < 0 ? 0 : v > 255 ? 255 : v; }

    static double Hash(int x, int y)
    {
        double v = Math.Sin(x * 12.9898 + y * 78.233) * 43758.5453;
        return v - Math.Floor(v);
    }

    static double Sample(float[] c, int w, int h, double x, double y)
    {
        x = Math.Max(0, Math.Min(w - 1.001, x));
        y = Math.Max(0, Math.Min(h - 1.001, y));
        int xi = (int)x, yi = (int)y, k = yi * w + xi;
        double fx = x - xi, fy = y - yi;
        return (c[k] * (1 - fx) + c[k + 1] * fx) * (1 - fy) + (c[k + w] * (1 - fx) + c[k + w + 1] * fx) * fy;
    }

    // Três passadas de média móvel se aproximam de um desfoque gaussiano. tmp pode ser reaproveitado.
    public static void Blur(float[] c, int w, int h, double sigma, float[] tmp)
    {
        int rad = Math.Max(1, (int)Math.Round((Math.Sqrt(4 * sigma * sigma + 1) - 1) / 2));
        if (tmp == null) tmp = new float[c.Length];
        for (int pass = 0; pass < 3; pass++)
        {
            for (int y = 0; y < h; y++) Line(c, tmp, y * w, 1, w, rad);
            for (int x = 0; x < w; x++) Line(tmp, c, x, w, h, rad);
        }
    }

    static void Line(float[] src, float[] dst, int start, int step, int n, int rad)
    {
        double sum = 0, div = rad * 2 + 1;
        for (int k = -rad; k <= rad; k++) sum += src[start + Math.Max(0, Math.Min(n - 1, k)) * step];
        for (int i = 0; i < n; i++)
        {
            dst[start + i * step] = (float)(sum / div);
            sum += src[start + Math.Min(n - 1, i + rad + 1) * step] - src[start + Math.Max(0, i - rad) * step];
        }
    }
}
