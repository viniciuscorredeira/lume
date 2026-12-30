using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

// Desenho da área de trabalho, com papel de parede e ícones e sem nenhum programa aberto.
// É pedido ao Windows só para a prévia de Posição e fica apenas na memória: nunca é salvo nem enviado.
static class DesktopShot
{
    [DllImport("user32.dll")] static extern bool EnumWindows(Found found, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder name, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Box r);
    [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, int flags);
    delegate bool Found(IntPtr h, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] struct Box { public int L, T, R, B; }

    // Devolve null se o Windows não entregar o desenho; nesse caso a prévia continua só com o papel de parede.
    // "dark": o papel de parede é preto mesmo, então um desenho preto está certo.
    public static Bitmap Take(bool dark, out Point origin)
    {
        origin = new Point();
        IntPtr h = Host();
        Box r;
        if (h == IntPtr.Zero || IsHungAppWindow(h) || !GetWindowRect(h, out r) || r.R <= r.L || r.B <= r.T) return null;
        origin = new Point(r.L, r.T);
        var bmp = new Bitmap(r.R - r.L, r.B - r.T, PixelFormat.Format32bppRgb);
        bool ok;
        using (var g = Graphics.FromImage(bmp))
        {
            IntPtr dc = g.GetHdc();
            try { ok = PrintWindow(h, dc, 2); } // 2: inclui o que a placa de vídeo desenha
            finally { g.ReleaseHdc(dc); }
        }
        if (ok && (dark || !Blank(bmp))) return bmp;
        bmp.Dispose();
        return null;
    }

    // A janela que guarda os ícones: costuma ser a Progman, mas alguns programas de papel de parede a trocam por uma WorkerW.
    static IntPtr Host()
    {
        IntPtr host = IntPtr.Zero;
        var name = new StringBuilder(32);
        EnumWindows((h, l) =>
        {
            GetClassName(h, name, name.Capacity);
            string n = name.ToString();
            if ((n != "Progman" && n != "WorkerW") || FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null) == IntPtr.Zero) return true;
            host = h;
            return false;
        }, IntPtr.Zero);
        return host;
    }

    // Quase tudo preto: em geral, o desenho veio sem o papel de parede.
    public static bool Blank(Bitmap bmp)
    {
        int black = 0;
        for (int y = 0; y < 20; y++)
            for (int x = 0; x < 20; x++)
                if ((bmp.GetPixel((x * 2 + 1) * bmp.Width / 40, (y * 2 + 1) * bmp.Height / 40).ToArgb() & 0xFFFFFF) == 0) black++;
        return black > 360;
    }
}
