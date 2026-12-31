using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using D = System.Drawing;
using G = System.Drawing.Drawing2D;
using Screen = System.Windows.Forms.Screen;

// Página Posição: os monitores como estão arrumados no Windows, com a área de trabalho ao vivo e o widget por cima.
// Tudo que fica por cima (grade e widget) é um desenho só, "cover": o LiveDesktop o mostra sobre a barra de tarefas e,
// se o Windows recusar as miniaturas, ele continua aparecendo sobre o papel de parede.
partial class SettingsWindow
{
    const int Bezel = 5; // moldura do monitor

    readonly DispatcherTimer trackTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
    readonly DispatcherTimer liveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
    LiveDesktop live;
    Image[] backs = new Image[0]; // a área de trabalho de cada monitor da prévia
    int[][] backPixels = new int[0][]; // o que cada uma mostra, para só trocar quando mudar
    bool shooting, wallDark;
    int shotAt; // quando a área de trabalho foi desenhada pela última vez
    bool shootNow;
    Screen[] screens;
    Grid host;
    Canvas stage, stageBack;
    Image stageCover;
    RadioButton[] zones;
    TextBlock placeName;
    LiveDesktop.Pane[] panes = new LiveDesktop.Pane[0]; // "To" em pixels, a partir do canto de "stage"
    string stageKey;
    D.Size stageSize;
    D.Bitmap widgetShot, shadeShot;
    int shadeMargin, movedAt = Environment.TickCount - 1000;
    int hover = -1, focused = -1, pressed = -1; // lugar com o mouse, com o teclado e com o botão apertado
    int hoverPane;

    // Arraste na prévia. O widget de verdade só anda ao soltar.
    bool dragging, dragMoved;
    int dragPane;
    double grabX, grabY; // ponto por onde o widget foi pego, de 0 a 1
    Point dragFrom;
    string spotBefore = "";
    D.Point? placeBefore;

    static Screen[] SortedScreens() { return Screen.AllScreens.OrderBy(x => x.Bounds.X).ThenBy(x => x.Bounds.Y).ToArray(); }

    static string ScreenName(Screen x) { return "Tela " + new string(x.DeviceName.Where(char.IsDigit).ToArray()); }

    bool Everywhere { get { return s.Mirror && screens.Length > 1; } }

