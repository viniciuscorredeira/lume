using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

// Põe na prévia a barra de tarefas de cada monitor, com as miniaturas do Windows (as do Alt+Tab), e o desenho do widget por cima.
// O resto da área de trabalho vem do DesktopShot. Os programas abertos ficam de fora.
class LiveDesktop : IDisposable
{
    [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr target, IntPtr source, out IntPtr thumb);
    [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr thumb);
    [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref Props p);
    [DllImport("dwmapi.dll")] static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out Size size);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attribute, out int value, int size);
    [DllImport("user32.dll")] static extern bool EnumWindows(Found found, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Box r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder name, int max);
    delegate bool Found(IntPtr h, IntPtr l);

    [StructLayout(LayoutKind.Sequential)] struct Box { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct Props { public int Flags; public Box To, From; public byte Opacity; public int Visible, ClientOnly; }

    // Um monitor da prévia: a área dele na tela e o lugar em que aparece dentro da janela, em pixels.
    public struct Pane { public Rectangle Area, To; }

    class Item { public IntPtr Window; public Rectangle Bounds; public int Pane; }

    readonly IntPtr target;
    readonly Cover cover = new Cover();
    List<IntPtr> thumbs = new List<IntPtr>();
    IntPtr coverThumb;
    string order = "", key = "";
    Size coverSize;

    public LiveDesktop(IntPtr window) { target = window; }

    // Desenho que fica por cima da barra de tarefas: a grade e o widget.
    public void SetCover(Bitmap image)
    {
        cover.Draw(image);
        if (image.Size == coverSize) return;
        coverSize = image.Size;
        key = "";
    }

    // Confere as barras de tarefas e só mexe no que mudou. "clip" é a parte da janela em que a prévia pode aparecer.
    public void Update(Pane[] panes, Rectangle coverTo, Rectangle clip)
    {
        var items = new List<Item>();
        foreach (var w in Windows())
            for (int i = 0; i < panes.Length; i++)
                if (w.Bounds.IntersectsWith(panes[i].Area)) items.Add(new Item { Window = w.Window, Bounds = w.Bounds, Pane = i });

        var o = new StringBuilder().Append(coverSize);
        var k = new StringBuilder().Append(coverTo).Append(clip);
        foreach (var p in panes) k.Append(p.Area).Append(p.To);
        foreach (var i in items) { o.Append(i.Window).Append('.').Append(i.Pane).Append(' '); k.Append(i.Bounds); }
        string nowOrder = o.ToString(), nowKey = nowOrder + k;
        if (nowKey == key) return;
        key = nowKey;

        if (nowOrder != order)
        {
            // A ordem de registro é a ordem de empilhamento. Registra as novas antes de soltar as antigas, para não piscar.
            order = nowOrder;
            var old = thumbs;
            IntPtr oldCover = coverThumb;
            thumbs = items.Select(i => Register(i.Window)).ToList();
            coverThumb = Register(cover.Handle);
            Place(items, panes, coverTo, clip);
            foreach (var t in old) Release(t);
            Release(oldCover);
        }
        else Place(items, panes, coverTo, clip);
    }

    void Place(List<Item> items, Pane[] panes, Rectangle coverTo, Rectangle clip)
    {
        for (int i = 0; i < items.Count; i++)
        {
            var p = panes[items[i].Pane];
            double k = (double)p.To.Width / p.Area.Width;
            var b = items[i].Bounds;
            var to = new RectangleF((float)(p.To.X + (b.X - p.Area.X) * k), (float)(p.To.Y + (b.Y - p.Area.Y) * k), (float)(b.Width * k), (float)(b.Height * k));
            Show(thumbs[i], to, Rectangle.Intersect(p.To, clip));
        }
        Show(coverThumb, coverTo, clip);
    }

    // Mostra a miniatura inteira em "to", cortada em "clip".
    static void Show(IntPtr thumb, RectangleF to, Rectangle clip)
    {
        Size full;
        if (thumb == IntPtr.Zero || DwmQueryThumbnailSourceSize(thumb, out full) != 0) return;
        var part = RectangleF.Intersect(to, clip);
        var p = new Props { Flags = 1 | 2 | 4 | 8, Opacity = 255 };
        if (part.Width >= 1 && part.Height >= 1)
        {
            double kx = full.Width / to.Width, ky = full.Height / to.Height;
            p.Visible = 1;
            p.To = Edges(part.Left, part.Top, part.Right, part.Bottom);
            p.From = Edges((part.Left - to.Left) * kx, (part.Top - to.Top) * ky, (part.Right - to.Left) * kx, (part.Bottom - to.Top) * ky);
        }
        else p.Flags = 8;
        DwmUpdateThumbnailProperties(thumb, ref p);
    }

    static Box Edges(double l, double t, double r, double b)
    {
        return new Box { L = (int)Math.Round(l), T = (int)Math.Round(t), R = (int)Math.Round(r), B = (int)Math.Round(b) };
    }

    IntPtr Register(IntPtr source)
    {
        IntPtr t;
        return DwmRegisterThumbnail(target, source, out t) == 0 ? t : IntPtr.Zero;
    }

    static void Release(IntPtr thumb) { if (thumb != IntPtr.Zero) DwmUnregisterThumbnail(thumb); }

    // As barras de tarefas, de trás para a frente.
    static readonly string[] Shell = { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" };

    List<Item> Windows()
    {
        var name = new StringBuilder(64);
        var list = new List<Item>();
        EnumWindows((h, l) =>
        {
            int cloaked;
            Box r;
            if (!IsWindowVisible(h) || IsIconic(h)) return true;
            if (GetClassName(h, name, name.Capacity) == 0 || Array.IndexOf(Shell, name.ToString()) < 0) return true;
            if (DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return true; // escondida pelo Windows
            if (!GetWindowRect(h, out r) || r.R <= r.L || r.B <= r.T) return true;
            list.Add(new Item { Window = h, Bounds = Rectangle.FromLTRB(r.L, r.T, r.R, r.B) });
            return true;
        }, IntPtr.Zero);
        list.Reverse();
        return list;
    }

    // Para a prévia: sem miniaturas, o Windows não tem nada a desenhar.
    public void Clear()
    {
        foreach (var t in thumbs) Release(t);
        thumbs.Clear();
        Release(coverThumb);
        coverThumb = IntPtr.Zero;
        order = key = "";
    }

    public void Dispose()
    {
        Clear();
        cover.Dispose();
    }

    // Janela fora da tela que só serve de fonte para a miniatura de cima.
    class Cover : LayeredForm
    {
        public Cover() : base("Lume Preview", 0x20 | 0x08000000) { } // transparente a cliques e nunca ativa

        public void Draw(Bitmap image)
        {
            var at = new Point(-20000, -20000);
            if (!Visible) { Location = at; Show(); }
            Push(image, at);
        }
    }
}
