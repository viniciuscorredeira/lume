using System;
using System.Drawing;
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
        SetWindowLongPtr(Handle, -8, FindWindow("Progman", null));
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
        base.WndProc(ref m);
    }

    // Leva um ponto do monitor "from" para o lugar equivalente no monitor "to", sem sair dele.
    public static Point Carry(Point p, Size size, Rectangle from, Rectangle to)
    {
        double fx = (p.X - from.X) / Math.Max(1.0, from.Width - size.Width), fy = (p.Y - from.Y) / Math.Max(1.0, from.Height - size.Height);
        return new Point(to.X + (int)Math.Round(Math.Max(0, Math.Min(1, fx)) * Math.Max(0, to.Width - size.Width)),
            to.Y + (int)Math.Round(Math.Max(0, Math.Min(1, fy)) * Math.Max(0, to.Height - size.Height)));
    }

    // Mostra a imagem na posição dada, de uma vez só.
    public void Push(Bitmap bmp, Point at)
    {
        IntPtr screen = GetDC(IntPtr.Zero), dc = CreateCompatibleDC(screen), hbmp = bmp.GetHbitmap(Color.FromArgb(0)), old = SelectObject(dc, hbmp);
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
