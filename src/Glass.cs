using System;
using System.Threading.Tasks;

// Copia um retângulo da imagem que está atrás do vidro (papel de parede ou prévia) para três canais.
delegate void Backdrop(int x, int y, int w, int h, float[] r, float[] g, float[] b);

// Vidro líquido: desfoca o fundo, curva a imagem na faixa da borda, separa as cores, aplica cor, granulado e o aro.
// Lente e aro seguem o projeto "Ajustes do monitor em Liquid Glass"; os do estilo Brilhante, o Liquid Glass Studio. Ver THIRD-PARTY.md.
static class Glass
{
    // Memória de trabalho de um vidro, reaproveitada de um quadro para o outro. Guarda também o que só depende do formato
    // (curva da borda, aro e granulado), para o arraste não refazer essa conta. Vale para um tamanho e um conjunto de preferências.
    public class Room
    {
        public int W, H, Pad;
        public float[] R, G, B, T1, T2, T3;
        public float[] Cover, MoveX, MoveY; // quanto do pixel é vidro e de onde vem a luz dele
        public float[] Edge;                // brilho do aro ou, no estilo Brilhante, distância da borda
        public float[] Grain;               // null = sem granulado
        public int[] Pixels;
        public double[] Lum;
    }

    // Devolve pixels já multiplicados pela transparência; eles pertencem a "room" e valem até o próximo desenho.
    public static int[] Render(Backdrop back, int x, int y, int w, int h, double dpi, Settings s, Room room, out double luminance)
    {
        double k = s.Size * dpi, blur = Math.Max(0, s.Blur * dpi), grain = Clamp(s.Noise * 2.5);
        if (room.W != w || room.H != h) Shape(room, w, h, dpi, s, blur, grain);
        int pad = room.Pad, cw = w + pad * 2, ch = h + pad * 2;
        float[] r = room.R, g = room.G, b = room.B;
        back(x - pad, y - pad, cw, ch, r, g, b);
        if (blur > 0.3) Parallel.Invoke(() => Blur(r, cw, ch, blur, room.T1), () => Blur(g, cw, ch, blur, room.T2), () => Blur(b, cw, ch, blur, room.T3));

        int tint = Settings.Rgb(s.TintColor, 0x1E2030), tr = tint >> 16 & 255, tg = tint >> 8 & 255, tb = tint & 255;
        double less = 1 - s.Chroma, more = 1 + s.Chroma, sat = s.Saturation, force = s.Tint, glow = s.Glow;
        bool shine = s.Shine;
        var px = room.Pixels;
        const int Band = 32; // linhas por tarefa: dividir demais gasta mais processador do que economiza tempo

        Parallel.For(0, (h + Band - 1) / Band, Few, band =>
        {
            for (int j = band * Band, end = Math.Min(h, j + Band); j < end; j++)
            {
                double sum = 0;
                for (int i = 0, n = j * w; i < w; i++, n++)
                {
                    double cover = room.Cover[n];
                    if (cover <= 0) { px[n] = 0; continue; }
                    double mx = room.MoveX[n], my = room.MoveY[n], cx = i + pad, cy = j + pad, R, G, B;
                    if (mx == 0 && my == 0) // miolo: a luz passa reto
                    {
                        int c = (j + pad) * cw + i + pad;
                        R = r[c]; G = g[c]; B = b[c];
                    }
                    else
                    {
                        R = Sample(r, cw, ch, cx - mx * less, cy - my * less);
                        G = Sample(g, cw, ch, cx - mx, cy - my);
                        B = Sample(b, cw, ch, cx - mx * more, cy - my * more);
                    }

                    double r0 = R, g0 = G, b0 = B;
                    double lum = 0.2126 * R + 0.7152 * G + 0.0722 * B;
                    R = Byte(lum + (R - lum) * sat); G = Byte(lum + (G - lum) * sat); B = Byte(lum + (B - lum) * sat);
                    R += (tr - R) * force; G += (tg - G) * force; B += (tb - B) * force;

                    if (room.Grain != null)
                    {
                        double v = room.Grain[n];
                        R += (Overlay(R / 255, v) * 255 - R) * grain;
                        G += (Overlay(G / 255, v) * 255 - G) * grain;
                        B += (Overlay(B / 255, v) * 255 - B) * grain;
                    }

                    double edge = room.Edge[n];
                    if (!shine) { if (edge > 0) { R += (255 - R) * edge; G += (255 - G) * edge; B += (255 - B) * edge; } }
                    else if (edge <= 7)
                    {
                        double sd, nx, ny;
                        Side(i, j, w, h, Radius(s, k, w, h), out sd, out nx, out ny);
                        Shine(ref R, ref G, ref B, r0, g0, b0, edge, nx, ny, glow);
                    }

                    R = Byte(R); G = Byte(G); B = Byte(B);
                    sum += (0.2126 * R + 0.7152 * G + 0.0722 * B) / 255;
                    px[n] = (int)(cover * 255 + 0.5) << 24 | (int)(R * cover) << 16 | (int)(G * cover) << 8 | (int)(B * cover);
                }
                room.Lum[j] = sum / w;
            }
        });

        double total = 0;
        foreach (double v in room.Lum) total += v;
        luminance = total / h;
        return px;
    }

