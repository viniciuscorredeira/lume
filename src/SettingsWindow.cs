using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using D = System.Drawing;
using Path = System.Windows.Shapes.Path;
using Screen = System.Windows.Forms.Screen;

// Ajustes do Lume. Segue o projeto "Ajustes do monitor em Liquid Glass": escuro, claro e janela estreita.
// Toda mudança aparece na hora na prévia e no widget, e é gravada sozinha.
class SettingsWindow : Window
{
    public const string WindowTitle = "Lume";
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attribute, ref int value, int size);

    enum Size3 { Wide, Medium, Narrow }

    readonly Settings s;
    readonly Metrics metrics = new Metrics();
    readonly DispatcherTimer saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
    readonly DispatcherTimer dataTimer = new DispatcherTimer();
    readonly List<Action> sync = new List<Action>(); // atualizam os controles a partir das preferências
    readonly Image backImage = new Image { Stretch = Stretch.Fill };
    readonly ScrollViewer view = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    StackPanel page;
    Size3 layout;
    bool syncing, light, previewPending, saveFailed;
    string forcedTheme;

    // Prévia
    readonly Wallpaper wall = new Wallpaper();
    readonly DispatcherTimer trackTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
    readonly double dpi;
    List<Metric> data;
    Renderer pen; // desenha com as preferências atuais; null = refazer
    Screen[] screens;
    Grid host;
    Canvas stage;
    Image stageBack, stageShadow, stageGlass;
    Path stageBar;
    TextBlock stageHint, saveWarning;
    string stageKey, shadeKey;
    double stageMax, stageScale = 1;
    int shadeMargin, movedAt = Environment.TickCount - 1000, wallAt = Environment.TickCount;
    D.Point place;
    D.Size size;

    static readonly string[] GlassFields = { "Blur", "Refraction", "Edge", "Chroma", "Glow", "Saturation", "Noise", "Tint" };
    static readonly string[] PresetNames = { "Vidro líquido", "Cristal", "Fosco", "Sólido" };
    static readonly double[][] Presets =
    {
        new[] { 4, 45, 34, 0.12, 0.55, 1.2, 0.01, 0.18 },
        new[] { 0, 70, 44, 0.24, 0.80, 1.3, 0.00, 0.06 },
        new[] { 22, 14, 20, 0.0, 0.35, 1.5, 0.05, 0.38 },
        new[] { 0, 0, 4, 0.0, 0.18, 1.0, 0.00, 1.0 }
    };

    // campo, nome, cor, desenho do ícone
    static readonly string[][] Items =
    {
        new[] { "ShowCpu", "CPU", "#0088FF", "M7 7h10v10H7zM10 3v4M14 3v4M10 17v4M14 17v4M3 10h4M3 14h4M17 10h4M17 14h4" },
        new[] { "ShowGpu", "GPU", "#7A4DFF", "M3 6h18v11H3zM6 17v3M10 17v3M13 11.5a2.5 2.5 0 1 0 5 0a2.5 2.5 0 1 0 -5 0M6.5 9.5v4" },
        new[] { "ShowRam", "RAM", "#1FA34A", "M3 7h18v9H3zM6 16v3M10 16v3M14 16v3M18 16v3M8 10v3M12 10v3M16 10v3" },
        new[] { "ShowVram", "VRAM (memória da GPU)", "#C13BD6", "M12 4l9 4.5l-9 4.5l-9 -4.5zM3 13l9 4.5l9 -4.5" },
        new[] { "ShowDisks", "Discos", "#6D6D74", "M5 5h14l2 9v5H3v-5zM3 14h18M17 16.7h0.01" },
        new[] { "ShowNet", "Rede", "#0A93B8", "M8 20V5M4 9l4 -4l4 4M16 4v15M12 15l4 4l4 -4" },
        new[] { "ShowUptime", "Tempo ligado", "#E06A00", "M3 12a9 9 0 1 0 18 0a9 9 0 1 0 -18 0M12 7v5l3.5 2" },
        new[] { "ShowTitle", "Nome do PC", "#E0304A", "M5 7V5h14v2M12 5v14M9 19h6" }
    };

    static readonly string[] TintColors = { "#1E2030", "Azul-noite", "#000000", "Preto", "#FFFFFF", "Branco", "#8CAAEE", "Azul", "#CA9EE6", "Lilás", "#81C8BE", "Verde-água", "#EF9F76", "Laranja" };
    static readonly string[] BarColors = { "#8CAAEE", "Azul", "#CA9EE6", "Lilás", "#F4B8E4", "Rosa", "#A6D189", "Verde", "#81C8BE", "Verde-água", "#EF9F76", "Laranja", "#FFFFFF", "Branco" };

    public SettingsWindow(Settings settings, string theme = null)
    {
        s = settings;
        forcedTheme = theme;
        Title = WindowTitle;
        Width = Math.Min(1340, SystemParameters.WorkArea.Width - 40);
        Height = Math.Min(980, SystemParameters.WorkArea.Height - 40);
        MinWidth = 380;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 17;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        UseLayoutRounding = true;

        using (var file = Assembly.GetExecutingAssembly().GetManifestResourceStream("Theme.xaml"))
        using (var reader = new StreamReader(file))
        {
            string xaml = reader.ReadToEnd();
            // Respeita o "Efeitos de animação" desligado no Windows.
            if (!SystemParameters.ClientAreaAnimation) xaml = System.Text.RegularExpressions.Regex.Replace(xaml, "Duration=\"[^\"]*\"", "Duration=\"0:0:0\"");
            Resources = (ResourceDictionary)XamlReader.Parse(xaml);
        }

        var veil = new Border();
        veil.SetResourceReference(Border.BackgroundProperty, "Veil");
        var root = new Grid { ClipToBounds = true };
        root.Children.Add(backImage);
        root.Children.Add(veil);
        root.Children.Add(view);
        Content = root;

        using (var g = D.Graphics.FromHwnd(IntPtr.Zero)) dpi = g.DpiX / 96.0;
        wall.Update();
        LoadBackground();
        ApplyTheme();
        data = metrics.Read(s);
        using (var probe = new Renderer(s, dpi)) size = probe.Measure(data);
        Build(LayoutFor(Width));
        root.SizeChanged += (o, e) => { var l = LayoutFor(root.ActualWidth); if (l != layout) Build(l); };

        saveTimer.Tick += (o, e) => Commit();
        dataTimer.Interval = TimeSpan.FromSeconds(1);
        dataTimer.Tick += (o, e) =>
        {
            dataTimer.Interval = TimeSpan.FromSeconds(s.Interval);
            if (WindowState == WindowState.Minimized) return;
            data = metrics.Read(s);
            if (Environment.TickCount - wallAt > 5000)
            {
                wallAt = Environment.TickCount;
                if (wall.Update()) { LoadBackground(); stageKey = null; DropPen(); }
            }
            QueuePreview();
        };
        dataTimer.Start();
        trackTimer.Tick += (o, e) => Track();
        trackTimer.Start();
        EventHandler rearranged = (o, e) => Dispatcher.BeginInvoke(new Action(() => { wall.Update(); DropPen(); Build(layout); }));
        SystemEvents.DisplaySettingsChanged += rearranged;
        UserPreferenceChangedEventHandler changed = (o, e) => Dispatcher.BeginInvoke(new Action(ApplyTheme));
        SystemEvents.UserPreferenceChanged += changed;
        SourceInitialized += (o, e) => ApplyTheme();
        Closed += (o, e) =>
        {
            SystemEvents.UserPreferenceChanged -= changed;
            SystemEvents.DisplaySettingsChanged -= rearranged;
            dataTimer.Stop();
            trackTimer.Stop();
            DropPen();
            metrics.Dispose();
            if (saveTimer.IsEnabled) Commit();
        };
    }

    // ---------- Tema ----------

    static int Personalize(string name)
    {
        object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", name, 1);
        return v is int ? (int)v : 1;
    }

    void ApplyTheme()
    {
        string theme = forcedTheme ?? s.Theme;
        light = theme == "auto" ? Personalize("AppsUseLightTheme") != 0 : theme == "light";
        bool solid = Personalize("EnableTransparency") == 0; // "Efeitos de transparência" desligado no Windows
        Set("Tx", light ? "#FF000000" : "#FFFFFFFF");
        Set("Tx2", light ? "#CC282830" : "#B8EBEBF5");
        Set("Panel", light ? (solid ? "#FFFFFFFF" : "#E6FFFFFF") : (solid ? "#FF1C1C1E" : "#E01C1C1F"));
        Set("Sep", light ? "#243C3C43" : "#1CFFFFFF");
        Set("Fill", light ? "#3D787880" : "#66787880");
        Set("Seg", light ? "#FFFFFFFF" : "#33FFFFFF");
        Set("Blue", light ? "#FF0088FF" : "#FF0091FF");
        Set("Green", light ? "#FF34C759" : "#FF30D158");
        Set("Link", light ? "#FF0062C4" : "#FF5EB8FF");
        Set("Veil", light ? (solid ? "#FFF2F2F7" : "#C2F2F2F7") : (solid ? "#FF000000" : "#B305060C"));
        // Aro do painel: mais claro no topo.
        var edge = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, 0), EndPoint = new Point(0, 16) };
        edge.GradientStops.Add(new GradientStop(Parse(light ? "#F2FFFFFF" : "#38FFFFFF"), 0));
        edge.GradientStops.Add(new GradientStop(Parse(light ? "#80FFFFFF" : "#12FFFFFF"), 1));
        edge.Freeze();
        Resources["Edge"] = edge;
        SetResourceReference(ForegroundProperty, "Tx");
        SetResourceReference(BackgroundProperty, "Veil");

        IntPtr h = new WindowInteropHelper(this).Handle;
        int dark = light ? 0 : 1;
        if (page != null) Sync();
        if (h != IntPtr.Zero) DwmSetWindowAttribute(h, 20, ref dark, 4); // barra de título escura ou clara
    }

    static Color Parse(string argb) { return (Color)ColorConverter.ConvertFromString(argb); }

    static SolidColorBrush Solid(string color)
    {
        var b = new SolidColorBrush(Parse(color));
        b.Freeze();
        return b;
    }

    void Set(string key, string argb) { Resources[key] = Solid(argb); }

    static T Themed<T>(T element, DependencyProperty property, string key) where T : FrameworkElement
    {
        element.SetResourceReference(property, key);
        return element;
    }

    // ---------- Montagem da página ----------

    static Size3 LayoutFor(double width) { return width > 1160 ? Size3.Wide : width > 560 ? Size3.Medium : Size3.Narrow; }

    void Build(Size3 l)
    {
        layout = l;
        sync.Clear();
        bool wide = l == Size3.Wide;
        page = new StackPanel { MaxWidth = 1360, Margin = wide ? new Thickness(40, 28, 40, 48) : new Thickness(16, 20, 16, 40) };
        var header = new Grid { Margin = new Thickness(4, 0, 0, 16) };
        header.Children.Add(new TextBlock { Text = "Ajustes", FontSize = 34, FontWeight = FontWeights.Bold });
        var theme = Segments("Tema da janela", new[] { "Escuro", "Claro" }, i => light == (i == 1), i => { s.Theme = i == 1 ? "light" : "dark"; forcedTheme = null; ApplyTheme(); });
        theme.Width = 190;
        theme.HorizontalAlignment = HorizontalAlignment.Right;
        theme.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(theme);
        page.Children.Add(header);
        saveWarning = new TextBlock { Text = "Não foi possível gravar as mudanças. Verifique se o programa está numa pasta em que você pode salvar arquivos.", Foreground = Solid("#FFFF453A"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 0, 0, 16) };
        page.Children.Add(saveWarning);
        sync.Add(() => saveWarning.Visibility = saveFailed ? Visibility.Visible : Visibility.Collapsed);

        UIElement preview = Preview(wide ? 430 : 330), show = ShowSection(), glass = GlassSection(), look = LookSection(), behave = BehaveSection();
        if (wide)
        {
            var cols = new Grid();
            cols.ColumnDefinitions.Add(new ColumnDefinition());
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            cols.ColumnDefinitions.Add(new ColumnDefinition());
            var left = Stack(28, preview, show, behave);
            var right = Stack(28, glass, look);
            Grid.SetColumn(right, 2);
            cols.Children.Add(left);
            cols.Children.Add(right);
            page.Children.Add(cols);
        }
        else page.Children.Add(Stack(24, preview, show, glass, look, behave));
        view.Content = page;
        Sync();
    }

    static StackPanel Stack(double gap, params UIElement[] items)
    {
        var p = new StackPanel();
        for (int i = 0; i < items.Length; i++)
        {
            ((FrameworkElement)items[i]).Margin = new Thickness(0, i == 0 ? 0 : gap, 0, 0);
            p.Children.Add(items[i]);
        }
        return p;
    }

    static UIElement Section(string title, params UIElement[] items)
    {
        var p = new StackPanel();
        var h = new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(18, 0, 18, 10) };
        AutomationProperties.SetHeadingLevel(h, AutomationHeadingLevel.Level2);
        p.Children.Add(h);
        foreach (var i in items) p.Children.Add(i);
        return p;
    }

    // Painel arredondado. A sombra fica num retângulo atrás, para não borrar o texto.
    static Grid Panel(UIElement content)
    {
        var g = new Grid();
        var shade = Themed(new Border { CornerRadius = new CornerRadius(26), Margin = new Thickness(1) }, Border.BackgroundProperty, "Panel");
        shade.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 40, ShadowDepth = 12, Direction = 270, Opacity = 0.14, Color = Colors.Black };
        var body = Themed(new Border { CornerRadius = new CornerRadius(26), BorderThickness = new Thickness(1), Child = content }, Border.BackgroundProperty, "Panel");
        body.SetResourceReference(Border.BorderBrushProperty, "Edge");
        if (Personalize("EnableTransparency") == 0) g.Children.Add(shade); // com painel translúcido a sombra apareceria através dele
        g.Children.Add(body);
        return g;
    }

    static Grid Rows(params UIElement[] rows)
    {
        var p = new StackPanel();
        for (int i = 0; i < rows.Length; i++) p.Children.Add(Row(rows[i], i > 0, 18));
        return Panel(p);
    }

    static Grid Row(UIElement content, bool line, double lineLeft)
    {
        var g = new Grid { MinHeight = 52, Background = Brushes.Transparent };
        if (line) g.Children.Add(Themed(new Border { Height = 1, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(lineLeft, 0, 18, 0) }, Border.BackgroundProperty, "Sep"));
        var c = (FrameworkElement)content;
        c.Margin = new Thickness(18, 4, 18, 4);
        c.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(c);
        return g;
    }

    UIElement ShowSection()
    {
        var grid = new Grid();
        int cols = layout == Size3.Narrow ? 1 : 2;
        for (int c = 0; c < cols; c++) grid.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < Items.Length; i++)
        {
            if (i % cols == 0) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            string[] it = Items[i];
            var icon = new Path { Data = Geometry.Parse(it[3]), Stroke = Brushes.White, StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Width = 24, Height = 24 };
            var badge = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(8), Background = Solid(it[2]), Margin = new Thickness(0, 0, 14, 0), Child = new Viewbox { Width = 20, Height = 20, Child = icon } };
            var row = Row(SwitchLine(it[1], it[0], badge), i >= cols, 60);
            Grid.SetRow(row, i / cols);
            Grid.SetColumn(row, i % cols);
            grid.Children.Add(row);
        }
        return Section("O que mostrar", Panel(grid));
    }

    UIElement GlassSection()
    {
        var presets = Segments("Estilos prontos", PresetNames,
            i => Enumerable.Range(0, GlassFields.Length).All(n => Math.Abs((double)Field(GlassFields[n]).GetValue(s) - Presets[i][n]) < 0.0001),
            i => { for (int n = 0; n < GlassFields.Length; n++) Field(GlassFields[n]).SetValue(s, Presets[i][n]); });
        var body = Rows(presets,
            Slide("Desfoque", "Blur", 0, 40, 1, " px"),
            Slide("Refração", "Refraction", 0, 100, 1, " px"),
            Slide("Largura da borda", "Edge", 4, 80, 1, " px"),
            Slide("Separação de cores", "Chroma", 0, 50, 0.01, "%"),
            Slide("Brilho da borda", "Glow", 0, 100, 0.01, "%"),
            Slide("Saturação", "Saturation", 0, 200, 0.01, "%"),
            Slide("Granulado", "Noise", 0, 15, 0.01, "%"),
            Slide("Força da cor", "Tint", 0, 100, 0.01, "%"),
            Swatches("Cor do vidro", "TintColor", TintColors));
        presets.Margin = new Thickness(14, 12, 14, 12);
        return Section("Estilo do vidro", body);
    }

    UIElement LookSection()
    {
        string[] modes = { "auto", "light", "dark" };
        return Section("Aparência", Rows(
            Slide("Cantos", "Radius", 0, 60, 1, " px"),
            Slide("Tamanho", "Scale", 70, 200, 0.01, "%"),
            Slide("Largura", "Width", 180, 380, 1, " px"),
            Swatches("Cor das barras", "Accent", BarColors),
            Line("Cor do texto", Segments("Cor do texto", new[] { "Automática", "Clara", "Escura" }, i => s.TextMode == modes[i], i => s.TextMode = modes[i]), null),
            SwitchLine("Barra amarela em 75% e vermelha em 90%", "Alerts", null),
            SwitchLine("Mostrar GB livres e em uso", "ShowDetails", null)));
    }

    UIElement BehaveSection()
    {
        var reset = new Button { Content = "Restaurar padrões" };
        reset.SetResourceReference(StyleProperty, "PlainButton");
        reset.Click += (o, e) => { s.Reset(); data = metrics.Read(s); ApplyTheme(); Changed(); };
        var panel = Panel(reset);
        panel.Margin = new Thickness(0, 20, 0, 0);
        return Section("Comportamento", Rows(
            Slide("Atualizar a cada", "Interval", 1, 30, 1, " s"),
            SwitchLine("Abrir junto com o Windows", "StartWithWindows", null),
            SwitchLine("Travar a posição na tela", "Locked", null)), panel);
    }

    // ---------- Controles ----------

    static FieldInfo Field(string name) { return typeof(Settings).GetField(name); }

    static TextBlock Label(string text)
    {
        return new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    }

    // Nome à esquerda, controle no meio e valor à direita. Na janela estreita, o controle desce para a linha de baixo.
    Grid Line(string text, FrameworkElement control, FrameworkElement value)
    {
        var g = new Grid();
        var label = Label(text);
        g.Children.Add(label);
        g.Children.Add(control);
        if (value != null) g.Children.Add(value);
        if (layout == Size3.Narrow)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            label.Margin = new Thickness(0, 6, 0, 0);
            Grid.SetRow(control, 1);
            Grid.SetColumnSpan(control, 2);
            if (value != null) Grid.SetColumn(value, 1);
            if (!(control is Slider)) control.Margin = new Thickness(control.Margin.Left, 6, 0, 6);
        }
        else
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(178) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(control, 1);
            if (value != null) Grid.SetColumn(value, 2);
        }
        return g;
    }

    // unit converte o número mostrado no valor gravado (12% -> 0.12).
    Grid Slide(string text, string field, double min, double max, double unit, string suffix)
    {
        var slider = new Slider { Minimum = min, Maximum = max, TickFrequency = 1, IsSnapToTickEnabled = true, SmallChange = 1, LargeChange = Math.Max(1, Math.Round((max - min) / 10)) };
        slider.SetResourceReference(StyleProperty, "GlassSlider");
        AutomationProperties.SetName(slider, text);
        var value = Themed(new TextBlock { MinWidth = 58, Margin = new Thickness(14, 0, 0, 0), TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center }, TextBlock.ForegroundProperty, "Tx2");
        sync.Add(() =>
        {
            double v = (double)Field(field).GetValue(s) / unit;
            slider.Value = v;
            value.Text = Math.Round(v) + suffix;
        });
        slider.ValueChanged += (o, e) => Update(field, Math.Round(e.NewValue * unit, 4));
        slider.PreviewMouseLeftButtonDown += GrabThumb;
        return Line(text, slider, value);
    }

    // Clicar em qualquer ponto da trilha leva o botão até lá e já permite arrastar.
    static void GrabThumb(object sender, MouseButtonEventArgs e)
    {
        var slider = (Slider)sender;
        var track = slider.Template.FindName("PART_Track", slider) as Track;
        if (track == null || track.Thumb == null || track.Thumb.IsMouseOver) return;
        slider.Focus();
        slider.Value = track.ValueFromPoint(e.GetPosition(track));
        slider.UpdateLayout();
        e.Handled = true;
        track.Thumb.RaiseEvent(new MouseButtonEventArgs(e.MouseDevice, e.Timestamp, MouseButton.Left) { RoutedEvent = MouseLeftButtonDownEvent, Source = track.Thumb });
    }

    Grid SwitchLine(string text, string field, UIElement icon)
    {
        var g = new Grid { Background = Brushes.Transparent, Cursor = Cursors.Hand, MinHeight = 44 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (icon != null) g.Children.Add(icon);
        var label = Label(text);
        Grid.SetColumn(label, 1);
        g.Children.Add(label);
        var sw = new CheckBox { Margin = new Thickness(14, 0, 0, 0) };
        sw.SetResourceReference(StyleProperty, "Switch");
        AutomationProperties.SetName(sw, text);
        Grid.SetColumn(sw, 2);
        g.Children.Add(sw);
        sync.Add(() => sw.IsChecked = (bool)Field(field).GetValue(s));
        sw.Checked += (o, e) => Update(field, true);
        sw.Unchecked += (o, e) => Update(field, false);
        // A linha inteira liga e desliga, desde que o clique comece e termine nela.
        bool pressed = false;
        g.MouseLeftButtonDown += (o, e) => pressed = true;
        g.MouseLeave += (o, e) => pressed = false;
        g.MouseLeftButtonUp += (o, e) => { if (pressed) sw.IsChecked = sw.IsChecked != true; pressed = false; };
        return g;
    }

    Border Segments(string group, string[] names, Func<int, bool> chosen, Action<int> choose)
    {
        var g = new Grid();
        for (int i = 0; i < names.Length; i++)
        {
            int n = i;
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(names[i].Length + 5, GridUnitType.Star) });
            var b = new RadioButton { Content = names[i], GroupName = group };
            b.SetResourceReference(StyleProperty, "Segment");
            if (layout == Size3.Narrow) b.FontSize = 13.5;
            Grid.SetColumn(b, i);
            g.Children.Add(b);
            sync.Add(() => b.IsChecked = chosen(n));
            b.Checked += (o, e) => { if (syncing) return; choose(n); Changed(); };
        }
        var frame = Themed(new Border { CornerRadius = new CornerRadius(22), Padding = new Thickness(3), Child = g }, Border.BackgroundProperty, "Fill");
        AutomationProperties.SetName(frame, group);
        return frame;
    }

    Grid Swatches(string text, string field, string[] colors)
    {
        var box = new TextBox();
        box.SetResourceReference(StyleProperty, "Code");
        box.Margin = new Thickness(14, 0, 0, 0);
        AutomationProperties.SetName(box, "Código: " + text);
        var dots = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-6, 0, 0, 0) };
        for (int i = 0; i < colors.Length; i += 2)
        {
            string hex = colors[i];
            var dot = new RadioButton { Background = Solid(hex), GroupName = field, ToolTip = colors[i + 1] };
            dot.SetResourceReference(StyleProperty, "Dot");
            AutomationProperties.SetName(dot, colors[i + 1]);
            sync.Add(() => dot.IsChecked = string.Equals((string)Field(field).GetValue(s), hex, StringComparison.OrdinalIgnoreCase));
            dot.Checked += (o, e) => Update(field, hex);
            dots.Children.Add(dot);
        }
        Action show = () => box.Text = (string)Field(field).GetValue(s);
        sync.Add(() => { if (!box.IsKeyboardFocused) show(); });
        box.TextChanged += (o, e) =>
        {
            string v = box.Text.Trim().ToUpperInvariant();
            if (!v.StartsWith("#")) v = "#" + v; // aceita o código colado sem o "#"
            if (box.IsKeyboardFocused && Settings.Rgb(v, -1) >= 0) Update(field, v);
        };
        box.LostKeyboardFocus += (o, e) => show();
        var fitDots = new Viewbox { Child = dots, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left };
        return Line(text, fitDots, box);
    }

    void Sync()
    {
        syncing = true;
        foreach (var a in sync) a();
        syncing = false;
        DropPen();
        QueuePreview();
    }

    void DropPen()
    {
        if (pen != null) pen.Dispose();
        pen = null;
    }

    void Update(string field, object value)
    {
        if (syncing) return;
        Field(field).SetValue(s, value);
        if (field.StartsWith("Show")) data = metrics.Read(s);
        Changed();
    }

    void Changed()
    {
        Sync();
        if (!saveTimer.IsEnabled) saveTimer.Start(); // no máximo 20 gravações por segundo ao arrastar um controle
    }

    void Commit()
    {
        saveTimer.Stop();
        bool failed = !s.SaveAllButPlace();
        if (failed != saveFailed) { saveFailed = failed; saveWarning.Visibility = failed ? Visibility.Visible : Visibility.Collapsed; }
        Program.SyncStartup(s);
        Program.NotifyWidget();
    }

    // ---------- Prévia ----------
    // Miniatura do monitor em que o widget está, na posição real. Mover aqui move o widget de verdade.

    // Fundo da janela: o papel de parede bem desfocado, em baixa resolução.
    void LoadBackground()
    {
        const int bw = 240, bh = 135;
        var area = Screen.PrimaryScreen.Bounds;
        int[] small;
        using (var img = Renderer.ToBitmap(wall.Pixels(area), area.Width, area.Height)) small = Resize(img, bw, bh);
        var c = new[] { new float[bw * bh], new float[bw * bh], new float[bw * bh] };
        for (int i = 0; i < small.Length; i++) for (int n = 0; n < 3; n++) c[n][i] = small[i] >> (16 - n * 8) & 255;
        foreach (var channel in c) Glass.Blur(channel, bw, bh, 9, null);
        for (int i = 0; i < small.Length; i++) small[i] = 255 << 24 | (int)c[0][i] << 16 | (int)c[1][i] << 8 | (int)c[2][i];
        backImage.Source = BitmapSource.Create(bw, bh, 96, 96, PixelFormats.Bgr32, null, small, bw * 4);
    }

    static int[] Resize(D.Bitmap img, int w, int h)
    {
        using (var bmp = new D.Bitmap(w, h, D.Imaging.PixelFormat.Format32bppRgb))
        {
            using (var g = D.Graphics.FromImage(bmp))
            {
                g.InterpolationMode = D.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = D.Drawing2D.PixelOffsetMode.HighQuality;
                g.DrawImage(img, 0, 0, w, h);
            }
            var d = bmp.LockBits(new D.Rectangle(0, 0, w, h), D.Imaging.ImageLockMode.ReadOnly, D.Imaging.PixelFormat.Format32bppRgb);
            var px = new int[w * h];
            Marshal.Copy(d.Scan0, px, 0, px.Length);
            bmp.UnlockBits(d);
            return px;
        }
    }

    UIElement Preview(double maxHeight)
    {
        stageMax = maxHeight;
        stageKey = shadeKey = null;
        stage = new Stage { HorizontalAlignment = HorizontalAlignment.Center, Focusable = true, UseLayoutRounding = false, Background = Brushes.Black };
        stage.SetResourceReference(FocusVisualStyleProperty, "Ring");
        stageBack = new Image { Stretch = Stretch.Fill };
        stageBar = new Path { Fill = Solid("#A6101018"), IsHitTestVisible = false };
        stageShadow = new Image { Stretch = Stretch.Fill, IsHitTestVisible = false };
        stageGlass = new Image { Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(stageGlass, BitmapScalingMode.HighQuality);
        foreach (UIElement e in new UIElement[] { stageBack, stageBar, stageShadow, stageGlass }) stage.Children.Add(e);

        Point from = new Point();
        var start = D.Point.Empty;
        stageGlass.MouseLeftButtonDown += (o, e) =>
        {
            stage.Focus();
            e.Handled = true;
            if (s.Locked) return;
            from = e.GetPosition(stage);
            start = place;
            stageGlass.CaptureMouse();
        };
        stageGlass.MouseMove += (o, e) =>
        {
            if (!stageGlass.IsMouseCaptured) return;
            var p = e.GetPosition(stage);
            MoveTo(new D.Point((int)Math.Round(start.X + (p.X - from.X) / stageScale), (int)Math.Round(start.Y + (p.Y - from.Y) / stageScale)));
        };
        stageGlass.MouseLeftButtonUp += (o, e) => stageGlass.ReleaseMouseCapture();
        stageGlass.LostMouseCapture += (o, e) => KeepPlace();
        stage.KeyDown += (o, e) =>
        {
            int step = Keyboard.Modifiers == ModifierKeys.Shift ? 10 : 1;
            int dx = e.Key == Key.Left ? -step : e.Key == Key.Right ? step : 0, dy = e.Key == Key.Up ? -step : e.Key == Key.Down ? step : 0;
            if (dx == 0 && dy == 0) return;
            e.Handled = true;
            if (s.Locked) return;
            MoveTo(new D.Point(place.X + dx, place.Y + dy));
            KeepPlace();
        };

        host = new Grid();
        host.Children.Add(stage);
        host.SizeChanged += (o, e) => QueuePreview();
        var box = new StackPanel();
        box.Children.Add(host);

        // Com mais de um monitor, escolhe em qual o widget aparece, ou em todos.
        screens = Screen.AllScreens.OrderBy(x => x.Bounds.X).ThenBy(x => x.Bounds.Y).ToArray();
        if (screens.Length > 1)
        {
            var names = screens.Select(x => "Tela " + new string(x.DeviceName.Where(char.IsDigit).ToArray()) + (x.Primary ? " (principal)" : "")).ToArray();
            var pick = Segments("Onde mostrar o widget", names.Concat(new[] { "Todas" }).ToArray(),
                i => i == screens.Length ? s.Mirror : !s.Mirror && screens[i].DeviceName == Here().DeviceName,
                i => { s.Mirror = i == screens.Length; if (!s.Mirror) MoveToScreen(i); });
            pick.Margin = new Thickness(0, 12, 0, 0);
            box.Children.Add(pick);
        }
        stageHint = Themed(new TextBlock { FontSize = 13, Margin = new Thickness(18, 10, 18, 0), TextWrapping = TextWrapping.Wrap }, TextBlock.ForegroundProperty, "Tx2");
        sync.Add(ShowHint);
        box.Children.Add(stageHint);
        return box;
    }

    void ShowHint()
    {
        stageHint.Inlines.Clear();
        if (s.Mirror && screens.Length > 1) stageHint.Inlines.Add("Espelhado nas " + screens.Length + " telas, no mesmo lugar em cada uma. ");
        if (!s.Locked) { stageHint.Inlines.Add("Arraste o widget para mudá-lo de lugar na tela. As setas do teclado movem 1 pixel; com Shift, 10."); return; }
        var unlock = new Hyperlink(new Run("Destravar"));
        unlock.SetResourceReference(TextElement.ForegroundProperty, "Link");
        unlock.Click += (o, e) => Update("Locked", false);
        stageHint.Inlines.Add("A posição está travada. ");
        stageHint.Inlines.Add(unlock);
    }

    Screen Here() { return Screen.FromRectangle(new D.Rectangle(place, size)); }

    // Acompanha o widget de verdade, inclusive quando ele é arrastado na área de trabalho.
    void Track()
    {
        if (WindowState == WindowState.Minimized || stageGlass.IsMouseCaptured || Environment.TickCount - movedAt < 400) return;
        D.Point at;
        if (!Program.WidgetPlace(out at)) // widget fechado: usa a posição gravada
        {
            var area = Screen.PrimaryScreen.WorkingArea;
            at = double.IsNaN(s.X) || double.IsNaN(s.Y) ? new D.Point(area.Right - size.Width - 24, area.Top + 24) : new D.Point((int)s.X, (int)s.Y);
        }
        if (at == place) return;
        string before = Here().DeviceName;
        place = at;
        if (Here().DeviceName != before) Sync();
        else QueuePreview();
    }

    // Leva o widget para um ponto da tela em que ele está, sem deixar passar das bordas.
    void MoveTo(D.Point p) { MoveTo(p, Here().Bounds); }

    void MoveTo(D.Point p, D.Rectangle area)
    {
        p.X = Math.Max(area.Left, Math.Min(Math.Max(area.Left, area.Right - size.Width), p.X));
        p.Y = Math.Max(area.Top, Math.Min(Math.Max(area.Top, area.Bottom - size.Height), p.Y));
        movedAt = Environment.TickCount;
        if (p == place) return;
        place = p;
        s.X = p.X; s.Y = p.Y;
        Program.MoveWidget(p);
        QueuePreview();
    }

    void MoveToScreen(int i)
    {
        MoveTo(LayeredForm.Carry(place, size, Here().Bounds, screens[i].Bounds), screens[i].Bounds);
        KeepPlace();
    }

    // Com o widget aberto, é ele quem grava a posição.
    void KeepPlace()
    {
        D.Point at;
        if (!Program.WidgetPlace(out at)) Settings.SavePlace(place.X, place.Y);
    }

    void QueuePreview()
    {
        if (previewPending) return;
        previewPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() => { previewPending = false; DrawPreview(); }));
    }

    void DrawPreview()
    {
        if (host == null || host.ActualWidth < 10) return;
        bool fresh = pen == null;
        if (fresh) pen = new Renderer(s, dpi);
        size = pen.Measure(data);
        var screen = Here();
        var area = screen.Bounds;
        double w = Math.Min(host.ActualWidth, stageMax * area.Width / area.Height), h = w * area.Height / area.Width;
        stageScale = w / area.Width;

        string key = area + "|" + screen.WorkingArea + "|" + w;
        if (key != stageKey)
        {
            stageKey = key;
            stage.Width = stageBack.Width = w;
            stage.Height = stageBack.Height = h;
            stage.Clip = new RectangleGeometry(new Rect(0, 0, w, h), 16, 16);
            int pw = (int)Math.Ceiling(w * dpi), ph = (int)Math.Ceiling(h * dpi);
            using (var img = Renderer.ToBitmap(wall.Pixels(area), area.Width, area.Height))
                stageBack.Source = BitmapSource.Create(pw, ph, 96, 96, PixelFormats.Bgr32, null, Resize(img, pw, ph), pw * 4);
            // Lugar da barra de tarefas
            var work = screen.WorkingArea;
            stageBar.Data = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, w, h)),
                new RectangleGeometry(new Rect((work.X - area.X) * stageScale, (work.Y - area.Y) * stageScale, work.Width * stageScale, work.Height * stageScale)));
            shadeKey = null;
        }

        using (var bmp = pen.Compose(wall.Copy, place, data, fresh)) Show(stageGlass, bmp);
        string shade = size + "|" + s.Radius * s.Scale;
        if (shade != shadeKey)
        {
            shadeKey = shade;
            using (var bmp = pen.Shadow(size, out shadeMargin)) Show(stageShadow, bmp);
        }
        double x = (place.X - area.X) * stageScale, y = (place.Y - area.Y) * stageScale;
        Canvas.SetLeft(stageGlass, x);
        Canvas.SetTop(stageGlass, y);
        Canvas.SetLeft(stageShadow, x - shadeMargin * stageScale);
        Canvas.SetTop(stageShadow, y - shadeMargin * stageScale);
        stageGlass.Cursor = s.Locked ? Cursors.Arrow : Cursors.SizeAll;
        AutomationProperties.SetName(stage, "Prévia: widget em X " + (place.X - area.X) + ", Y " + (place.Y - area.Y));
    }

    void Show(Image image, D.Bitmap bmp)
    {
        var d = bmp.LockBits(new D.Rectangle(D.Point.Empty, bmp.Size), D.Imaging.ImageLockMode.ReadOnly, D.Imaging.PixelFormat.Format32bppPArgb);
        image.Source = BitmapSource.Create(bmp.Width, bmp.Height, 96, 96, PixelFormats.Pbgra32, null, d.Scan0, d.Stride * bmp.Height, d.Stride);
        bmp.UnlockBits(d);
        image.Width = bmp.Width * stageScale;
        image.Height = bmp.Height * stageScale;
    }

    // Gera uma imagem da página inteira. A janela é aberta fora da tela só para montar tudo.
    public void SavePng(string path, double width)
    {
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowActivated = false;
        ShowInTaskbar = false;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        MinWidth = 0;
        Width = width;
        Left = Top = -20000;
        view.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
        Show();
        var end = DateTime.UtcNow.AddSeconds(2.5); // tempo para as animações e a segunda leitura dos dados
        while (DateTime.UtcNow < end)
        {
            Dispatcher.Invoke(DispatcherPriority.Background, new Action(delegate { }));
            System.Threading.Thread.Sleep(10);
        }
        double h = page.ActualHeight + page.Margin.Top + page.Margin.Bottom;
        var all = new Rect(0, 0, width, h);
        var canvas = new DrawingVisual();
        using (var dc = canvas.RenderOpen())
        {
            dc.DrawImage(backImage.Source, all);
            dc.DrawRectangle((Brush)Resources["Veil"], null, all);
            dc.DrawRectangle(new VisualBrush(page) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, width, h) }, null, all);
        }
        var bmp = new RenderTargetBitmap((int)width, (int)h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(canvas);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using (var f = File.Create(path)) enc.Save(f);
        Close();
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
