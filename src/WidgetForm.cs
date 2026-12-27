using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;

// O widget: lê os dados, posiciona a janela e pede o desenho ao Renderer.
class WidgetForm : LayeredForm
{
    public const string WindowTitle = "Lume Widget";
    public bool ClosedByUser;

    Settings s;
    Renderer renderer;
    readonly double dpi;
    readonly Metrics metrics = new Metrics();
    readonly Wallpaper wall = new Wallpaper();
    readonly ShadowForm shadow = new ShadowForm();
    readonly List<MirrorForm> mirrors = new List<MirrorForm>();
    readonly Timer timer = new Timer(), wallTimer = new Timer { Interval = 5000 }, placeTimer = new Timer { Interval = 300 };
    List<Metric> data = new List<Metric>();
    string shown = "";
    Size shadowSize;
    int shadowMargin, lastGlass;
    bool dragging;
    Point grab, place;

    public WidgetForm(Settings settings) : base(WindowTitle, 0)
    {
        s = settings;
        using (var g = Graphics.FromHwnd(IntPtr.Zero)) dpi = g.DpiX / 96.0;
        ContextMenu = CreateMenu();
        FormClosing += (o, e) => { ClosedByUser = true; if (placeTimer.Enabled) SavePlace(); };
        placeTimer.Tick += (o, e) => SavePlace();
        timer.Tick += (o, e) => { timer.Interval = (int)(s.Interval * 1000); data = metrics.Read(s); Redraw(false); };
        wallTimer.Tick += (o, e) =>
        {
            if (wall.Update()) Redraw(true);
            else if (Environment.TickCount - lastGlass > 4000) wall.Release();
        };
        wall.Update();
        Prepare();
        place = StartPlace();
    }

    public bool Locked { get { return s.Locked; } }

    public ContextMenu CreateMenu()
    {
        return new ContextMenu(new[]
        {
            new MenuItem("Ajustes do Lume...", (o, e) => OpenSettings()),
            new MenuItem("Fechar o Lume", (o, e) => Close())
        });
    }

