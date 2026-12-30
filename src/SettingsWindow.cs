using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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

// Ajustes do Lume: menu lateral e uma página por assunto. O visual segue o Tabler (ver THIRD-PARTY.md).
// Toda mudança aparece na hora na prévia e no widget, e é gravada sozinha. A página Posição está em SettingsPlace.cs.
partial class SettingsWindow : Window
{
    public const string WindowTitle = "Ajustes do Lume";
    const string Site = "https://github.com/viniciuscorredeira/lume";
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attribute, ref int value, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadImage(IntPtr module, IntPtr name, int type, int w, int h, int flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);

    readonly Settings s;
    readonly Metrics metrics = new Metrics();
    readonly DispatcherTimer saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
    readonly DispatcherTimer dataTimer = new DispatcherTimer();
    readonly List<Action> sync = new List<Action>(); // atualizam os controles a partir das preferências
    readonly Grid root = new Grid();
    readonly Border menu = new Border { BorderThickness = new Thickness(0, 0, 1, 0) };
    readonly List<TextBlock> menuNames = new List<TextBlock>();
    readonly Grid body = new Grid();
    TextBlock heading, about, saveWarning, sideNote;
    Border side; // prévia do widget em tamanho real
    readonly ImageBrush sideImage = new ImageBrush { Stretch = Stretch.Fill };
    ScrollViewer view;
    Grid question;
    string tab = "pos";
    bool folded, stacked, narrow; // menu só com ícones; prévia em cima; uma coluna
    bool still; // foto da janela: sem a área de trabalho ao vivo
    int saveTries;
    int sensorCheck; // só a última conferência do sensor vale
    bool sensorBusy, syncing, light, drawPending, saveFailed, fine;
    string forcedTheme;

    readonly Wallpaper wall = new Wallpaper();
    readonly double dpi;
    List<Metric> data;
    Renderer pen; // desenha com as preferências atuais; null = refazer
    int wallAt = Environment.TickCount, glassAt = Environment.TickCount;
    string cropKey;
    int[] crop;
    D.Point place;
    D.Size size;

    // página, nome, descrição, ícone
    static readonly string[][] Tabs =
    {
        new[] { "pos", "Posição", "Clique num lugar do monitor ou arraste o widget.", "desktop" },
        new[] { "con", "Conteúdo", "Escolha o que aparece no widget.", "list" },
        new[] { "apa", "Aparência", "Vidro, tamanho e cores.", "palette" },
        new[] { "ger", "Geral", "Como o Lume funciona no seu PC.", "settings" },
        new[] { "sob", "Sobre", "Versão, licenças e privacidade.", "info" }
    };

    static readonly string[] GlassFields = { "Blur", "Refraction", "Edge", "Chroma", "Glow", "Saturation", "Noise", "Tint" };
    static readonly string[] PresetNames = { "Vidro líquido", "Brilhante", "Cristal", "Fosco", "Sólido" };
    const int ShinePreset = 1;
    static readonly double[][] Presets =
    {
        new[] { 4, 45, 34, 0.12, 0.55, 1.2, 0.01, 0.18 },
        new[] { 4, 70, 20, 0.14, 0.90, 1.2, 0.01, 0.18 },
        new[] { 0, 70, 44, 0.24, 0.80, 1.3, 0.00, 0.06 },
        new[] { 22, 14, 20, 0.0, 0.35, 1.5, 0.05, 0.38 },
        new[] { 0, 0, 4, 0.0, 0.18, 1.0, 0.00, 1.0 }
    };
    static BitmapSource[] presetImages;

    static readonly string[] TintColors = { "#1E2030", "Azul-noite", "#000000", "Preto", "#FFFFFF", "Branco", "#8CAAEE", "Azul", "#CA9EE6", "Lilás", "#81C8BE", "Verde-água", "#EF9F76", "Laranja" };
    static readonly string[] BarColors = { "#8CAAEE", "Azul", "#CA9EE6", "Lilás", "#F4B8E4", "Rosa", "#A6D189", "Verde", "#81C8BE", "Verde-água", "#EF9F76", "Laranja", "#FFFFFF", "Branco" };

