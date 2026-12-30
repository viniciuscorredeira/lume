using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

// Ícone perto do relógio. Clique abre os ajustes; botão direito mostra o mesmo menu do widget.
class Tray : IDisposable
{
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

    readonly NotifyIcon icon = new NotifyIcon { Text = "Lume" };
    string look = "";
    int touched = Environment.TickCount - Linger;
    const int Linger = 5000;

    // O mouse passou pelo ícone há pouco.
    public bool Watched { get { return Environment.TickCount - touched < Linger; } }

    // "read" devolve os últimos números, ou null se eles forem antigos: o texto só é montado quando o mouse passa pelo ícone.
    public Tray(ContextMenu menu, Func<List<Metric>> read)
    {
        icon.ContextMenu = menu;
        icon.MouseClick += (o, e) => { if (e.Button == MouseButtons.Left) WidgetForm.OpenSettings(); };
        icon.MouseMove += (o, e) => { touched = Environment.TickCount; Tell(read()); };
        Refresh();
        icon.Visible = true;
    }

    // Redesenha se a barra de tarefas mudou de cor ou de escala.
    public void Refresh()
    {
        int size = SystemInformation.SmallIconSize.Width;
        bool light = LightTaskbar();
        if (look == size + "|" + light) return;
        look = size + "|" + light;
        var old = icon.Icon;
        using (var b = Draw(size, light ? Color.Black : Color.White)) icon.Icon = Icon.FromHandle(b.GetHicon());
        Free(old);
    }

    static bool LightTaskbar()
    {
        try
        {
            object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0);
            return v is int && (int)v == 1;
        }
        catch (Exception) { return false; }
    }

    public void Tell(List<Metric> data)
    {
        string t = Summary(data);
        if (t != icon.Text) icon.Text = t;
    }

    static string Summary(List<Metric> data)
    {
        string text = "Lume";
        if (data == null) return text;
        foreach (var m in data)
        {
            string line = "\n" + m.Name + "  " + m.Value;
            if ((m.Key.StartsWith("cpu") || m.Key.StartsWith("gpu") || m.Key == "ram") && text.Length + line.Length < 64) text += line; // limite do Windows
        }
        return text;
    }

    // Mesmo desenho de assets/bandeja-*.svg: três cápsulas com uma onda. As cápsulas caem em pixels inteiros, para ficarem nítidas.
    static Bitmap Draw(int size, Color color)
    {
        const int Fine = 8;
        int n = size * Fine, bar = (int)Math.Round(size * 0.258), step = (int)Math.Round(size * 0.324);
        int left = (size - 2 * step - bar) / 2, top = (int)Math.Round(size * 0.07);
        var result = new Bitmap(size, size);
        using (var big = new Bitmap(n, n))
        using (var bars = new GraphicsPath())
        using (var wave = new GraphicsPath())
        using (var soft = new SolidBrush(Color.FromArgb(97, color)))
        using (var full = new SolidBrush(color))
        {
            for (int i = 0; i < 3; i++)
            {
                int x = (left + i * step) * Fine, y = top * Fine, w = bar * Fine, h = n - 2 * y;
                bars.StartFigure();
                bars.AddArc(x, y, w, w, 180, 180);
                bars.AddArc(x, y + h - w, w, w, 0, 180);
                bars.CloseFigure();
            }
            wave.AddBeziers(new[]
            {
                new PointF(0, 700), new PointF(110, 690), new PointF(190, 610), new PointF(300, 520),
                new PointF(410, 430), new PointF(470, 330), new PointF(560, 352),
                new PointF(650, 374), new PointF(720, 560), new PointF(850, 556),
                new PointF(980, 552), new PointF(980, 470), new PointF(1024, 440)
            });
            wave.AddLines(new[] { new PointF(1024, 1024), new PointF(0, 1024) });
            wave.CloseFigure();
            using (var m = new Matrix(n / 1024f, 0, 0, n / 1024f, 0, 0)) wave.Transform(m);
            using (var g = Graphics.FromImage(big))
            {
                g.FillPath(soft, bars);
                g.SetClip(bars);
                g.FillPath(full, wave);
            }
            using (var g = Graphics.FromImage(result))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(big, new Rectangle(0, 0, size, size));
            }
        }
        return result;
    }

    static void Free(Icon i)
    {
        if (i == null) return;
        IntPtr h = i.Handle;
        i.Dispose();
        DestroyIcon(h);
    }

    public void Dispose()
    {
        var old = icon.Icon;
        icon.Visible = false;
        icon.Dispose();
        Free(old);
    }
}
