using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Janela transparente desenhada direto pelo Windows, presa à área de trabalho e atrás dos programas.
class LayeredForm : Form
{
    [StructLayout(LayoutKind.Sequential)] struct WindowPos { public IntPtr Hwnd, After; public int X, Y, W, H; public uint Flags; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Blend { public byte Op, Flags, Alpha, Format; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h, int index, IntPtr value);
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr screen, ref Point pos, ref Size size, IntPtr src, ref Point srcPos, int key, ref Blend blend, int flags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [StructLayout(LayoutKind.Sequential)] struct ImageInfo { public int Size, Width, Height; public short Planes, Bits; public int Compression, Bytes, DotsX, DotsY, Colors, Important; }
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref ImageInfo info, int usage, out IntPtr bits, IntPtr section, int offset);
    [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory")] static extern void Copy(IntPtr to, IntPtr from, IntPtr bytes);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessage(string name);
    static readonly int ExplorerBack = RegisterWindowMessage("TaskbarCreated"); // o Explorer reiniciou

    readonly int extraStyle;

    protected LayeredForm(string title, int style)
    {
        extraStyle = style;
        Text = title;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= 0x80000 | 0x80 | extraStyle; // em camadas e fora do Alt+Tab
            return p;
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        // Prende à área de trabalho. Só aqui, porque o WinForms troca o dono da janela ao exibi-la.
        Attach();
    }

    void Attach()
    {
        IntPtr desktop = FindWindow("Progman", null);
        if (desktop != IntPtr.Zero) { SetWindowLongPtr(Handle, -8, desktop); return; }
        var again = new Timer { Interval = 1000 }; // a barra de tarefas pode voltar antes da área de trabalho
        again.Tick += (o, e) => { again.Dispose(); if (!IsDisposed) Attach(); };
        again.Start();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x46) // WM_WINDOWPOSCHANGING: mantém atrás dos programas
        {
            var p = (WindowPos)Marshal.PtrToStructure(m.LParam, typeof(WindowPos));
            p.After = new IntPtr(1);
            p.Flags &= ~4u;
            Marshal.StructureToPtr(p, m.LParam, false);
        }
        if (m.Msg == ExplorerBack) Attach();
        base.WndProc(ref m);
    }

    // Leva um ponto do monitor "from" para o lugar equivalente no monitor "to", sem sair dele.
    public static Point Carry(Point p, Size size, Rectangle from, Rectangle to)
    {
        double fx = (p.X - from.X) / Math.Max(1.0, from.Width - size.Width), fy = (p.Y - from.Y) / Math.Max(1.0, from.Height - size.Height);
        return new Point(to.X + (int)Math.Round(Math.Max(0, Math.Min(1, fx)) * Math.Max(0, to.Width - size.Width)),
            to.Y + (int)Math.Round(Math.Max(0, Math.Min(1, fy)) * Math.Max(0, to.Height - size.Height)));
    }

    // Cópia da imagem no formato do Windows. Faz o mesmo que GetHbitmap, sem a conversão dele.
    static IntPtr Native(Bitmap bmp)
    {
        var info = new ImageInfo { Size = 40, Width = bmp.Width, Height = -bmp.Height, Planes = 1, Bits = 32 }; // altura negativa = de cima para baixo
        IntPtr bits, h = CreateDIBSection(IntPtr.Zero, ref info, 0, out bits, IntPtr.Zero, 0);
        if (h == IntPtr.Zero) return bmp.GetHbitmap(Color.FromArgb(0));
        var d = bmp.LockBits(new Rectangle(Point.Empty, bmp.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        Copy(bits, d.Scan0, new IntPtr((long)d.Stride * bmp.Height));
        bmp.UnlockBits(d);
        return h;
    }

    // Mostra a imagem na posição dada, de uma vez só.
    public void Push(Bitmap bmp, Point at)
    {
        IntPtr screen = GetDC(IntPtr.Zero), dc = CreateCompatibleDC(screen), hbmp = Native(bmp), old = SelectObject(dc, hbmp);
        try
        {
            var size = bmp.Size;
            var zero = Point.Empty;
            var blend = new Blend { Alpha = 255, Format = 1 };
            UpdateLayeredWindow(Handle, screen, ref at, ref size, dc, ref zero, 0, ref blend, 2);
        }
        finally
        {
            SelectObject(dc, old);
            DeleteObject(hbmp);
            DeleteDC(dc);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }
}

// Sombra do widget numa janela à parte: os cliques passam por ela e chegam aos ícones de trás.
class ShadowForm : LayeredForm
{
    public ShadowForm() : base("Lume Shadow", 0x20 | 0x08000000) { } // transparente a cliques e nunca ativa
}

// Cópia do widget em outro monitor. Ela só desenha e repassa o mouse: quem manda é o WidgetForm.
class MirrorForm : LayeredForm
{
    public Rectangle Area; // monitor desta cópia
    public Renderer Pen;
    readonly WidgetForm main;
    readonly ShadowForm shadow = new ShadowForm();
    Size shadowSize;
    int shadowMargin;
    bool dragging;
    Point grab, place;

    public MirrorForm(WidgetForm main) : base("Lume Mirror", 0)
    {
        this.main = main;
        ContextMenu = main.CreateMenu();
        shadow.Show();
        Show();
    }

    public void ResetShadow() { shadowSize = Size.Empty; }

    public void Draw(Bitmap bmp, Point at)
    {
        place = at;
        if (bmp.Size != shadowSize)
        {
            shadowSize = bmp.Size;
            using (var sh = Pen.Shadow(bmp.Size, out shadowMargin)) shadow.Push(sh, new Point(at.X - shadowMargin, at.Y - shadowMargin));
        }
        else shadow.Location = new Point(at.X - shadowMargin, at.Y - shadowMargin);
        Push(bmp, at);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            shadow.Dispose();
            if (Pen != null) Pen.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        if (e.Clicks == 2) { dragging = false; WidgetForm.OpenSettings(); return; }
        dragging = !main.Locked;
        main.Warm();
        grab = e.Location;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!dragging) return;
        if (!Capture) { dragging = false; return; } // o Windows tirou o mouse no meio do arraste
        Pace.Wait();
        var p = Cursor.Position;
        p.Offset(-grab.X, -grab.Y);
        if (p == place || !main.Unpin(ref grab, p, place)) return;
        p = Cursor.Position;
        p.Offset(-grab.X, -grab.Y);
        main.MoveFrom(Area, p);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        dragging = false;
    }
}