    // Tabler Icons, num quadro de 24 x 24
    static readonly Dictionary<string, string> Icons = new Dictionary<string, string>
    {
        { "desktop", "M3 5a1 1 0 0 1 1 -1h16a1 1 0 0 1 1 1v10a1 1 0 0 1 -1 1h-16a1 1 0 0 1 -1 -1v-10 M7 20h10 M9 16v4 M15 16v4" },
        { "list", "M13 5h8 M13 9h5 M13 15h8 M13 19h5 M3 5a1 1 0 0 1 1 -1h4a1 1 0 0 1 1 1v4a1 1 0 0 1 -1 1h-4a1 1 0 0 1 -1 -1l0 -4 M3 15a1 1 0 0 1 1 -1h4a1 1 0 0 1 1 1v4a1 1 0 0 1 -1 1h-4a1 1 0 0 1 -1 -1l0 -4" },
        { "palette", "M12 21a9 9 0 0 1 0 -18c4.97 0 9 3.582 9 8c0 1.06 -.474 2.078 -1.318 2.828c-.844 .75 -1.989 1.172 -3.182 1.172h-2.5a2 2 0 0 0 -1 3.75a1.3 1.3 0 0 1 -1 2.25 M7.5 10.5a1 1 0 1 0 2 0a1 1 0 1 0 -2 0 M11.5 7.5a1 1 0 1 0 2 0a1 1 0 1 0 -2 0 M15.5 10.5a1 1 0 1 0 2 0a1 1 0 1 0 -2 0" },
        { "settings", "M10.325 4.317c.426 -1.756 2.924 -1.756 3.35 0a1.724 1.724 0 0 0 2.573 1.066c1.543 -.94 3.31 .826 2.37 2.37a1.724 1.724 0 0 0 1.065 2.572c1.756 .426 1.756 2.924 0 3.35a1.724 1.724 0 0 0 -1.066 2.573c.94 1.543 -.826 3.31 -2.37 2.37a1.724 1.724 0 0 0 -2.572 1.065c-.426 1.756 -2.924 1.756 -3.35 0a1.724 1.724 0 0 0 -2.573 -1.066c-1.543 .94 -3.31 -.826 -2.37 -2.37a1.724 1.724 0 0 0 -1.065 -2.572c-1.756 -.426 -1.756 -2.924 0 -3.35a1.724 1.724 0 0 0 1.066 -2.573c-.94 -1.543 .826 -3.31 2.37 -2.37c1 .608 2.296 .07 2.572 -1.065 M9 12a3 3 0 1 0 6 0a3 3 0 0 0 -6 0" },
        { "info", "M3 12a9 9 0 1 0 18 0a9 9 0 0 0 -18 0 M12 9h.01 M11 12h1v4h1" },
        { "cpu", "M5 6a1 1 0 0 1 1 -1h12a1 1 0 0 1 1 1v12a1 1 0 0 1 -1 1h-12a1 1 0 0 1 -1 -1l0 -12 M9 9h6v6h-6l0 -6 M3 10h2 M3 14h2 M10 3v2 M14 3v2 M21 10h-2 M21 14h-2 M14 21v-2 M10 21v-2" },
        { "gpu", "M12 5h3.5a5 5 0 0 1 0 10h-5.5l-4.015 4.227a2.3 2.3 0 0 1 -3.923 -2.035l1.634 -8.173a5 5 0 0 1 4.904 -4.019h3.4 M14 15l4.07 4.284a2.3 2.3 0 0 0 3.925 -2.023l-1.6 -8.232 M8 9v2 M7 10h2 M14 10h2" },
        { "database", "M4 6a8 3 0 1 0 16 0a8 3 0 1 0 -16 0 M4 6v6a8 3 0 0 0 16 0v-6 M4 12v6a8 3 0 0 0 16 0v-6" },
        { "chart", "M3 13a1 1 0 0 1 1 -1h4a1 1 0 0 1 1 1v6a1 1 0 0 1 -1 1h-4a1 1 0 0 1 -1 -1l0 -6 M15 9a1 1 0 0 1 1 -1h4a1 1 0 0 1 1 1v10a1 1 0 0 1 -1 1h-4a1 1 0 0 1 -1 -1l0 -10 M9 5a1 1 0 0 1 1 -1h4a1 1 0 0 1 1 1v14a1 1 0 0 1 -1 1h-4a1 1 0 0 1 -1 -1l0 -14 M4 20h14" },
        { "droplet", "M7.502 19.423c2.602 2.105 6.395 2.105 8.996 0c2.602 -2.105 3.262 -5.708 1.566 -8.546l-4.89 -7.26c-.42 -.625 -1.287 -.803 -1.936 -.397a1.376 1.376 0 0 0 -.41 .397l-4.893 7.26c-1.695 2.838 -1.035 6.441 1.567 8.546" },
        { "maximize", "M4 8v-2a2 2 0 0 1 2 -2h2 M4 16v2a2 2 0 0 0 2 2h2 M16 4h2a2 2 0 0 1 2 2v2 M16 20h2a2 2 0 0 0 2 -2v-2" },
        { "github", "M9 19c-4.3 1.4 -4.3 -2.5 -6 -3m12 5v-3.5c0 -1 .1 -1.4 -.5 -2c2.8 -.3 5.5 -1.4 5.5 -6a4.6 4.6 0 0 0 -1.3 -3.2a4.2 4.2 0 0 0 -.1 -3.2s-1.1 -.3 -3.5 1.3a12.3 12.3 0 0 0 -6.2 0c-2.4 -1.6 -3.5 -1.3 -3.5 -1.3a4.2 4.2 0 0 0 -.1 3.2a4.6 4.6 0 0 0 -1.3 3.2c0 4.6 2.7 5.7 5.5 6c-.6 .6 -.6 1.2 -.5 2v3.5" },
        { "bug", "M9 9v-1a3 3 0 0 1 6 0v1 M8 9h8a6 6 0 0 1 1 3v3a5 5 0 0 1 -10 0v-3a6 6 0 0 1 1 -3 M3 13l4 0 M17 13l4 0 M12 20l0 -6 M4 19l3.35 -2 M20 19l-3.35 -2 M4 7l3.75 2.4 M20 7l-3.75 2.4" },
        { "license", "M15 21h-9a3 3 0 0 1 -3 -3v-1h10v2a2 2 0 0 0 4 0v-14a2 2 0 1 1 2 2h-2m2 -4h-11a3 3 0 0 0 -3 3v11 M9 7l4 0 M9 11l4 0" },
        { "shield", "M11.46 20.846a12 12 0 0 1 -7.96 -14.846a12 12 0 0 0 8.5 -3a12 12 0 0 0 8.5 3a12 12 0 0 1 -.09 7.06 M15 19l2 2l4 -4" }
    };

    public SettingsWindow(Settings settings, string theme = null, string page = null)
    {
        s = settings;
        forcedTheme = theme;
        if (page != null && Tabs.Any(t => t[0] == page)) tab = page;
        Title = WindowTitle;
        Width = Math.Min(1240, SystemParameters.WorkArea.Width - 40);
        Height = Math.Min(700, SystemParameters.WorkArea.Height - 40);
        MinWidth = 480;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 14;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        UseLayoutRounding = true;

        using (var file = Assembly.GetExecutingAssembly().GetManifestResourceStream("Theme.xaml"))
        using (var reader = new StreamReader(file))
        {
            string xaml = reader.ReadToEnd();
            // Respeita o "Efeitos de animação" desligado no Windows.
            if (!SystemParameters.ClientAreaAnimation) xaml = System.Text.RegularExpressions.Regex.Replace(xaml, "Duration=\"[^\"]*\"", "Duration=\"0:0:0\"");
            Resources = (ResourceDictionary)XamlReader.Parse(xaml);
        }

        using (var g = D.Graphics.FromHwnd(IntPtr.Zero)) dpi = g.DpiX / 96.0;
        ApplyTheme();
        wall.Update();
        data = metrics.Read(s);
        using (var probe = new Renderer(s, dpi)) size = probe.Measure(data);
        screens = SortedScreens();
        BuildFrame();
        Fold(Width - 16);
        Build();
        root.SizeChanged += (o, e) => { if (Fold(root.ActualWidth)) Build(); };

        saveTimer.Tick += (o, e) => Commit();
        dataTimer.Interval = TimeSpan.FromSeconds(1);
        dataTimer.Tick += (o, e) =>
        {
            dataTimer.Interval = TimeSpan.FromSeconds(s.Interval);
            if (WindowState == WindowState.Minimized) return;
            if (saveFailed && !saveTimer.IsEnabled && ++saveTries < 6) Commit();
            int rows = data.Count;
            data = metrics.Read(s);
            if (s.Spot == "full" && data.Count != rows) DropPen();
            if (Environment.TickCount - wallAt > 5000)
            {
                wallAt = Environment.TickCount;
                if (wall.Update()) { stageKey = cropKey = null; DropPen(); }
            }
            if (Environment.TickCount - glassAt > 4000) { if (pen != null) pen.Rest(); wall.Release(); }
            QueueDraw();
        };
        dataTimer.Start();
        trackTimer.Tick += (o, e) => Track();
        trackTimer.Start();
        liveTimer.Tick += (o, e) => UpdateLive();
        EventHandler rearranged = (o, e) => Dispatcher.BeginInvoke(new Action(() => { wall.Update(); screens = SortedScreens(); stageKey = cropKey = null; Build(); }));
        SystemEvents.DisplaySettingsChanged += rearranged;
        UserPreferenceChangedEventHandler changed = (o, e) => Dispatcher.BeginInvoke(new Action(ApplyTheme));
        SystemEvents.UserPreferenceChanged += changed;
        SourceInitialized += (o, e) => { ApplyTheme(); if (!still) live = new LiveDesktop(new WindowInteropHelper(this).Handle); SwitchLive(); };
        StateChanged += (o, e) => SwitchLive();
        Closed += (o, e) =>
        {
            SystemEvents.UserPreferenceChanged -= changed;
            SystemEvents.DisplaySettingsChanged -= rearranged;
            dataTimer.Stop();
            trackTimer.Stop();
            liveTimer.Stop();
            if (live != null) live.Dispose();
            live = null;
            DropPen();
            metrics.Dispose();
            if (saveTimer.IsEnabled) Commit();
        };
    }