    FrameworkElement PlacePage()
    {
        stageKey = null;
        stage = new Stage { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Focusable = true, UseLayoutRounding = false, Background = Brushes.Transparent };
        stage.SetResourceReference(FocusVisualStyleProperty, "Ring");
        AutomationProperties.SetName(stage, "Prévia da tela");
        stageBack = new Canvas { IsHitTestVisible = false };
        stageCover = new Image { IsHitTestVisible = false, Stretch = Stretch.Fill };
        stage.Children.Add(stageBack);
        stage.Children.Add(stageCover);
        zones = new RadioButton[9];
        for (int i = 0; i < 9; i++)
        {
            int n = i;
            var z = zones[i] = new RadioButton { GroupName = "Lugar na tela" };
            z.SetResourceReference(StyleProperty, "Zone");
            AutomationProperties.SetName(z, Spots.Labels[i + 1]);
            sync.Add(() => { z.IsChecked = s.Spot == Spots.Names[n + 1]; z.IsEnabled = !s.Locked; });
            z.Checked += (o, e) => { if (!syncing) ChooseSpot(Spots.Names[n + 1]); };
            z.GotKeyboardFocus += (o, e) => { focused = n; PaintCover(); };
            z.LostKeyboardFocus += (o, e) => { focused = -1; PaintCover(); };
            stage.Children.Add(z);
        }
        stage.MouseLeftButtonDown += (o, e) => { stage.Focus(); e.Handled = true; if (Grab(e.GetPosition(stage))) stage.CaptureMouse(); };
        stage.MouseMove += (o, e) => Drag(e.GetPosition(stage));
        stage.MouseLeftButtonUp += (o, e) => stage.ReleaseMouseCapture();
        stage.LostMouseCapture += (o, e) => LetGo(Mouse.GetPosition(stage));
        stage.MouseLeave += (o, e) => { if (hover < 0) return; hover = -1; PaintCover(); };
        stage.KeyDown += (o, e) =>
        {
            if (!stage.IsKeyboardFocused) return;
            int step = Keyboard.Modifiers == ModifierKeys.Shift ? 10 : 1;
            int dx = e.Key == Key.Left ? -step : e.Key == Key.Right ? step : 0, dy = e.Key == Key.Up ? -step : e.Key == Key.Down ? step : 0;
            if (dx == 0 && dy == 0) return;
            e.Handled = true;
            if (s.Locked) return;
            var before = place;
            MoveTo(new D.Point(place.X + dx, place.Y + dy), Here().Bounds);
            if (place != before) Release();
        };

        host = new Grid();
        host.Children.Add(stage);
        host.SizeChanged += (o, e) => { if (e.WidthChanged) QueueDraw(); };
        placeName = new TextBlock { FontWeight = FontWeights.SemiBold };
        placeName.SetResourceReference(TextBlock.ForegroundProperty, "Hi");
        sync.Add(ShowPlace);
        var now = new StackPanel();
        now.Children.Add(Small("Lugar atual"));
        now.Children.Add(placeName);
        var tip = Small("Setas movem 1 pixel;\ncom Shift, 10");
        tip.TextAlignment = TextAlignment.Right;
        tip.VerticalAlignment = VerticalAlignment.Bottom;
        tip.HorizontalAlignment = HorizontalAlignment.Right;
        var foot = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        foot.Children.Add(now);
        foot.Children.Add(tip);
        var inside = new StackPanel { Margin = new Thickness(16) };
        inside.Children.Add(host);
        inside.Children.Add(foot);
        var card = Frame(inside);

        // Com mais de um monitor, escolhe em qual o widget aparece, ou em todos. A ordem é a do Windows.
        var cards = new List<UIElement>();
        if (screens.Length > 1)
        {
            var note = Small("");
            sync.Add(() => note.Text = s.Mirror ? "O widget aparece nas " + screens.Length + " telas, no mesmo lugar em cada uma." : Here().Primary ? "Tela principal" : "Tela secundária");
            var pick = Segments("Tela", screens.Select(ScreenName).Concat(new[] { "Todas" }).ToArray(),
                i => i == screens.Length ? s.Mirror : !s.Mirror && screens[i].DeviceName == Here().DeviceName,
                i => { s.Mirror = i == screens.Length; if (!s.Mirror) MoveToScreen(i); });
            sync.Add(() => { pick.IsEnabled = !s.Locked; pick.Opacity = s.Locked ? 0.45 : 1; });
            cards.Add(Card("desktop", "Tela", pick, note));
        }
        var full = SwitchLine("Tela cheia", "Cresce até caber no monitor", () => s.Spot == "full", FullScreen);
        sync.Add(() => { full.IsEnabled = !s.Locked; full.Opacity = s.Locked ? 0.45 : 1; });
        cards.Add(Rows(full, SwitchLine("Travar a posição", "Evita mover sem querer", "Locked")));
        var right = Stack(16, cards.ToArray());
        if (stacked) return Stack(16, card, right);

        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(248) });
        Grid.SetColumn(right, 2);
        card.VerticalAlignment = VerticalAlignment.Top;
        g.Children.Add(card);
        g.Children.Add(right);
        return g;
    }

    void ShowPlace()
    {
        placeName.Text = (s.Spot == "" ? "Livre, onde você soltou" : Spots.Labels[Spots.Index(s.Spot)]) + (s.Locked ? " (travado)" : "");
    }

    // ---------- Mudar de lugar ----------

    void FullScreen(bool on)
    {
        if (on) { spotBefore = s.Spot; placeBefore = place; ChooseSpot("full"); return; }
        if (spotBefore != "") { ChooseSpot(spotBefore); return; }
        if (placeBefore == null) { ChooseSpot("top-right"); return; }
        Unpin();
        MoveTo(placeBefore.Value, Here().Bounds);
        Release();
    }

    void ChooseSpot(string spot)
    {
        var work = Here().WorkingArea;
        s.Spot = spot;
        Resize();
        movedAt = Environment.TickCount;
        if (Program.WidgetSpot(Spots.Index(spot)) < 0) // widget fechado: grava daqui
        {
            place = Spots.At(spot, size, work);
            Settings.SavePlace(place.X, place.Y, spot);
        }
        else Program.WidgetPlace(out place);
        s.X = place.X; s.Y = place.Y;
        Sync();
    }

    // Refaz o desenhista e mede o widget com o lugar atual (a tela cheia muda o tamanho).
    void Resize()
    {
        DropPen();
        Spots.Fit(s, data, dpi, Here());
        pen = new Renderer(s, dpi);
        size = pen.Measure(data);
    }

    void Unpin()
    {
        bool full = s.Spot == "full";
        s.Spot = "";
        if (full) Resize();
        Sync();
    }

    Screen Here() { return Screen.FromRectangle(new D.Rectangle(place, size)); }

    // Acompanha o widget de verdade, inclusive quando ele é arrastado na área de trabalho.
    void Track()
    {
        if (WindowState == WindowState.Minimized || dragging || Environment.TickCount - movedAt < 400) return;
        D.Point at;
        if (!Program.WidgetPlace(out at)) // widget fechado: usa a posição gravada
        {
            var area = Screen.PrimaryScreen.WorkingArea;
            at = double.IsNaN(s.X) || double.IsNaN(s.Y) ? new D.Point(area.Right - size.Width - 24, area.Top + 24) : new D.Point((int)s.X, (int)s.Y);
            if (s.Spot != "") at = Spots.At(s.Spot, size, Screen.FromPoint(at).WorkingArea);
        }
        if (at == place) return;
        string before = Here().DeviceName;
        place = at;
        int spot = Program.WidgetSpot(Program.AskSpot);
        string now = spot < 0 ? s.Spot : Spots.Names[spot];
        if (now != s.Spot) { s.Spot = now; Sync(); }
        else if (Here().DeviceName != before) Sync();
        else QueueDraw();
    }

    // Muda o lugar só na prévia, sem deixar o widget passar das bordas da tela. Release leva o de verdade.
    void MoveTo(D.Point p, D.Rectangle area)
    {
        p.X = Math.Max(area.Left, Math.Min(Math.Max(area.Left, area.Right - size.Width), p.X));
        p.Y = Math.Max(area.Top, Math.Min(Math.Max(area.Top, area.Bottom - size.Height), p.Y));
        movedAt = Environment.TickCount;
        if (p == place) return;
        if (s.Spot != "") Unpin();
        place = p;
        QueueDraw();
    }

    // Com o widget aberto, é ele quem grava a posição.
    void Release()
    {
        movedAt = Environment.TickCount;
        s.X = place.X; s.Y = place.Y;
        Program.MoveWidget(place);
        D.Point at;
        if (!Program.WidgetPlace(out at)) Settings.SavePlace(place.X, place.Y, s.Spot);
    }

    void MoveToScreen(int i)
    {
        string spot = s.Spot;
        MoveTo(LayeredForm.Carry(place, size, Here().Bounds, screens[i].Bounds), screens[i].Bounds);
        Release();
        if (spot != "") ChooseSpot(spot);
    }

    // ---------- Mouse ----------

    // Onde o widget aparece num monitor: o dele mesmo ou, espelhado, a cópia.
    D.Point PlaceIn(D.Rectangle area)
    {
        var here = Here();
        return area == here.Bounds ? place : s.Spot == "" ? LayeredForm.Carry(place, size, here.Bounds, area) : Spots.At(s.Spot, size, Screen.FromRectangle(area).WorkingArea);
    }

    static double ScaleOf(LiveDesktop.Pane p) { return (double)p.To.Width / p.Area.Width; }

    // Ponto do mouse em pixels da tela de verdade.
    D.PointF OnScreen(Point p, int pane)
    {
        var v = panes[pane];
        return new D.PointF((float)(v.Area.X + (p.X * dpi - v.To.X) / ScaleOf(v)), (float)(v.Area.Y + (p.Y * dpi - v.To.Y) / ScaleOf(v)));
    }

    int PaneAt(Point p)
    {
        for (int i = 0; i < panes.Length; i++) if (panes[i].To.Contains((int)(p.X * dpi), (int)(p.Y * dpi))) return i;
        return -1;
    }

    bool OverWidget(Point p, int pane) { return new D.RectangleF(PlaceIn(panes[pane].Area), size).Contains(OnScreen(p, pane)); }

    int ZoneAt(Point p, int pane)
    {
        var work = Screen.FromRectangle(panes[pane].Area).WorkingArea;
        var at = OnScreen(p, pane);
        int c = (int)Math.Max(0, Math.Min(2, (at.X - work.X) * 3 / work.Width)), l = (int)Math.Max(0, Math.Min(2, (at.Y - work.Y) * 3 / work.Height));
        return l * 3 + c;
    }

    // Botão apertado: pega o widget ou marca o lugar. Devolve false se não há o que fazer ali.
    bool Grab(Point p)
    {
        int pane = PaneAt(p);
        if (pane < 0 || s.Locked) return false;
        dragging = dragMoved = false;
        dragPane = pane;
        dragFrom = p;
        pressed = ZoneAt(p, pane);
        if (OverWidget(p, pane))
        {
            var at = PlaceIn(panes[pane].Area);
            var on = OnScreen(p, pane);
            grabX = (on.X - at.X) / size.Width;
            grabY = (on.Y - at.Y) / size.Height;
            dragging = true;
        }
        return true;
    }

    void Drag(Point p)
    {
        if (dragging)
        {
            if (!dragMoved && Math.Abs(p.X - dragFrom.X) < 4 && Math.Abs(p.Y - dragFrom.Y) < 4) return;
            dragMoved = true;
            hover = -1;
            if (s.Spot == "full") Unpin(); // encolhe com o mouse no mesmo ponto do widget
            var area = panes[dragPane].Area;
            var on = OnScreen(p, dragPane);
            var to = new D.Point((int)Math.Round(on.X - size.Width * grabX), (int)Math.Round(on.Y - size.Height * grabY));
            var here = Here().Bounds;
            MoveTo(area == here ? to : LayeredForm.Carry(to, size, area, here), here);
            return;
        }
        int pane = PaneAt(p);
        bool over = pane >= 0 && s.Spot != "full" && OverWidget(p, pane);
        int zone = pane < 0 || over || s.Locked ? -1 : ZoneAt(p, pane);
        stage.Cursor = pane < 0 || s.Locked ? Cursors.Arrow : over ? Cursors.SizeAll : Cursors.Hand;
        if (zone == hover && pane == hoverPane) return;
        hover = zone;
        hoverPane = pane;
        PaintCover();
    }

    void LetGo(Point p)
    {
        bool held = dragging, moved = dragMoved;
        int zone = pressed;
        dragging = dragMoved = false;
        pressed = -1;
        if (held && moved) { Release(); Sync(); return; }
        if (zone < 0 || held && s.Spot != "full") return;
        if (PaneAt(p) == dragPane && ZoneAt(p, dragPane) == zone) ChooseSpot(Spots.Names[zone + 1]);
    }

    // ---------- Desenho ----------

    void DrawStage(bool fresh)
    {
        if (host.ActualWidth < 60) return;
        Arrange();
        // Enquanto espera o desenho, o Windows poderia entregar outros eventos (como a troca de janela) e a prévia
        // usaria uma imagem pela metade. Por isso eles aguardam, e a imagem antiga só sai depois que a nova fica pronta.
        D.Bitmap oldWidget = widgetShot, oldShade = null;
        using (Dispatcher.DisableProcessing())
        {
            widgetShot = pen.Compose(wall.Copy, place, data, fresh);
            if (fresh || shadeShot == null)
            {
                oldShade = shadeShot;
                shadeShot = pen.Shadow(size, out shadeMargin);
            }
        }
        if (oldWidget != null) oldWidget.Dispose();
        if (oldShade != null) oldShade.Dispose();
        if (fresh || dragging) glassAt = Environment.TickCount;
        PaintCover();
    }

    // Distribui os monitores na mesma arrumação e proporção do Windows, com espaço para a moldura e o nome.
    void Arrange()
    {
        var shown = Everywhere ? screens : new[] { Here() };
        double tall = Math.Max(200, Math.Min(460, ActualHeight - 330));
        string key = string.Join("|", shown.Select(x => x.DeviceName + x.Bounds + x.WorkingArea)) + "|" + host.ActualWidth + "|" + tall;
        if (key == stageKey) return;
        stageKey = key;

        var all = shown[0].Bounds;
        foreach (var x in shown) all = D.Rectangle.Union(all, x.Bounds);
        int n = shown.Length;
        int[] col = new int[n], row = new int[n];
        for (int pass = 0; pass < n; pass++)
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    if (shown[j].Bounds.Right <= shown[i].Bounds.Left) col[i] = Math.Max(col[i], col[j] + 1);
                    if (shown[j].Bounds.Bottom <= shown[i].Bounds.Top) row[i] = Math.Max(row[i], row[j] + 1);
                }
        double stepX = Bezel * 2 + 8, foot = n > 1 ? 24 : 18, stepY = Bezel * 2 + foot + 6;
        double scale = Math.Min((host.ActualWidth - Bezel * 2 - col.Max() * stepX) / all.Width, (tall - Bezel * 2 - foot - row.Max() * stepY) / all.Height);

        panes = new LiveDesktop.Pane[n];
        backs = new Image[n];
        backPixels = new int[n][];
        shootNow = wallDark = true;
        stageBack.Children.Clear();
        double right = 0, bottom = 0;
        for (int i = 0; i < n; i++)
        {
            var area = shown[i].Bounds;
            var to = new D.Rectangle((int)Math.Round((Bezel + (area.X - all.X) * scale + col[i] * stepX) * dpi), (int)Math.Round((Bezel + (area.Y - all.Y) * scale + row[i] * stepY) * dpi),
                (int)Math.Round(area.Width * scale * dpi), (int)Math.Round(area.Height * scale * dpi));
            panes[i] = new LiveDesktop.Pane { Area = area, To = to };
            double x = to.X / dpi, y = to.Y / dpi, w = to.Width / dpi, h = to.Height / dpi;
            Put(new Border { Width = w + Bezel * 2, Height = h + Bezel * 2, CornerRadius = new CornerRadius(6), Background = Solid("#0A0A0A") }, x - Bezel, y - Bezel);
            BitmapSource picture;
            using (var img = Renderer.ToBitmap(wall.Pixels(area), area.Width, area.Height))
            {
                wallDark &= DesktopShot.Blank(img);
                picture = BitmapSource.Create(to.Width, to.Height, 96, 96, PixelFormats.Bgr32, null, Resize(img, to.Width, to.Height), to.Width * 4);
            }
            Put(backs[i] = new Image { Source = picture, Width = w, Height = h, Stretch = Stretch.Fill }, x, y);
            // Lugar da barra de tarefas, para quando só o papel de parede aparece.
            var work = shown[i].WorkingArea;
            double k = w / area.Width;
            Put(new Path { Fill = Solid("#A6101018"), Data = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, w, h)),
                new RectangleGeometry(new Rect((work.X - area.X) * k, (work.Y - area.Y) * k, work.Width * k, work.Height * k))) }, x, y);
            if (n > 1)
            {
                var name = Small(ScreenName(shown[i]) + (shown[i].Primary ? " (principal)" : ""));
                name.Width = w;
                name.TextAlignment = TextAlignment.Center;
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                name.TextWrapping = TextWrapping.NoWrap;
                Put(name, x, y + h + Bezel + 5);
            }
            else
            {
                Put(new Rectangle { Width = w * 0.08, Height = 14, Fill = Solid("#0A0A0A") }, x + w * 0.46, y + h + Bezel);
                Put(new Rectangle { Width = w * 0.22, Height = 4, Fill = Solid("#0A0A0A") }, x + w * 0.39, y + h + Bezel + 14);
            }
            right = Math.Max(right, x + w + Bezel);
            bottom = Math.Max(bottom, y + h + Bezel + foot);
        }
        glassAt = Environment.TickCount;
        stage.Width = right;
        stage.Height = bottom;
        stageSize = new D.Size((int)Math.Ceiling(right * dpi), (int)Math.Ceiling(bottom * dpi));
        stageCover.Width = stageSize.Width / dpi;
        stageCover.Height = stageSize.Height / dpi;

        // Os botões invisíveis dos lugares ficam no monitor do widget.
        string main = Here().DeviceName;
        int m = Math.Max(0, Array.FindIndex(shown, x => x.DeviceName == main));
        for (int i = 0; i < 9; i++)
        {
            var z = ZoneBox(m, i);
            zones[i].Width = z.Width / dpi;
            zones[i].Height = z.Height / dpi;
            Canvas.SetLeft(zones[i], z.X / dpi);
            Canvas.SetTop(zones[i], z.Y / dpi);
        }
    }

    void Put(UIElement e, double x, double y)
    {
        Canvas.SetLeft(e, x);
        Canvas.SetTop(e, y);
        stageBack.Children.Add(e);
    }

    // Retângulo de um lugar dentro de "stage", em pixels.
    D.Rectangle ZoneBox(int pane, int zone)
    {
        var p = panes[pane];
        var work = Screen.FromRectangle(p.Area).WorkingArea;
        double k = ScaleOf(p), x = p.To.X + (work.X - p.Area.X) * k, y = p.To.Y + (work.Y - p.Area.Y) * k, w = work.Width * k / 3, h = work.Height * k / 3;
        int c = zone % 3, l = zone / 3;
        return D.Rectangle.FromLTRB((int)(x + c * w), (int)(y + l * h), (int)(x + (c + 1) * w), (int)(y + (l + 1) * h));
    }

    void PaintCover()
    {
        if (host == null || panes.Length == 0 || widgetShot == null) return;
        using (var bmp = new D.Bitmap(stageSize.Width, stageSize.Height, D.Imaging.PixelFormat.Format32bppPArgb))
        {
            using (var g = D.Graphics.FromImage(bmp))
            {
                g.TextRenderingHint = D.Text.TextRenderingHint.AntiAlias;
                g.InterpolationMode = G.InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = G.PixelOffsetMode.HighQuality;
                for (int i = 0; i < panes.Length; i++)
                {
                    g.SetClip(panes[i].To);
                    if (!s.Locked) PaintGrid(g, i);
                    double k = ScaleOf(panes[i]);
                    var at = PlaceIn(panes[i].Area);
                    float x = (float)(panes[i].To.X + (at.X - panes[i].Area.X) * k), y = (float)(panes[i].To.Y + (at.Y - panes[i].Area.Y) * k), m = (float)(shadeMargin * k);
                    g.DrawImage(shadeShot, x - m, y - m, (float)(shadeShot.Width * k), (float)(shadeShot.Height * k));
                    g.DrawImage(widgetShot, x, y, (float)(widgetShot.Width * k), (float)(widgetShot.Height * k));
                }
                g.ResetClip();
            }
            stageCover.Source = Source(bmp);
            if (live != null) live.SetCover(bmp);
        }
        UpdateLive();
        var area = Here().Bounds;
        AutomationProperties.SetHelpText(stage, "Widget em X " + (place.X - area.X) + ", Y " + (place.Y - area.Y));
    }

    void PaintGrid(D.Graphics g, int pane)
    {
        var first = ZoneBox(pane, 0);
        var last = ZoneBox(pane, 8);
        using (var dark = new D.Pen(D.Color.FromArgb(50, 0, 0, 0)))
        using (var line = new D.Pen(D.Color.FromArgb(110, 255, 255, 255)) { DashPattern = new[] { 4f, 4f } })
            foreach (var p in new[] { dark, line })
            {
                foreach (int x in new[] { first.Right, last.Left }) g.DrawLine(p, x, first.Top, x, last.Bottom);
                foreach (int y in new[] { first.Bottom, last.Top }) g.DrawLine(p, first.Left, y, last.Right, y);
            }
        int zone = hover >= 0 && hoverPane == pane ? hover : hover < 0 && zones[0].IsLoaded && focused >= 0 && panes[pane].Area == Here().Bounds ? focused : -1;
        if (zone < 0) return;
        var z = ZoneBox(pane, zone);
        using (var fill = new D.SolidBrush(D.Color.FromArgb(70, 6, 111, 209)))
        using (var edge = new D.Pen(D.Color.FromArgb(230, 106, 169, 227), (float)(2 * dpi)) { Alignment = G.PenAlignment.Inset })
        {
            g.FillRectangle(fill, z);
            g.DrawRectangle(edge, z);
        }
        using (var font = new D.Font("Segoe UI Semibold", (float)(12 * dpi), D.FontStyle.Regular, D.GraphicsUnit.Pixel))
        using (var middle = new D.StringFormat { Alignment = D.StringAlignment.Center, LineAlignment = D.StringAlignment.Center })
        using (var back = new D.SolidBrush(D.Color.FromArgb(190, 10, 10, 10)))
        {
            string label = Spots.Labels[zone + 1];
            var t = g.MeasureString(label, font, z.Width, middle);
            g.FillRectangle(back, z.X + (z.Width - t.Width) / 2 - 3, z.Y + (z.Height - t.Height) / 2 - 2, t.Width + 6, t.Height + 4);
            g.DrawString(label, font, D.Brushes.White, z, middle);
        }
    }

    // ---------- Ao vivo ----------

    // A prévia só trabalha com a página aberta, a janela visível e nenhuma pergunta por cima.
    void SwitchLive()
    {
        bool on = live != null && host != null && question == null && WindowState != WindowState.Minimized;
        if (on == liveTimer.IsEnabled) return;
        if (on) { liveTimer.Start(); UpdateLive(); }
        else { liveTimer.Stop(); if (live != null) live.Clear(); }
    }

    void UpdateLive()
    {
        if (live == null || !liveTimer.IsEnabled || host == null || panes.Length == 0 || stageCover.Source == null || !stage.IsVisible || !stage.IsDescendantOf(root)) return;
        var corner = stage.TranslatePoint(new Point(), root);
        int x = (int)Math.Round(corner.X * dpi), y = (int)Math.Round(corner.Y * dpi);
        var top = view.TranslatePoint(new Point(), root);
        var clip = new D.Rectangle((int)(top.X * dpi), (int)(top.Y * dpi), (int)(view.ViewportWidth * dpi), (int)(view.ViewportHeight * dpi));
        var placed = panes.Select(p => { var to = p.To; to.Offset(x, y); return new LiveDesktop.Pane { Area = p.Area, To = to }; }).ToArray();
        live.Update(placed, new D.Rectangle(new D.Point(x, y), stageSize), clip);
        if (!shooting && !dragging && (shootNow || Environment.TickCount - shotAt > 3000)) ShootDesktop();
    }

    // Atualiza os ícones e o papel de parede da prévia, fora da linha da janela para ela não engasgar.
    void ShootDesktop()
    {
        var to = panes;
        var images = backs;
        bool dark = wallDark;
        shooting = true;
        shootNow = false;
        shotAt = Environment.TickCount;
        // Uma linha só para isso, que acaba em seguida: as reaproveitadas pelo sistema guardam o que o Windows cria nelas.
        var worker = new Thread(() =>
        {
            var pictures = new int[to.Length][];
            try
            {
                D.Point origin;
                using (var all = DesktopShot.Take(dark, out origin))
                    for (int i = 0; all != null && i < to.Length; i++)
                    {
                        var part = to[i].Area;
                        part.Offset(-origin.X, -origin.Y);
                        if (!new D.Rectangle(new D.Point(), all.Size).Contains(part)) continue;
                        using (var img = all.Clone(part, all.PixelFormat))
                            pictures[i] = Resize(img, to[i].To.Width, to[i].To.Height);
                    }
            }
            catch (Exception) { } // sem o desenho, fica o papel de parede
            // A imagem do WPF nasce aqui, na linha da janela: em outra, cada uma deixaria uma janela oculta para trás.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                shooting = false;
                for (int i = 0; images == backs && i < images.Length; i++)
                {
                    if (pictures[i] == null || (backPixels[i] != null && pictures[i].SequenceEqual(backPixels[i]))) continue;
                    backPixels[i] = pictures[i];
                    images[i].Source = BitmapSource.Create(to[i].To.Width, to[i].To.Height, 96, 96, PixelFormats.Bgr32, null, pictures[i], to[i].To.Width * 4);
                }
            }));
        });
        worker.IsBackground = true;
        worker.Start();
    }
}

// Área da prévia, visível também para leitores de tela.
class Stage : Canvas
{
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer()
    {
        return new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this);
    }
}
