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
    Tray tray;
    List<Metric> data = new List<Metric>();
    string shown = "";
    Size shadowSize, drawn; // drawn = tamanho que está na tela agora
    int shadowMargin, lastGlass, rows;
    bool dragging, moved;
    Point grab, place;

    public WidgetForm(Settings settings) : base(WindowTitle, 0)
    {
        s = settings;
        using (var g = Graphics.FromHwnd(IntPtr.Zero)) dpi = g.DpiX / 96.0;
        ContextMenu = CreateMenu();
        FormClosing += (o, e) => { ClosedByUser = true; if (placeTimer.Enabled) SavePlace(); };
        placeTimer.Tick += (o, e) => SavePlace();
        timer.Tick += (o, e) =>
        {
            Size before = renderer.Measure(data);
            timer.Interval = (int)(s.Interval * 1000);
            data = metrics.Read(s);
            if (s.Spot == "full" && data.Count != rows) Prepare(); // um disco entrou ou saiu
            else if (s.Spot == "" && !dragging) KeepEdge(before, renderer.Measure(data));
            Redraw(false);
        };
        wallTimer.Tick += (o, e) =>
        {
            if (wall.Update()) Redraw(true);
            else if (Environment.TickCount - lastGlass > 4000 && !dragging)
            {
                renderer.Rest();
                foreach (var m in mirrors) m.Pen.Rest();
                wall.Release(); // por último: é ele que manda recolher tudo
            }
        };
        wall.Update();
        Prepare();
        Settle();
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
        SyncTray();
    }

    void SyncTray()
    {
        if (s.ShowTray && tray == null) tray = new Tray(CreateMenu(), () => data);
        else if (!s.ShowTray && tray != null) { tray.Dispose(); tray = null; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            timer.Dispose();
            wallTimer.Dispose();
            placeTimer.Dispose();
            metrics.Dispose();
            wall.Release();
            if (tray != null) tray.Dispose();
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
            string spot = s.Spot; // o dono do lugar é o widget
            s = Settings.TryLoad() ?? s; // arquivo ocupado: fica como está
            s.Spot = spot;
            Prepare();
            if (s.Spot == "") KeepEdge(before, renderer.Measure(data));
            Redraw(true);
            SyncTray();
            return;
        }
        if (m.Msg == Program.MoveMessage)
        {
            MoveTo(new Point((int)m.WParam.ToInt64(), (int)m.LParam.ToInt64()));
            return;
        }
        if (m.Msg == Program.SpotMessage)
        {
            int index = (int)m.WParam.ToInt64();
            if (index >= 0 && index < Spots.Names.Length) SetSpot(Spots.Names[index]);
            m.Result = new IntPtr(Spots.Index(s.Spot));
            return;
        }
        if (m.Msg == 0x1A && tray != null) tray.Refresh(); // WM_SETTINGCHANGE
        if (m.Msg == 0x7E) BeginInvoke(new Action(ScreensChanged)); // WM_DISPLAYCHANGE
        base.WndProc(ref m);
    }

    void SetSpot(string spot)
    {
        bool resize = s.Spot == "full" || spot == "full";
        s.Spot = spot;
        if (resize) Prepare();
        Redraw(true);
        placeTimer.Stop();
        placeTimer.Start();
    }

    // Arrastar solta o widget do lugar pronto. Devolve false enquanto o movimento for só um tremor do clique.
    // Saindo da tela cheia o widget encolhe, e o ponto por onde ele foi pego encolhe junto.
    public bool Unpin(ref Point grab, Point at, Point from)
    {
        if (s.Spot == "") return true;
        if (Math.Abs(at.X - from.X) < 6 && Math.Abs(at.Y - from.Y) < 6) return false;
        var before = renderer.Measure(data);
        bool full = s.Spot == "full";
        s.Spot = "";
        if (!full) return true;
        Prepare();
        var now = renderer.Measure(data);
        grab = new Point(grab.X * now.Width / before.Width, grab.Y * now.Height / before.Height);
        return true;
    }

    // Mantém o widget no lugar pronto escolhido. Devolve true se ele precisou se mexer.
    bool Pin()
    {
        if (s.Spot == "") return false;
        var size = renderer.Measure(data);
        // A tela é a do tamanho anterior: ao crescer, o widget pode avançar sobre o monitor vizinho antes de se ajeitar.
        var spot = Spots.At(s.Spot, size, Screen.FromRectangle(new Rectangle(place, drawn.IsEmpty ? size : drawn)).WorkingArea);
        if (spot == place) return false;
        place = spot;
        return true;
    }

    void MoveTo(Point p)
    {
        bool full = s.Spot == "full";
        s.Spot = "";
        if (full) Prepare();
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
        Settle();
        Redraw(true);
    }

    // Vai para o lugar gravado. Na tela cheia, o tamanho depende da tela em que ele caiu.
    void Settle()
    {
        place = StartPlace();
        drawn = Size.Empty;
        if (s.Spot == "full") Prepare();
        Pin();
    }

    void SavePlace()
    {
        placeTimer.Stop();
        s.X = place.X; s.Y = place.Y;
        Settings.SavePlace(place.X, place.Y, s.Spot);
    }

    public static void OpenSettings()
    {
        using (Process.Start(Assembly.GetExecutingAssembly().Location, "--settings")) { }
    }

    // O mouse parou em cima ou apertou: um arraste pode vir aí.
    public void Warm()
    {
        if (s.Locked) return;
        lastGlass = Environment.TickCount;
        wall.Warm();
    }

    protected override void OnMouseHover(EventArgs e)
    {
        base.OnMouseHover(e);
        Warm();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        if (e.Clicks == 2) { dragging = false; OpenSettings(); return; }
        dragging = !s.Locked;
        Warm();
        moved = false;
        grab = e.Location;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!dragging) return;
        if (!Capture) { OnMouseUp(e); return; } // o Windows tirou o mouse no meio do arraste
        Pace.Wait();
        var p = Cursor.Position;
        p.Offset(-grab.X, -grab.Y);
        if (p == place || !Unpin(ref grab, p, place)) return;
        place = Cursor.Position;
        place.Offset(-grab.X, -grab.Y);
        moved = true;
        Redraw(true);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!dragging) return;
        dragging = false;
        if (moved) SavePlace();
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
        timer.Interval = 1000; // a primeira leitura vem logo; depois vale o intervalo escolhido
        data = metrics.Read(s);
        rows = data.Count;
        Spots.Fit(s, data, dpi, Screen.FromRectangle(new Rectangle(place, renderer == null ? Size.Empty : renderer.Measure(data))));
        if (renderer != null) renderer.Dispose();
        renderer = new Renderer(s, dpi);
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
        if (Pin()) force = true;
        string now = string.Join("|", data.Select(m => m.Key + m.Value + m.Detail));
        if (!force && now == shown) return; // nada mudou na tela
        shown = now;
        SyncMirrors();
        // Desenha todas as telas ao mesmo tempo e só depois mostra, para as cópias andarem juntas.
        var size = renderer.Measure(data);
        var area = Screen.FromRectangle(new Rectangle(place, size)).Bounds;
        var images = new Bitmap[mirrors.Count + 1];
        var spots = new[] { place }.Concat(mirrors.Select(m => s.Spot == "" ? Carry(place, size, area, m.Area) : Spots.At(s.Spot, size, Screen.FromRectangle(m.Area).WorkingArea))).ToArray();
        Parallel.For(0, images.Length, i => images[i] = (i == 0 ? renderer : mirrors[i - 1].Pen).Compose(wall.Copy, spots[i], data, force));

        if (size != shadowSize)
        {
            shadowSize = size;
            using (var sh = renderer.Shadow(size, out shadowMargin)) shadow.Push(sh, ShadowPlace());
        }
        else if (force) shadow.Location = ShadowPlace();
        Push(images[0], place);
        drawn = size;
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