    // ---------- Tema ----------

    void ApplyTheme()
    {
        string theme = forcedTheme ?? s.Theme;
        object system = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
        light = theme == "auto" ? !(system is int) || (int)system != 0 : theme == "light";
        Set("Page", light ? "#FAFAFA" : "#171717");
        Set("Card", light ? "#FFFFFF" : "#262626");
        Set("In", light ? "#FFFFFF" : "#171717");
        Set("Line", light ? "#E5E5E5" : "#383838");
        Set("Hi", light ? "#171717" : "#FAFAFA");
        Set("Tx", light ? "#262626" : "#E5E5E5");
        Set("Tx2", light ? "#6B6B6B" : "#A3A3A3");
        Set("Blue", "#066FD1");
        Set("Link", light ? "#066FD1" : "#6AA9E3");
        Set("Soft", light ? "#12066FD1" : "#26066FD1");
        Set("Off", light ? "#B8B8B8" : "#525252");
        Set("Hover", light ? "#0A000000" : "#0AFFFFFF");
        SetResourceReference(ForegroundProperty, "Tx");
        SetResourceReference(BackgroundProperty, "Page");

        IntPtr h = new WindowInteropHelper(this).Handle;
        int dark = light ? 0 : 1;
        if (h != IntPtr.Zero) DwmSetWindowAttribute(h, 20, ref dark, 4); // barra de título escura ou clara
    }