    protected override void OnShown(EventArgs e)
    {
        shadow.Show();
        base.OnShown(e);
        Redraw(true);
        timer.Start();
        wallTimer.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            timer.Dispose();
            wallTimer.Dispose();
            placeTimer.Dispose();
            metrics.Dispose();
            foreach (var m in mirrors) m.Dispose();
            shadow.Dispose();
            renderer.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Program.ReloadMessage)
        {
            Size before = renderer.Measure(data);
            s = Settings.Load();
            Prepare();
            KeepEdge(before, renderer.Measure(data));
            Redraw(true);
            return;
        }
        if (m.Msg == Program.MoveMessage)
        {
            MoveTo(new Point((int)m.WParam.ToInt64(), (int)m.LParam.ToInt64()));
            return;
        }
        if (m.Msg == 0x7E) BeginInvoke(new Action(ScreensChanged)); // WM_DISPLAYCHANGE
        base.WndProc(ref m);
    }

    void MoveTo(Point p)
    {
        place = p;
        Redraw(true);
        placeTimer.Stop();
        placeTimer.Start();
    }

    // Uma cópia foi arrastada em outro monitor: todas acompanham.
    public void MoveFrom(Rectangle area, Point p)
    {
        var size = renderer.Measure(data);
        MoveTo(Carry(p, size, area, Screen.FromRectangle(new Rectangle(place, size)).Bounds));
    }

    // Uma cópia por monitor, menos naquele em que o widget principal está.
    void SyncMirrors()
    {
        var here = Screen.FromRectangle(new Rectangle(place, renderer.Measure(data))).DeviceName;
        var others = s.Mirror ? Screen.AllScreens.Where(x => x.DeviceName != here).ToArray() : new Screen[0];
        while (mirrors.Count > others.Length)
        {
            mirrors[mirrors.Count - 1].Dispose();
            mirrors.RemoveAt(mirrors.Count - 1);
        }
        while (mirrors.Count < others.Length) mirrors.Add(new MirrorForm(this) { Pen = new Renderer(s, dpi) });
        for (int i = 0; i < others.Length; i++) mirrors[i].Area = others[i].Bounds;
    }

    // Ao mudar de tamanho, mantém parado o lado mais perto da borda da tela, para o widget não sair dela.
    void KeepEdge(Size before, Size now)
    {
        if (before == now) return;
        var old = new Rectangle(place, before);
        var area = Screen.FromRectangle(old).Bounds;
        if (old.Left - area.Left > area.Right - old.Right) place.X = Math.Max(area.Left, old.Right - now.Width);
        if (old.Top - area.Top > area.Bottom - old.Bottom) place.Y = Math.Max(area.Top, old.Bottom - now.Height);
        if (place == old.Location) return;
        placeTimer.Stop();
        placeTimer.Start();
    }

    // Um monitor foi ligado, desligado ou mudou de resolução: volta ao lugar gravado ou, se ele sumiu, ao canto da tela principal.
    void ScreensChanged()
    {
        wall.Update();
        place = StartPlace();
        Redraw(true);
    }

    void SavePlace()
    {
        placeTimer.Stop();
        s.X = place.X; s.Y = place.Y;
        Settings.SavePlace(place.X, place.Y);
    }

    public static void OpenSettings()
    {
        using (Process.Start(Assembly.GetExecutingAssembly().Location, "--settings")) { }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        if (e.Clicks == 2) { dragging = false; OpenSettings(); return; }
        dragging = !s.Locked;
        grab = e.Location;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!dragging) return;
        var p = Cursor.Position;
        p.Offset(-grab.X, -grab.Y);
        if (p == place) return;
        place = p;
        Redraw(true);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!dragging) return;
        dragging = false;
        if (s.X == place.X && s.Y == place.Y) return;
        SavePlace();
    }

    Point StartPlace()
    {
        var size = renderer.Measure(data);
        var area = Screen.PrimaryScreen.WorkingArea;
        var corner = new Point(area.Right - size.Width - 24, area.Top + 24);
        if (double.IsNaN(s.X) || double.IsNaN(s.Y)) return corner;
        var spot = new Rectangle((int)s.X, (int)s.Y, size.Width, size.Height);
        // Basta sobrar um pedaço que dê para pegar com o mouse.
        bool visible = Screen.AllScreens.Any(x => { var part = Rectangle.Intersect(x.Bounds, spot); return part.Width >= 30 && part.Height >= 30; });
        return visible ? spot.Location : corner;
    }

    // Relê os dados e recria o desenhista com as preferências atuais.
    void Prepare()
    {
        if (renderer != null) renderer.Dispose();
        renderer = new Renderer(s, dpi);
        timer.Interval = 1000; // a primeira leitura vem logo; depois vale o intervalo escolhido
        data = metrics.Read(s);
        shadowSize = Size.Empty;
        foreach (var m in mirrors)
        {
            m.Pen.Dispose();
            m.Pen = new Renderer(s, dpi);
            m.ResetShadow();
        }
    }

    void Redraw(bool force)
    {
        string now = string.Join("|", data.Select(m => m.Key + m.Value + m.Detail));
        if (!force && now == shown) return; // nada mudou na tela
        shown = now;
        SyncMirrors();
        // Desenha todas as telas ao mesmo tempo e só depois mostra, para as cópias andarem juntas.
        var size = renderer.Measure(data);
        var area = Screen.FromRectangle(new Rectangle(place, size)).Bounds;
        var images = new Bitmap[mirrors.Count + 1];
        var spots = new[] { place }.Concat(mirrors.Select(m => Carry(place, size, area, m.Area))).ToArray();
        Parallel.For(0, images.Length, i => images[i] = (i == 0 ? renderer : mirrors[i - 1].Pen).Compose(wall.Copy, spots[i], data, force));

        if (size != shadowSize)
        {
            shadowSize = size;
            using (var sh = renderer.Shadow(size, out shadowMargin)) shadow.Push(sh, ShadowPlace());
        }
        else if (force) shadow.Location = ShadowPlace();
        Push(images[0], place);
        for (int i = 0; i < mirrors.Count; i++) mirrors[i].Draw(images[i + 1], spots[i + 1]);
        foreach (var image in images) image.Dispose();
        if (force) lastGlass = Environment.TickCount;
    }

    Point ShadowPlace() { return new Point(place.X - shadowMargin, place.Y - shadowMargin); }

    // Gera uma imagem do widget sobre o papel de parede, para conferir o visual sem abrir a janela.
    public void SavePng(string path)
    {
        const int margin = 70;
        System.Threading.Thread.Sleep(1200); // CPU, GPU e rede precisam de duas leituras
        data = metrics.Read(s);
        int sm;
        using (var widget = renderer.Compose(wall.Copy, place, data, true))
        using (var sh = renderer.Shadow(widget.Size, out sm))
        {
            int w = widget.Width + margin * 2, h = widget.Height + margin * 2;
            using (var canvas = Renderer.ToBitmap(wall.Pixels(new Rectangle(place.X - margin, place.Y - margin, w, h)), w, h))
            {
                using (var gr = Graphics.FromImage(canvas))
                {
                    gr.DrawImage(sh, margin - sm, margin - sm, sh.Width, sh.Height);
                    gr.DrawImage(widget, margin, margin, widget.Width, widget.Height);
                }
                canvas.Save(path, ImageFormat.Png);
            }
        }
    }
}