    static readonly ParallelOptions Few = new ParallelOptions { MaxDegreeOfParallelism = Math.Min(4, Environment.ProcessorCount) };

    static double Radius(Settings s, double k, int w, int h) { return Math.Max(0.01, Math.Min(s.Radius * k, Math.Min(w, h) / 2.0)); }

    // Distância até o limite do vidro (negativa do lado de dentro) e para que lado ele fica.
    static void Side(int i, int j, int w, int h, double rad, out double sd, out double nx, out double ny)
    {
        double dx = i + 0.5 - w / 2.0, dy = j + 0.5 - h / 2.0;
        double qx = Math.Abs(dx) - w / 2.0 + rad, qy = Math.Abs(dy) - h / 2.0 + rad;
        double ox = Math.Max(qx, 0), oy = Math.Max(qy, 0), len = Math.Sqrt(ox * ox + oy * oy);
        sd = Math.Min(Math.Max(qx, qy), 0) + len - rad;
        if (len > 0) { nx = ox / len; ny = oy / len; }
        else if (qx > qy) { nx = 1; ny = 0; }
        else { nx = 0; ny = 1; }
        if (dx < 0) nx = -nx;
        if (dy < 0) ny = -ny;
    }

    static void Shape(Room room, int w, int h, double dpi, Settings s, double blur, double grain)
    {
        int pad = (int)Math.Ceiling(blur * 3) + 2, n = w * h, all = (w + pad * 2) * (h + pad * 2);
        room.R = new float[all]; room.G = new float[all]; room.B = new float[all];
        if (blur > 0.3) { room.T1 = new float[all]; room.T2 = new float[all]; room.T3 = new float[all]; }
        room.Cover = new float[n]; room.MoveX = new float[n]; room.MoveY = new float[n]; room.Edge = new float[n];
        room.Grain = grain > 0 ? new float[n] : null;
        room.Pixels = new int[n];
        room.Lum = new double[h];
        room.Pad = pad;
        double k = s.Size * dpi, rad = Radius(s, k, w, h), rimWidth = 1.5 * dpi, refr = s.Refraction * k;
        double edge = Math.Max(1, Math.Min(s.Edge * k, Math.Min(w, h) / 2.0));
        Parallel.For(0, h, j =>
        {
            for (int i = 0, at = j * w; i < w; i++, at++)
            {
                double sd, nx, ny;
                Side(i, j, w, h, rad, out sd, out nx, out ny);
                double cover = Clamp(0.5 - sd);
                if (cover <= 0) continue;
                room.Cover[at] = (float)cover;
                // Perfil circular da borda: forte no limite, zero quando a faixa acaba.
                double dist = Math.Max(0, -sd), t = Clamp(1 - dist / edge), push = refr * (s.Shine ? Bend(t) : 1 - Math.Sqrt(1 - t * t));
                room.MoveX[at] = (float)(nx * push);
                room.MoveY[at] = (float)(ny * push);
                room.Edge[at] = (float)(s.Shine ? dist / k : Clamp(rimWidth - dist + 0.5) * Rim((i + 0.5 - w / 2.0 + j + 0.5 - h / 2.0) / (w + h) + 0.5) * s.Glow);
                if (room.Grain != null) room.Grain[at] = (float)(0.5 + (Hash(i, j) + Hash(i + 57, j + 131) - 1) * 0.4);
            }
        });
        room.W = w;
        room.H = h;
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

    // ---------- Estilo Brilhante, adaptado do Liquid Glass Studio ----------

    // Desvio da luz numa borda de vidro com índice de refração 1,4: quase todo junto do limite.
    static double Bend(double t)
    {
        double into = t * t;
        return Math.Tan(Math.Asin(into) - Math.Asin(into / 1.4));
    }

    // Reflexo claro em cima e embaixo, com a cor do fundo, e contorno escuro nos lados. dist = distância da borda.
    static void Shine(ref double R, ref double G, ref double B, double r0, double g0, double b0, double dist, double nx, double ny, double glow)
    {
        if (dist > 7) return;
        double near = Clamp(Math.Pow(Math.Max(0, 1.2 - dist * 0.185), 5)), veil = near * 0.21 * glow;
        R += (255 - R) * veil; G += (255 - G) * veil; B += (255 - B) * veil;

        double up = ny * ny; // 1 em cima e embaixo, 0 nos lados
        double side = ny < 0 ? 1.2 : 0.96; // embaixo, um pouco mais fraco
        double light = Clamp(Math.Pow(up * side * glow, 1.1)) * near;
        if (light > 0.002)
        {
            Brighten(ref r0, ref g0, ref b0, 150 * light, 30 * light);
            double mix = Clamp(light * 1.35);
            R += (r0 - R) * mix; G += (g0 - G) * mix; B += (b0 - B) * mix;
        }

        double along = Math.Acos(Math.Max(-1, Math.Min(1, 1 - 2 * up))) / Math.PI;
        double keep = 1 - 0.66 * glow * (1 - Smooth(0.25, 0.75, along)) * (1 - Smooth(0.5, 1.5, dist));
        R *= keep; G *= keep; B *= keep;
    }

    static double Smooth(double from, double to, double v) { v = Clamp((v - from) / (to - from)); return v * v * (3 - 2 * v); }

    // Soma claridade e intensidade de cor sem mudar o tom (espaço LCH, luz D65).
    static void Brighten(ref double r, ref double g, ref double b, double light, double color)
    {
        double lr = Linear(r / 255), lg = Linear(g / 255), lb = Linear(b / 255);
        double x = Cube((0.4124 * lr + 0.3576 * lg + 0.1805 * lb) / 0.95047), y = Cube(0.2126 * lr + 0.7152 * lg + 0.0722 * lb), z = Cube((0.0193 * lr + 0.1192 * lg + 0.9505 * lb) / 1.08883);
        double l = Math.Min(120, 116 * y - 16 + light), a = 500 * (x - y), c = 200 * (y - z), chroma = Math.Sqrt(a * a + c * c);
        double grow = chroma > 1e-6 ? (chroma + color) / chroma : 0;
        y = (l + 16) / 116;
        x = Uncube(y + a * grow / 500) * 0.95047;
        z = Uncube(y - c * grow / 200) * 1.08883;
        y = Uncube(y);
        r = Gamma(3.2406 * x - 1.5372 * y - 0.4986 * z) * 255;
        g = Gamma(-0.9689 * x + 1.8758 * y + 0.0415 * z) * 255;
        b = Gamma(0.0557 * x - 0.2040 * y + 1.0570 * z) * 255;
    }

    static double Linear(double v) { return v > 0.04045 ? Math.Pow((v + 0.055) / 1.055, 2.4) : v / 12.92; }
    static double Gamma(double v) { v = Clamp(v); return v > 0.0031308 ? 1.055 * Math.Pow(v, 1 / 2.4) - 0.055 : 12.92 * v; }
    static double Cube(double v) { return v > 0.008856 ? Math.Pow(v, 1 / 3.0) : 7.787 * v + 16 / 116.0; }
    static double Uncube(double v) { return v > 0.2068966 ? v * v * v : (v - 16 / 116.0) / 7.787; }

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
        var sum = new float[w];
        for (int pass = 0; pass < 3; pass++)
        {
            Across(c, tmp, w, h, rad);
            Down(tmp, c, w, h, rad, sum);
        }
    }