    static SolidColorBrush Solid(string color)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        b.Freeze();
        return b;
    }

    void Set(string key, string color) { Resources[key] = Solid(color); }

    static T Themed<T>(T element, DependencyProperty property, string key) where T : FrameworkElement
    {
        element.SetResourceReference(property, key);
        return element;
    }

    // ---------- Moldura: menu lateral e cabeçalho ----------

    void BuildFrame()
    {
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.ColumnDefinitions.Add(new ColumnDefinition());

        var items = new DockPanel { Margin = new Thickness(12, 16, 12, 10), LastChildFill = false };
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 0, 0, 18) };
        brand.Children.Add(Logo(32));
        brand.Children.Add(MenuName("Lume", 16, "Hi"));
        DockPanel.SetDock(brand, Dock.Top);
        items.Children.Add(brand);
        foreach (var t in Tabs)
        {
            string id = t[0];
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            var name = MenuName(t[1], 14, null);
            var b = new RadioButton { GroupName = "Páginas", ToolTip = t[1], Content = line, IsChecked = id == tab };
            var icon = Glyph(t[3], null);
            icon.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") { Source = b });
            line.Children.Add(Sized(icon, 20));
            line.Children.Add(name);
            b.SetResourceReference(StyleProperty, "Nav");
            AutomationProperties.SetName(b, t[1]);
            ToolTipService.SetIsEnabled(b, false);
            b.Checked += (o, e) => { tab = id; Build(); view.ScrollToTop(); };
            DockPanel.SetDock(b, id == "sob" ? Dock.Bottom : Dock.Top);
            items.Children.Add(b);
        }
        menu.Child = items;
        menu.SetResourceReference(Border.BackgroundProperty, "Card");
        menu.SetResourceReference(Border.BorderBrushProperty, "Line");
        root.Children.Add(menu);

        var main = new Grid();
        main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        main.RowDefinitions.Add(new RowDefinition());
        heading = Themed(new TextBlock { FontSize = 20, FontWeight = FontWeights.SemiBold }, TextBlock.ForegroundProperty, "Hi");
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level1);
        about = Small("");
        about.FontSize = 14;
        saveWarning = new TextBlock { Text = "Não foi possível gravar as mudanças. Verifique se o programa está numa pasta em que você pode salvar arquivos.", Foreground = Solid("#E03E3E"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
        var top = new StackPanel { Margin = new Thickness(24, 18, 24, 16) };
        top.Children.Add(heading);
        top.Children.Add(about);
        top.Children.Add(saveWarning);
        main.Children.Add(top);
        Grid.SetRow(body, 1);
        main.Children.Add(body);
        Grid.SetColumn(main, 1);
        root.Children.Add(main);
        Content = root;
    }

    TextBlock MenuName(string text, double fontSize, string color)
    {
        var t = new TextBlock { Text = text, FontSize = fontSize, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        if (color != null) { t.FontWeight = FontWeights.SemiBold; t.SetResourceReference(TextBlock.ForegroundProperty, color); }
        menuNames.Add(t);
        return t;
    }

    // Ajusta o formato à largura da janela. Devolve true se as páginas precisam ser refeitas.
    bool Fold(double width)
    {
        bool f = width < 860, n = width < 640;
        bool same = f == folded && f == stacked && n == narrow && menu.Width > 0;
        folded = stacked = f;
        narrow = n;
        menu.Width = folded ? 64 : 216;
        foreach (var t in menuNames) t.Visibility = folded ? Visibility.Collapsed : Visibility.Visible;
        foreach (var b in ((DockPanel)menu.Child).Children.OfType<RadioButton>()) ToolTipService.SetIsEnabled(b, folded);
        return !same;
    }

    void Build()
    {
        double at = view == null ? 0 : view.VerticalOffset;
        sync.Clear();
        body.Children.Clear();
        body.ColumnDefinitions.Clear();
        side = null;
        host = null;
        var t = Tabs.First(x => x[0] == tab);
        heading.Text = t[1];
        about.Text = t[2];
        FrameworkElement page = tab == "pos" ? PlacePage() : tab == "con" ? ContentPage() : tab == "apa" ? LookPage() : tab == "ger" ? GeneralPage() : AboutPage();
        bool withSide = tab == "con" || tab == "apa";
        view = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        view.ScrollChanged += (o, e) => UpdateLive();
        if (withSide)
        {
            var preview = SidePreview();
            if (stacked)
            {
                body.RowDefinitions.Clear();
                body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(250) });
                body.RowDefinitions.Add(new RowDefinition());
                preview.Margin = new Thickness(24, 0, 24, 16);
                Grid.SetRow(view, 1);
            }
            else
            {
                body.RowDefinitions.Clear();
                body.ColumnDefinitions.Add(new ColumnDefinition());
                body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(312) });
                preview.Margin = new Thickness(0, 0, 24, 24);
                Grid.SetColumn(preview, 1);
            }
            body.Children.Add(preview);
        }
        else body.RowDefinitions.Clear();
        page.Margin = new Thickness(24, 0, withSide && !stacked ? 16 : 24, 24);
        view.Content = page;
        body.Children.Add(view);
        view.ScrollToVerticalOffset(at);
        Sync();
        SwitchLive();
    }

    // ---------- Páginas ----------

    FrameworkElement ContentPage()
    {
        return Columns(
            Card("cpu", "Processador",
                SwitchLine("Uso", null, "ShowCpu", "Processador: uso"),
                SensorLine()),
            Card("gpu", "Placa de vídeo",
                SwitchLine("Uso", null, "ShowGpu", "Placa de vídeo: uso"),
                SwitchLine("Temperatura", null, "ShowGpuTemp", "Placa de vídeo: temperatura"),
                SwitchLine("Memória (VRAM)", null, "ShowVram")),
            Card("database", "Memória e discos",
                SwitchLine("Memória RAM", null, "ShowRam"),
                SwitchLine("Discos", null, "ShowDisks"),
                SwitchLine("Detalhes em GB", "Livres e em uso, abaixo da barra", "ShowDetails")),
            Card("chart", "Rede e sistema",
                SwitchLine("Velocidade da rede", null, "ShowNet"),
                SwitchLine("Tempo ligado", null, "ShowUptime"),
                SwitchLine("Nome do PC", null, "ShowTitle")));
    }

    FrameworkElement SensorLine()
    {
        var line = SwitchLine("Temperatura", " ", () => s.ShowCpuTemp && CpuSensor.Installed, SwitchSensor, "Processador: temperatura");
        var hint = (TextBlock)((Panel)line.Children[0]).Children[1];
        sync.Add(() =>
        {
            hint.Text = sensorBusy ? "Preparando o leitor, aguarde..." : CpuSensor.Ready ? "Leitor instalado: liga e desliga na hora" : "Instala um leitor e pede administrador uma vez";
            AutomationProperties.SetHelpText(line.Children[1], hint.Text);
        });
        return line;
    }

    FrameworkElement LookPage()
    {
        var tiles = new UniformGrid { Columns = narrow ? 3 : 5, Margin = new Thickness(-4, 0, -4, 0) };
        if (presetImages == null) presetImages = Presets.Select((p, i) => PresetImage(i)).ToArray();
        for (int i = 0; i < Presets.Length; i++)
        {
            int n = i;
            var content = new StackPanel();
            content.Children.Add(new Border { Height = 56, CornerRadius = new CornerRadius(5, 5, 0, 0), Margin = new Thickness(1, 1, 1, 0), Background = new ImageBrush(presetImages[i]) { Stretch = Stretch.UniformToFill } });
            content.Children.Add(new TextBlock { Text = PresetNames[i], FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 7) });
            var b = new RadioButton { Content = content, GroupName = "Estilo do vidro", Margin = new Thickness(4, 0, 4, narrow ? 8 : 0) };
            b.SetResourceReference(StyleProperty, "Tile");
            AutomationProperties.SetName(b, PresetNames[i]);
            sync.Add(() => b.IsChecked = Chosen(n));
            b.Checked += (o, e) =>
            {
                if (syncing) return;
                for (int k = 0; k < GlassFields.Length; k++) Field(GlassFields[k]).SetValue(s, Presets[n][k]);
                s.Shine = n == ShinePreset;
                Changed();
            };
            tiles.Children.Add(b);
        }

        var note = Small("");
        sync.Add(() => note.Text = Enumerable.Range(0, Presets.Length).Any(Chosen) ? "8 ajustes finos, como desfoque e brilho" : "Personalizado");
        var name = new StackPanel();
        name.Children.Add(new TextBlock { Text = "Personalizar o vidro", FontWeight = FontWeights.SemiBold });
        name.Children.Add(note);
        var fold = new ToggleButton { Content = name, IsChecked = fine, Margin = new Thickness(0, 4, 0, 0) };
        fold.SetResourceReference(StyleProperty, "Fold");
        AutomationProperties.SetName(fold, "Personalizar o vidro");
        var sliders = Stack(6,
            Slide("Desfoque", "Blur", 0, 40, 1, " px"),
            Slide("Refração", "Refraction", 0, 100, 1, " px"),
            Slide("Largura da borda", "Edge", 4, 80, 1, " px"),
            Slide("Separação de cores", "Chroma", 0, 50, 0.01, "%"),
            Slide("Brilho da borda", "Glow", 0, 100, 0.01, "%"),
            Slide("Saturação", "Saturation", 0, 200, 0.01, "%"),
            Slide("Granulado", "Noise", 0, 15, 0.01, "%"),
            Slide("Força da cor", "Tint", 0, 100, 0.01, "%"));
        sliders.Margin = new Thickness(16, 0, 16, 16);
        sliders.Visibility = fine ? Visibility.Visible : Visibility.Collapsed;
        fold.Click += (o, e) => { fine = fold.IsChecked == true; sliders.Visibility = fine ? Visibility.Visible : Visibility.Collapsed; };

        var glass = new StackPanel();
        glass.Children.Add(CardTitle("droplet", "Vidro"));
        var first = Stack(14, tiles, Swatches("Cor do vidro", "TintColor", TintColors));
        first.Margin = new Thickness(16, 12, 16, 12);
        glass.Children.Add(first);
        glass.Children.Add(fold);
        glass.Children.Add(sliders);

        string[] modes = { "auto", "light", "dark" };
        return Stack(16, Frame(glass),
            Card("maximize", "Formato",
                Slide("Tamanho", "Scale", 70, 200, 0.01, "%"),
                Slide("Largura", "Width", 180, 380, 1, " px"),
                Slide("Cantos", "Radius", 0, 60, 1, " px")),
            Card("palette", "Barras e texto",
                Swatches("Cor das barras", "Accent", BarColors),
                Row("Cor do texto", null, Segments("Cor do texto", new[] { "Automática", "Clara", "Escura" }, i => s.TextMode == modes[i], i => s.TextMode = modes[i])),
                SwitchLine("Avisar pela cor", "Amarelo em 75% e vermelho em 90%", "Alerts")));
    }

    bool Chosen(int preset)
    {
        return s.Shine == (preset == ShinePreset) && Enumerable.Range(0, GlassFields.Length).All(n => Math.Abs((double)Field(GlassFields[n]).GetValue(s) - Presets[preset][n]) < 0.0001);
    }

    // O próprio vidro do estilo, desenhado sobre um fundo listrado.
    static BitmapSource PresetImage(int preset)
    {
        const int w = 260, h = 140, gw = 170, gh = 92;
        var look = new Settings { Shine = preset == ShinePreset, Radius = 24 };
        for (int k = 0; k < GlassFields.Length; k++) Field(GlassFields[k]).SetValue(look, Presets[preset][k]);
        look.Edge = Math.Min(look.Edge, 30);
        var back = new int[w * h];
        for (int i = 0; i < back.Length; i++)
        {
            double t = (i % w * 0.9 + i / w * 0.42) / 34 % 1, soft = Math.Max(0, Math.Min(1, (Math.Abs(t - 0.5) - 0.25) * 17 + 0.5));
            back[i] = 255 << 24 | (int)(56 + 145 * soft) << 16 | (int)(73 + 66 * soft) << 8 | (int)(125 + 14 * soft);
        }
        using (var image = Renderer.ToBitmap(back, w, h))
        {
            double lum;
            using (var g = D.Graphics.FromImage(image))
            using (var glass = Renderer.ToBitmap(Glass.Render(From(back, w, h), (w - gw) / 2, (h - gh) / 2, gw, gh, 1, look, new Glass.Room(), out lum), gw, gh))
                g.DrawImage(glass, (w - gw) / 2, (h - gh) / 2, gw, gh);
            return Source(image);
        }
    }

    FrameworkElement GeneralPage()
    {
        string[] themes = { "auto", "light", "dark" };
        var reset = Button("Restaurar", false);
        reset.Click += (o, e) => Ask("Restaurar os padrões?", "Conteúdo, aparência e funcionamento voltam ao original. O lugar do widget na tela continua o mesmo.", "Restaurar", "Cancelar", yes =>
        {
            if (!yes) return;
            s.Reset();
            forcedTheme = null;
            data = metrics.Read(s);
            ApplyTheme();
            Changed();
        });
        return Stack(16,
            Rows(SwitchLine("Abrir junto com o Windows", null, "StartWithWindows"),
                SwitchLine("Ícone na bandeja", "Perto do relógio, com atalho para estes ajustes", "ShowTray"),
                Slide("Atualizar a cada", "Interval", 1, 30, 1, " s")),
            Rows(Row("Tema desta janela", "O widget não muda", Segments("Tema desta janela", new[] { "Automático", "Claro", "Escuro" },
                i => (forcedTheme ?? s.Theme) == themes[i], i => { s.Theme = themes[i]; forcedTheme = null; ApplyTheme(); }))),
            CpuSensor.Installed ? Rows(Row("Leitor da temperatura do processador", "Instalado. Fica dormindo enquanto a temperatura estiver desligada.", RemoveSensor()),
                Row("Restaurar padrões", "O lugar na tela continua o mesmo", reset)) : Rows(Row("Restaurar padrões", "O lugar na tela continua o mesmo", reset)));
    }

    Button RemoveSensor()
    {
        var b = Button("Remover", false);
        AutomationProperties.SetName(b, "Remover o leitor da temperatura");
        b.Click += (o, e) =>
        {
            if (sensorBusy) return;
            Ask("Remover o leitor da temperatura?", "O Windows vai pedir permissão de administrador. Para ver a temperatura de novo, será preciso instalar outra vez.\n\n" +
                "Se quiser só esconder o número, desligue Temperatura em Conteúdo. O PawnIO continua no PC, porque outros programas podem usá-lo.",
                "Remover", "Cancelar", yes => { if (yes) RunSensor(false); });
        };
        return b;
    }

    FrameworkElement AboutPage()
    {
        var v = Assembly.GetExecutingAssembly().GetName().Version;
        var name = new StackPanel { Orientation = Orientation.Horizontal };
        name.Children.Add(Themed(new TextBlock { Text = "Lume", FontSize = 20, FontWeight = FontWeights.SemiBold }, TextBlock.ForegroundProperty, "Hi"));
        var tag = Themed(new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }, Border.BackgroundProperty, "Soft");
        tag.Child = Themed(new TextBlock { Text = "Versão " + v.ToString(3), FontSize = 12, FontWeight = FontWeights.SemiBold }, TextBlock.ForegroundProperty, "Link");
        name.Children.Add(tag);
        var words = new StackPanel { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(name);
        words.Children.Add(Small("Widget de desempenho em vidro líquido"));
        var card = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 20, 16, 20) };
        card.Children.Add(Logo(64));
        card.Children.Add(words);
        return Stack(16, Frame(card), Rows(
            LinkRow("github", "Página do projeto", "Código aberto, licença MIT", "Abrir", ""),
            LinkRow("bug", "Achou um problema?", "Conte o que aconteceu", "Relatar", "/issues"),
            LinkRow("license", "Licenças de terceiros", "Projetos usados no Lume", "Ver", "/blob/main/THIRD-PARTY.md"),
            LinkRow("shield", "O Lume não envia nada", "Só usa a internet se você ligar a temperatura da CPU, para baixar o driver uma vez.", null, null)));
    }

    FrameworkElement LinkRow(string icon, string text, string hint, string action, string address)
    {
        Button b = null;
        if (action != null)
        {
            b = new Button { Content = action };
            b.SetResourceReference(StyleProperty, "LinkBtn");
            AutomationProperties.SetName(b, text);
            b.Click += (o, e) => { try { using (Process.Start(Site + address)) { } } catch (System.ComponentModel.Win32Exception) { } }; // sem navegador
        }
        var row = Row(text, hint, b);
        row.ColumnDefinitions.Insert(0, new ColumnDefinition { Width = new GridLength(34) });
        foreach (UIElement e in row.Children) Grid.SetColumn(e, Grid.GetColumn(e) + 1);
        var i = Sized(Glyph(icon, "Tx2"), 20);
        i.HorizontalAlignment = HorizontalAlignment.Left;
        row.Children.Add(i);
        return row;
    }

    // ---------- Peças ----------

    static Path Glyph(string name, string color)
    {
        var p = new Path { Data = Geometry.Parse(Icons[name]), StrokeThickness = 1.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Width = 24, Height = 24 };
        if (color != null) p.SetResourceReference(Shape.StrokeProperty, color);
        return p;
    }

    static Viewbox Sized(UIElement content, double side)
    {
        return new Viewbox { Width = side, Height = side, Child = content, VerticalAlignment = VerticalAlignment.Center };
    }

    // O ícone do próprio programa, sem precisar de outro arquivo.
    static Image Logo(double side)
    {
        var image = new Image { Width = side, Height = side };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        IntPtr icon = LoadImage(GetModuleHandle(null), new IntPtr(32512), 1, 128, 128, 0);
        if (icon == IntPtr.Zero) return image;
        image.Source = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, null);
        DestroyIcon(icon);
        return image;
    }

    static TextBlock Small(string text)
    {
        return Themed(new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap }, TextBlock.ForegroundProperty, "Tx2");
    }

    static StackPanel Stack(double gap, params UIElement[] items)
    {
        var p = new StackPanel();
        foreach (FrameworkElement i in items)
        {
            if (p.Children.Count > 0) i.Margin = new Thickness(i.Margin.Left, i.Margin.Top + gap, i.Margin.Right, i.Margin.Bottom);
            p.Children.Add(i);
        }
        return p;
    }

    // Duas colunas de cartões, ou uma só na janela estreita.
    FrameworkElement Columns(params FrameworkElement[] cards)
    {
        if (narrow) return Stack(16, cards);
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < cards.Length; i++)
        {
            if (i % 2 == 0) g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(cards[i], i / 2);
            Grid.SetColumn(cards[i], i % 2 * 2);
            if (i > 1) cards[i].Margin = new Thickness(0, 16, 0, 0);
            g.Children.Add(cards[i]);
        }
        return g;
    }

    static Border Frame(UIElement content)
    {
        var b = Themed(new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Child = content }, Border.BackgroundProperty, "Card");
        b.SetResourceReference(Border.BorderBrushProperty, "Line");
        return b;
    }

    static FrameworkElement CardTitle(string icon, string text)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 14, 16, 0) };
        if (icon != null) p.Children.Add(Sized(Glyph(icon, "Tx2"), 20));
        var t = Themed(new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(icon == null ? 0 : 10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }, TextBlock.ForegroundProperty, "Hi");
        AutomationProperties.SetHeadingLevel(t, AutomationHeadingLevel.Level2);
        p.Children.Add(t);
        return p;
    }

    static Border Card(string icon, string title, params UIElement[] rows)
    {
        var p = new StackPanel();
        p.Children.Add(CardTitle(icon, title));
        var inside = Stack(10, rows);
        inside.Margin = new Thickness(16, 12, 16, 16);
        p.Children.Add(inside);
        return Frame(p);
    }

    // Lista com uma linha separando cada item.
    static Border Rows(params FrameworkElement[] rows)
    {
        var p = new StackPanel();
        foreach (var r in rows)
        {
            var b = Themed(new Border { BorderThickness = new Thickness(0, p.Children.Count > 0 ? 1 : 0, 0, 0), Padding = new Thickness(16, 11, 16, 11), Child = r }, Border.BorderBrushProperty, "Line");
            p.Children.Add(b);
        }
        return Frame(p);
    }

    // Nome e explicação à esquerda, controle à direita.
    static Grid Row(string text, string hint, UIElement control)
    {
        var g = new Grid { MinHeight = 24, Background = Brushes.Transparent };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        words.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        if (hint != null) words.Children.Add(Small(hint));
        g.Children.Add(words);
        if (control != null) { Grid.SetColumn(control, 1); g.Children.Add(control); }
        return g;
    }

    static Button Button(string text, bool main)
    {
        var b = new Button { Content = text, Tag = main ? "Main" : null };
        b.SetResourceReference(StyleProperty, "Btn");
        return b;
    }

    // ---------- Controles ----------

    static FieldInfo Field(string name) { return typeof(Settings).GetField(name); }

    // unit converte o número mostrado no valor gravado (12% -> 0.12).
    Grid Slide(string text, string field, double min, double max, double unit, string suffix)
    {
        var slider = new Slider { Minimum = min, Maximum = max, TickFrequency = 1, IsSnapToTickEnabled = true, SmallChange = 1, LargeChange = Math.Max(1, Math.Round((max - min) / 10)) };
        slider.SetResourceReference(StyleProperty, "Slide");
        AutomationProperties.SetName(slider, text);
        var value = Themed(new TextBlock { TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center }, TextBlock.ForegroundProperty, "Tx2");
        sync.Add(() =>
        {
            double v = (double)Field(field).GetValue(s) / unit;
            slider.Value = v;
            value.Text = Math.Round(v) + suffix;
        });
        slider.ValueChanged += (o, e) => Update(field, Math.Round(e.NewValue * unit, 4));
        slider.PreviewMouseLeftButtonDown += GrabThumb;
        var g = new Grid { MinHeight = 24 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(narrow ? 110 : 138) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        Grid.SetColumn(slider, 1);
        Grid.SetColumn(value, 2);
        g.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        g.Children.Add(slider);
        g.Children.Add(value);
        return g;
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

    Grid SwitchLine(string text, string hint, string field, string spoken = null)
    {
        return SwitchLine(text, hint, () => (bool)Field(field).GetValue(s), v => Update(field, v), spoken);
    }

    Grid SwitchLine(string text, string hint, Func<bool> get, Action<bool> set, string spoken = null)
    {
        var sw = new CheckBox();
        sw.SetResourceReference(StyleProperty, "Switch");
        AutomationProperties.SetName(sw, spoken ?? text);
        if (hint != null) AutomationProperties.SetHelpText(sw, hint);
        var g = Row(text, hint, sw);
        g.Cursor = Cursors.Hand;
        sync.Add(() => sw.IsChecked = get());
        RoutedEventHandler flip = (o, e) => { if (!syncing) set(sw.IsChecked == true); };
        sw.Checked += flip;
        sw.Unchecked += flip;
        // A linha inteira liga e desliga, desde que o clique comece e termine nela.
        bool pressed = false;
        g.MouseLeftButtonDown += (o, e) => pressed = true;
        g.MouseLeave += (o, e) => pressed = false;
        g.MouseLeftButtonUp += (o, e) => { if (pressed) sw.IsChecked = sw.IsChecked != true; pressed = false; };
        return g;
    }

    Grid Segments(string group, string[] names, Func<int, bool> chosen, Action<int> choose)
    {
        var g = new Grid();
        for (int i = 0; i < names.Length; i++)
        {
            int n = i;
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(names[i].Length + 5, GridUnitType.Star) });
            var b = new RadioButton { Content = names[i], GroupName = group, Margin = new Thickness(i > 0 ? -1 : 0, 0, 0, 0), Tag = i == 0 ? "First" : i == names.Length - 1 ? "Last" : null };
            b.SetResourceReference(StyleProperty, "Segment");
            Grid.SetColumn(b, i);
            g.Children.Add(b);
            sync.Add(() => b.IsChecked = chosen(n));
            b.Checked += (o, e) => { if (syncing) return; choose(n); Changed(); };
        }
        AutomationProperties.SetName(g, group);
        return g;
    }

    FrameworkElement Swatches(string text, string field, string[] colors)
    {
        var box = new TextBox();
        box.SetResourceReference(StyleProperty, "Code");
        AutomationProperties.SetName(box, "Código: " + text);
        var dots = new StackPanel { Orientation = Orientation.Horizontal };
        for (int i = 0; i < colors.Length; i += 2)
        {
            string hex = colors[i];
            int c = Settings.Rgb(hex, 0);
            bool bright = (c >> 16 & 255) * 0.3 + (c >> 8 & 255) * 0.59 + (c & 255) * 0.11 > 130;
            var dot = new RadioButton { Background = Solid(hex), Foreground = bright ? Brushes.Black : Brushes.White, GroupName = field, ToolTip = colors[i + 1] };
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
        var line = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(box, Dock.Right);
        line.Children.Add(box);
        line.Children.Add(dots);
        var p = new StackPanel();
        p.Children.Add(new TextBlock { Text = text });
        p.Children.Add(line);
        return p;
    }

    // Pergunta dentro da janela. "no" nulo mostra só um botão.
    void Ask(string title, string text, string yes, string no, Action<bool> done)
    {
        if (question != null) root.Children.Remove(question);
        var layer = new Grid { Background = Solid("#99000000") };
        Grid.SetColumnSpan(layer, 2);
        KeyboardNavigation.SetTabNavigation(layer, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetControlTabNavigation(layer, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetDirectionalNavigation(layer, KeyboardNavigationMode.Cycle);
        var before = Keyboard.FocusedElement;
        Action<bool> close = answer =>
        {
            if (question != layer) return;
            root.Children.Remove(layer);
            question = null;
            menu.IsEnabled = body.IsEnabled = true;
            if (before != null) before.Focus();
            SwitchLive();
            if (done != null) done(answer);
        };
        var words = Stack(6, Themed(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap }, TextBlock.ForegroundProperty, "Hi"),
            Themed(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, LineHeight = 20 }, TextBlock.ForegroundProperty, "Tx2"));
        words.Margin = new Thickness(20);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = Button(yes, true);
        ok.Click += (o, e) => close(true);
        Button first = ok;
        if (no != null)
        {
            first = Button(no, false);
            first.Margin = new Thickness(0, 0, 8, 0);
            first.Click += (o, e) => close(false);
            buttons.Children.Add(first);
        }
        buttons.Children.Add(ok);
        var foot = Themed(new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(20, 14, 20, 14), Child = buttons }, Border.BorderBrushProperty, "Line");
        var card = new StackPanel();
        card.Children.Add(words);
        card.Children.Add(foot);
        var frame = Frame(card);
        frame.Width = 420;
        frame.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(frame, title);
        layer.Children.Add(frame);
        layer.KeyDown += (o, e) => { if (e.Key == Key.Escape) { e.Handled = true; close(false); } };
        question = layer;
        root.Children.Add(layer);
        SwitchLive();
        first.Loaded += (o, e) => first.Focus();
    }

    void Sync()
    {
        syncing = true;
        foreach (var a in sync) a();
        syncing = false;
        DropPen();
        QueueDraw();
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

    // Liga e desliga só o número. O leitor continua no PC, então administrador só é pedido para instalar, reparar ou remover.
    void SwitchSensor(bool on)
    {
        if (sensorBusy) { Sync(); return; }
        if (!on) { ShowSensor(false); return; }
        if (CpuSensor.Ready) { ShowSensor(true); CheckSensor(); return; }
        Sync(); // continua desligado até o leitor existir
        Ask("Instalar o leitor de temperatura?", (CpuSensor.DriverInstalled()
            ? "O PawnIO, o driver que lê o processador, já está neste PC. Falta só o leitor do Lume, que abre junto com o Windows.\n\n"
            : "Para ler a temperatura do processador, o Lume precisa instalar:\n\n" +
              "•  o PawnIO, um driver aberto e assinado, baixado do GitHub oficial (3,4 MB);\n" +
              "•  um leitor que abre junto com o Windows.\n\n" +
              "Alguns jogos com antitrapaça podem reclamar desse tipo de driver.\n\n") +
            "O Windows vai pedir permissão de administrador só agora. Depois, você liga e desliga sem perguntas.",
            "Instalar", "Cancelar", yes => { if (yes) RunSensor(true); });
    }

    // O leitor já está instalado: confere se ele responde e, se não, oferece o reparo.
    void CheckSensor()
    {
        int check = ++sensorCheck;
        System.Threading.Tasks.Task.Factory.StartNew(() =>
        {
            bool reading = WaitSensor(), running = CpuTemp.Running;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (check != sensorCheck || !s.ShowCpuTemp || sensorBusy) return;
                if (reading) { data = metrics.Read(s); DropPen(); QueueDraw(); return; }
                if (question != null) return;
                if (running) Ask(SensorTitle, NoReading, "Entendi", null, null);
                else Ask(SensorTitle, "O leitor está instalado, mas não está aberto. Se você acabou de instalar, reinicie o PC. Senão, o Lume pode reparar; o Windows vai pedir permissão de administrador.",
                    "Reparar", "Agora não", yes => { if (yes) RunSensor(true); });
            }));
        });
    }

    const string SensorTitle = "Temperatura do processador", NoReading = "O leitor está funcionando, mas este processador não informou a temperatura.";

    static bool WaitSensor()
    {
        for (int i = 0; i < 24; i++)
        {
            if (CpuTemp.Read() > 0) return true;
            System.Threading.Thread.Sleep(500);
        }
        return false;
    }

    // Instala (ou repara) e remove, como administrador.
    void RunSensor(bool install)
    {
        sensorBusy = true;
        Sync();
        System.Threading.Tasks.Task.Factory.StartNew(() =>
        {
            int code = CpuSensor.Elevate(install);
            bool reading = install && code == CpuSensor.Ok && WaitSensor();
            Dispatcher.BeginInvoke(new Action(() => SensorDone(install, code, reading)));
        });
    }

    void SensorDone(bool install, int code, bool reading)
    {
        sensorBusy = false;
        string say = code == CpuSensor.Canceled ? null // a pessoa disse não ao Windows: nada mudou
            : !install ? code == CpuSensor.Ok ? null : "Não consegui remover o leitor da temperatura."
            : code == CpuSensor.Ok ? reading ? null : NoReading
            : code == CpuSensor.NeedsRestart ? "Pronto. Reinicie o PC para a temperatura aparecer."
            : code == CpuSensor.NoDriver ? "Não consegui baixar ou instalar o PawnIO. Confira a internet e tente de novo."
            : "Não consegui instalar o leitor da temperatura.";
        if (install && (code == CpuSensor.Ok || code == CpuSensor.NeedsRestart)) ShowSensor(true);
        else if (!install && code == CpuSensor.Ok) ShowSensor(false);
        else Sync();
        if (tab == "ger") Build(); // a linha do leitor aparece ou some
        if (say != null) Ask(SensorTitle, say, "Entendi", null, null);
    }

    void ShowSensor(bool on)
    {
        s.ShowCpuTemp = on;
        data = metrics.Read(s);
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
        if (failed) return; // o relógio dos dados tenta de novo
        saveTries = 0;
        Program.SyncStartup(s);
        Program.NotifyWidget();
    }

    // ---------- Prévia em tamanho real ----------

    void QueueDraw()
    {
        if (drawPending) return;
        drawPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() =>
        {
            drawPending = false;
            if (host == null && side == null) return;
            bool fresh = pen == null;
            if (fresh) { Spots.Fit(s, data, dpi, Here()); pen = new Renderer(s, dpi); }
            size = pen.Measure(data);
            if (host != null) DrawStage(fresh);
            else DrawSide(fresh);
        }));
    }

    FrameworkElement SidePreview()
    {
        side = new Border { Background = sideImage, CornerRadius = new CornerRadius(0, 0, 7, 7) };
        side.SizeChanged += (o, e) => QueueDraw();
        sideNote = Small("");
        sideNote.VerticalAlignment = VerticalAlignment.Center;
        sideNote.HorizontalAlignment = HorizontalAlignment.Right;
        sideNote.Margin = new Thickness(0, 14, 16, 0);
        var g = new Grid();
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition());
        g.Children.Add(CardTitle(null, "Prévia"));
        g.Children.Add(sideNote);
        side.Margin = new Thickness(0, 12, 0, 0);
        Grid.SetRow(side, 1);
        g.Children.Add(side);
        return Frame(g);
    }

    static Backdrop From(int[] px, int width, int height)
    {
        return (x, y, w, h, r, g, b) =>
        {
            for (int j = 0; j < h; j++)
            {
                int row = Math.Max(0, Math.Min(height - 1, y + j)) * width;
                for (int i = 0; i < w; i++)
                {
                    int p = px[row + Math.Max(0, Math.Min(width - 1, x + i))], k = j * w + i;
                    r[k] = p >> 16 & 255; g[k] = p >> 8 & 255; b[k] = p & 255;
                }
            }
        };
    }

    // O widget no meio, sobre o pedaço do papel de parede em que ele está.
    void DrawSide(bool fresh)
    {
        int cw = (int)Math.Round(side.ActualWidth * dpi), ch = (int)Math.Round(side.ActualHeight * dpi);
        if (cw < 40 || ch < 40) return;
        double fit = Math.Min(1, Math.Min((cw - 24.0) / size.Width, (ch - 24.0) / size.Height));
        int w = (int)Math.Ceiling(cw / fit), h = (int)Math.Ceiling(ch / fit);
        var area = Here().Bounds;
        double shrink = Math.Max(1, Math.Max((double)w / area.Width, (double)h / area.Height)); // pedaço maior que o monitor: amplia o fundo
        int pw = Math.Min(area.Width, (int)(w / shrink)), ph = Math.Min(area.Height, (int)(h / shrink));
        var part = new D.Rectangle(Math.Max(area.Left, Math.Min(area.Right - pw, place.X + size.Width / 2 - pw / 2)), Math.Max(area.Top, Math.Min(area.Bottom - ph, place.Y + size.Height / 2 - ph / 2)), pw, ph);
        string key = part + "|" + w + "x" + h;
        if (key != cropKey)
        {
            cropKey = key;
            crop = wall.Pixels(part);
            glassAt = Environment.TickCount;
            if (pw != w || ph != h) using (var small = Renderer.ToBitmap(crop, pw, ph)) crop = Resize(small, w, h);
            fresh = true;
        }
        var at = new D.Point((w - size.Width) / 2, (h - size.Height) / 2);
        int margin;
        using (var image = Renderer.ToBitmap(crop, w, h))
        {
            using (var g = D.Graphics.FromImage(image))
            using (var shade = pen.Shadow(size, out margin))
            using (var widget = pen.Compose(From(crop, w, h), at, data, fresh))
            {
                g.DrawImage(shade, at.X - margin, at.Y - margin, shade.Width, shade.Height);
                g.DrawImage(widget, at.X, at.Y, widget.Width, widget.Height);
            }
            sideImage.ImageSource = Source(image);
        }
        RenderOptions.SetBitmapScalingMode(sideImage, fit < 1 ? BitmapScalingMode.HighQuality : BitmapScalingMode.NearestNeighbor);
        sideNote.Text = fit < 0.995 ? "reduzida para caber" : s.Size == 1 ? "tamanho real" : "tamanho em " + Math.Round(s.Size * 100) + "%";
    }

    static BitmapSource Source(D.Bitmap bmp)
    {
        var d = bmp.LockBits(new D.Rectangle(D.Point.Empty, bmp.Size), D.Imaging.ImageLockMode.ReadOnly, D.Imaging.PixelFormat.Format32bppPArgb);
        var source = BitmapSource.Create(bmp.Width, bmp.Height, 96, 96, PixelFormats.Pbgra32, null, d.Scan0, d.Stride * bmp.Height, d.Stride);
        bmp.UnlockBits(d);
        source.Freeze();
        return source;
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
            for (int i = 0; i < px.Length; i++) px[i] |= 255 << 24;
            return px;
        }
    }

    // Gera uma imagem da janela, sem a barra de título e só com o papel de parede. Ela é aberta fora da tela só para montar tudo.
    public void SavePng(string path, double width)
    {
        still = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowActivated = false;
        ShowInTaskbar = false;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        MinWidth = 0;
        Width = width;
        Left = Top = -20000;
        Show();
        var end = DateTime.UtcNow.AddSeconds(2.5); // tempo para as animações e a segunda leitura dos dados
        while (DateTime.UtcNow < end)
        {
            Dispatcher.Invoke(DispatcherPriority.Background, new Action(delegate { }));
            System.Threading.Thread.Sleep(10);
        }
        var all = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
        var canvas = new DrawingVisual();
        using (var dc = canvas.RenderOpen())
        {
            dc.DrawRectangle((Brush)Resources["Page"], null, all);
            dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, all);
        }
        var bmp = new RenderTargetBitmap((int)all.Width, (int)all.Height, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(canvas);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using (var f = File.Create(path)) enc.Save(f);
        Close();
    }
}
