using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Threading;

// Reproduz o papel de parede de todos os monitores na memória, para o vidro ter o que refratar.
class Wallpaper
{
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }

    [ComImport, Guid("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD")] class DesktopWallpaperClass { }

    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDesktopWallpaper
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitor, [MarshalAs(UnmanagedType.LPWStr)] string file);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitor);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetMonitorDevicePathAt(uint index);
        uint GetMonitorDevicePathCount();
        RECT GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitor);
        void SetBackgroundColor(uint color);
        uint GetBackgroundColor();
        void SetPosition(int position);
        int GetPosition();
    }

    class Screen { public Rectangle Area; public string File; }

    static readonly string Transcoded = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper");

    readonly object gate = new object();
    string signature = "";
    List<Screen> screens = new List<Screen>();
    int position = 4, checkedAt;
    string files; // datas dos arquivos na última consulta; null = consultar de novo
    uint color;
    // Só existe enquanto o vidro está sendo redesenhado. Fica fora da memória do .NET: ao soltar, volta para o Windows na hora.
    Bitmap picture;
    BitmapData pixels;
    Rectangle bounds = new Rectangle(0, 0, 1, 1);

    // O Windows avisou de uma mudança: a próxima conferência é completa.
    public void Doubt() { files = null; }

    // Conferência leve, de rotina: olha a data dos arquivos e só faz a consulta completa se algo mudou ou a cada 30 s.
    public bool Check()
    {
        if (files != null && Environment.TickCount - checkedAt < 30000 && files == Files()) return false;
        return Update();
    }

    // O Windows guarda aqui a cópia em uso: uma só ou, com imagens diferentes por monitor, uma numerada para cada.
    string Files()
    {
        string all = Stamp(Transcoded);
        for (int i = 0; i < screens.Count; i++) all += "|" + Stamp(screens[i].File) + "|" + Stamp(Transcoded.Replace("TranscodedWallpaper", "Transcoded_00" + i));
        return all;
    }

    // Recarrega só se o papel de parede ou os monitores mudaram. Devolve true se mudou.
    public bool Update()
    {
        bool changed = Ask();
        checkedAt = Environment.TickCount;
        files = Files();
        return changed;
    }

    bool Ask()
    {
        var found = new List<Screen>();
        try
        {
            var dw = (IDesktopWallpaper)new DesktopWallpaperClass();
            position = dw.GetPosition();
            color = dw.GetBackgroundColor();
            for (uint i = 0; i < dw.GetMonitorDevicePathCount(); i++)
            {
                try
                {
                    string id = dw.GetMonitorDevicePathAt(i);
                    RECT r = dw.GetMonitorRECT(id);
                    if (r.R > r.L && r.B > r.T)
                        found.Add(new Screen { Area = Rectangle.FromLTRB(r.L, r.T, r.R, r.B), File = dw.GetWallpaper(id) ?? "" });
                }
                catch (COMException) { } // monitor desconectado
            }
        }
        catch (COMException) { return false; }
        if (found.Count == 0) return false;

        string sig = position + "|" + color;
        foreach (var s in found) sig += "|" + s.Area + s.File + Stamp(s.File);
        sig += Stamp(Transcoded);
        if (sig == signature) return false;
        lock (gate)
        {
            signature = sig;
            screens = found;
            Drop();
        }
        return true;
    }

    // Devolve a memoria da copia do papel de parede; ela e refeita quando o vidro precisar.
    public void Release()
    {
        if (!Monitor.TryEnter(gate)) return; // está sendo carregado
        try
        {
            if (pixels == null) return;
            Drop();
        }
        finally { Monitor.Exit(gate); }
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect();
    }

    void Drop()
    {
        if (picture != null) { picture.UnlockBits(pixels); picture.Dispose(); }
        picture = null;
        pixels = null;
    }

    // Carrega fora da linha da janela, para o primeiro quadro do arraste já encontrar tudo pronto.
    public void Warm()
    {
        if (pixels == null) ThreadPool.QueueUserWorkItem(o => { lock (gate) if (pixels == null) Load(); });
    }

    static string Stamp(string file)
    {
        return file.Length > 0 && File.Exists(file) ? File.GetLastWriteTimeUtc(file).Ticks.ToString() : "-";
    }

    void Load()
    {
        Rectangle all = screens.Count == 0 ? new Rectangle(0, 0, 1, 1) : screens[0].Area;
        foreach (var s in screens) all = Rectangle.Union(all, s.Area);
        var bmp = new Bitmap(all.Width, all.Height, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.FromArgb((int)(color & 255), (int)(color >> 8 & 255), (int)(color >> 16 & 255)));
            foreach (var s in screens)
            {
                if (s.File.Length == 0) continue; // cor sólida
                using (var img = Open(s.File))
                {
                    if (img == null) continue;
                    Rectangle local = s.Area, frame = position == 5 ? all : s.Area; // 5 = estender por todos os monitores
                    local.Offset(-all.X, -all.Y);
                    frame.Offset(-all.X, -all.Y);
                    g.SetClip(local);
                    g.DrawImage(img, Fit(img.Size, frame, position));
                    g.ResetClip();
                }
            }
        }
        bounds = all;
        picture = bmp;
        pixels = bmp.LockBits(new Rectangle(0, 0, all.Width, all.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
    }

    static Image Open(string file)
    {
        foreach (var f in new[] { file, Transcoded })
        {
            try { if (File.Exists(f)) return Image.FromFile(f); }
            catch (OutOfMemoryException) { } // é assim que o GDI+ avisa que o formato não é suportado
            catch (IOException) { }
        }
        return null;
    }

    // 0 centralizar, 1 lado a lado (tratado como centralizar), 2 esticar, 3 ajustar, 4 preencher, 5 estender
    static RectangleF Fit(Size img, Rectangle frame, int position)
    {
        if (position == 2) return frame;
        float sx = (float)frame.Width / img.Width, sy = (float)frame.Height / img.Height;
        float k = position < 2 ? 1 : position == 3 ? Math.Min(sx, sy) : Math.Max(sx, sy);
        float w = img.Width * k, h = img.Height * k;
        return new RectangleF(frame.X + (frame.Width - w) / 2, frame.Y + (frame.Height - h) / 2, w, h);
    }

    // Recorte do papel de parede em pixels opacos (0xAARRGGBB).
    public int[] Pixels(Rectangle area)
    {
        int n = area.Width * area.Height;
        float[] r = new float[n], g = new float[n], b = new float[n];
        Copy(area.X, area.Y, area.Width, area.Height, r, g, b);
        var px = new int[n];
        for (int i = 0; i < n; i++) px[i] = 255 << 24 | (int)r[i] << 16 | (int)g[i] << 8 | (int)b[i];
        return px;
    }

    public unsafe void Copy(int x, int y, int w, int h, float[] r, float[] g, float[] b)
    {
        BitmapData pixels;
        Rectangle bounds;
        lock (gate) // duas telas podem ser desenhadas ao mesmo tempo
        {
            if (this.pixels == null) Load();
            pixels = this.pixels;
            bounds = this.bounds;
        }
        int* all = (int*)pixels.Scan0;
        fixed (float* pr = r, pg = g, pb = b)
            for (int j = 0; j < h; j++)
            {
                int* row = all + Math.Max(0, Math.Min(bounds.Height - 1, y + j - bounds.Y)) * bounds.Width;
                int left = x - bounds.X, edge = bounds.Width - 1, k = j * w;
                bool inside = left >= 0 && left + w <= bounds.Width; // fora das telas, repete a borda
                for (int i = 0; i < w; i++, k++)
                {
                    int at = left + i, p = row[inside ? at : at < 0 ? 0 : at > edge ? edge : at];
                    pr[k] = p >> 16 & 255; pg[k] = p >> 8 & 255; pb[k] = p & 255;
                }
            }
    }
}