    static unsafe void Across(float[] from, float[] to, int w, int h, int rad)
    {
        float part = 1f / (rad * 2 + 1);
        fixed (float* src = from, dst = to)
            for (int y = 0; y < h; y++)
            {
                float* a = src + y * w, d = dst + y * w;
                float sum = 0;
                int first = 0;
                while (first < w && a[first] == 0) first++;
                if (first == w) { for (int x = 0; x < w; x++) d[x] = 0; continue; } // linha vazia, comum na sombra do texto
                for (int k = -rad; k <= rad; k++) sum += a[Math.Max(0, Math.Min(w - 1, k))];
                int i = 0, open = Math.Min(rad, w), close = Math.Max(open, w - rad - 1); // no meio não há borda para conferir
                for (; i < open; i++)
                {
                    d[i] = sum * part;
                    sum += a[Math.Min(i + rad + 1, w - 1)] - a[0];
                }
                for (; i < close; i++)
                {
                    d[i] = sum * part;
                    sum += a[i + rad + 1] - a[i - rad];
                }
                for (; i < w; i++)
                {
                    d[i] = sum * part;
                    sum += a[w - 1] - a[Math.Max(0, i - rad)];
                }
            }
    }

    // De linha em linha, somando todas as colunas juntas: a memória é lida em ordem, bem mais rápido do que coluna por coluna.
    static unsafe void Down(float[] from, float[] to, int w, int h, int rad, float[] sums)
    {
        float part = 1f / (rad * 2 + 1);
        fixed (float* src = from, dst = to, sum = sums)
        {
            for (int x = 0; x < w; x++) sum[x] = 0;
            for (int k = -rad; k <= rad; k++)
            {
                float* a = src + Math.Max(0, Math.Min(h - 1, k)) * w;
                for (int x = 0; x < w; x++) sum[x] += a[x];
            }
            for (int y = 0; y < h; y++)
            {
                float* d = dst + y * w, next = src + Math.Min(h - 1, y + rad + 1) * w, last = src + Math.Max(0, y - rad) * w;
                for (int x = 0; x < w; x++)
                {
                    float v = sum[x];
                    d[x] = v * part;
                    sum[x] = v + next[x] - last[x];
                }
            }
        }
    }
}
