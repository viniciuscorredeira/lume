using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Janela do instalador e da remoção. Uma tela com as escolhas e outra com o resultado.
class SetupWindow : Window
{
    readonly bool remove;
    readonly StackPanel page = new StackPanel { Margin = new Thickness(28, 26, 28, 24) };
    readonly Version old = Setup.Installed();
    readonly Func<bool> removeSensor; // null se o leitor de temperatura não estiver instalado
    bool startup, desktop, sensor = true, settings;
    bool busy;
    public bool Removed { get; private set; }

    public SetupWindow(bool remove, Func<bool> removeSensor = null, bool? light = null)
    {
        this.remove = remove;
        this.removeSensor = removeSensor;
        startup = Setup.StartsWithWindows;
        desktop = Setup.OnDesktop;
        Title = remove ? "Remover o Lume" : "Instalador do Lume";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.CanMinimize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 14;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        UseLayoutRounding = true;
        Resources = Palette.Controls();
        Palette.Paint(this, light ?? Palette.SystemLight());
        SourceInitialized += (o, e) => Palette.Paint(this, light ?? Palette.SystemLight());
        Closing += (o, e) => e.Cancel = busy;
        Content = page;
        if (remove) AskRemove();
        else AskInstall();
    }

    // ---------- Telas ----------

    void AskInstall(string error = null)
    {
        Version mine = Setup.Mine;
        string title = "Instalar o Lume", action = "Instalar", hint = "Versão " + mine.ToString(3);
        if (old != null)
        {
            int order = old.CompareTo(mine);
            title = order < 0 ? "Atualizar o Lume" : order == 0 ? "O Lume já está instalado" : "Você já tem um Lume mais novo";
            action = order < 0 ? "Atualizar" : order == 0 ? "Reinstalar" : "Instalar mesmo assim";
            hint = order == 0 ? "Versão " + mine.ToString(3) : "Da versão " + old.ToString(3) + " para a " + mine.ToString(3);
        }
        Show(title, hint, error,
            Rows(Switch("Abrir junto com o Windows", null, startup, v => startup = v),
                Switch("Atalho na área de trabalho", null, desktop, v => desktop = v)),
            Small(old != null ? "Suas preferências continuam as mesmas." : "Instala só na sua conta e não precisa de administrador. Para remover depois, use Aplicativos instalados, no Windows."),
            Buttons("Cancelar", Close, action, () => Work("Instalando…", () => { Setup.Install(startup, desktop); Setup.Open(); return null; }, Installed, AskInstall)));
    }

    void Installed()
    {
        Show(old != null && old < Setup.Mine ? "Lume atualizado" : "Lume instalado", "Ele já está na sua área de trabalho.", null,
            Rows(Line("Mudar o vidro, o lugar ou o conteúdo", "Clique duas vezes no widget"),
                Line("Abrir de novo", "Procure por Lume no menu Iniciar")),
            Small("Você já pode apagar o instalador da pasta Downloads."),
            Buttons("Abrir ajustes", () => { Setup.Open("--settings"); Close(); }, "Concluir", Close));
    }

    void AskRemove(string error = null)
    {
        var rows = new System.Collections.Generic.List<FrameworkElement>();
        if (removeSensor != null) rows.Add(Switch("Remover o leitor de temperatura", "O Windows vai pedir permissão de administrador", sensor, v => sensor = v));
        rows.Add(Switch("Apagar minhas preferências", "Desligado, elas voltam se você instalar de novo", settings, v => settings = v));
        Show("Remover o Lume?", "O widget e os atalhos saem deste PC.", error, Rows(rows.ToArray()),
            Buttons("Cancelar", Close, "Remover", () => Work("Removendo…", () =>
            {
                if (removeSensor != null && sensor && !removeSensor()) return "O leitor de temperatura não foi removido, então nada mudou. Tente de novo ou desligue essa opção.";
                Setup.Uninstall(settings);
                return null;
            }, Gone, AskRemove)));
    }

    void Gone()
    {
        Removed = true;
        Show("Lume removido", settings ? "Suas preferências também foram apagadas." : "Suas preferências ficaram guardadas.", null, Buttons(null, null, "Concluir", Close));
    }

    // Faz o trabalho fora da tela, para a janela não travar. "job" devolve o motivo se não der certo.
    async void Work(string text, Func<string> job, Action done, Action<string> again)
    {
        busy = true;
        Show(text, "Leva poucos segundos.", null);
        string error = null;
        try { error = await Task.Run(job); }
        catch (Exception e) { error = "Não deu certo: " + e.Message; }
        busy = false;
        if (error == null) done();
        else again(error);
    }

    // ---------- Peças ----------

    void Show(string title, string hint, string error, params FrameworkElement[] parts)
    {
        page.Children.Clear();
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
        var name = Text(title, 20, "Hi");
        name.FontWeight = FontWeights.SemiBold;
        AutomationProperties.SetHeadingLevel(name, AutomationHeadingLevel.Level1);
        words.Children.Add(name);
        words.Children.Add(Text(hint, 14, "Tx2"));
        var top = new DockPanel();
        top.Children.Add(Palette.Logo(56));
        top.Children.Add(words);
        page.Children.Add(top);
        if (error != null) page.Children.Add(new TextBlock { Text = error, Foreground = Palette.Solid("#E03E3E"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 16, 0, 0) });
        foreach (var p in parts)
        {
            p.Margin = new Thickness(0, p is TextBlock ? 12 : 20, 0, 0);
            page.Children.Add(p);
        }
    }

    static TextBlock Text(string text, double size, string color)
    {
        var t = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, color);
        return t;
    }

    static TextBlock Small(string text) { return Text(text, 12, "Tx2"); }

    static Border Rows(params FrameworkElement[] rows)
    {
        var p = new StackPanel();
        foreach (var r in rows)
        {
            var b = new Border { BorderThickness = new Thickness(0, p.Children.Count > 0 ? 1 : 0, 0, 0), Padding = new Thickness(16, 11, 16, 11), Child = r };
            b.SetResourceReference(Border.BorderBrushProperty, "Line");
            p.Children.Add(b);
        }
        var card = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Child = p };
        card.SetResourceReference(Border.BackgroundProperty, "Card");
        card.SetResourceReference(Border.BorderBrushProperty, "Line");
        return card;
    }

    static StackPanel Line(string text, string hint)
    {
        var p = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        p.Children.Add(Text(text, 14, "Tx"));
        if (hint != null) p.Children.Add(Small(hint));
        return p;
    }

    // A linha inteira liga e desliga.
    static FrameworkElement Switch(string text, string hint, bool on, Action<bool> set)
    {
        var sw = new CheckBox { IsChecked = on };
        sw.SetResourceReference(StyleProperty, "Switch");
        AutomationProperties.SetName(sw, text);
        if (hint != null) AutomationProperties.SetHelpText(sw, hint);
        sw.Checked += (o, e) => set(true);
        sw.Unchecked += (o, e) => set(false);
        DockPanel.SetDock(sw, Dock.Right);
        var row = new DockPanel { MinHeight = 24, Background = Brushes.Transparent, Cursor = Cursors.Hand };
        row.Children.Add(sw);
        row.Children.Add(Line(text, hint));
        row.MouseLeftButtonUp += (o, e) => { if (!sw.IsMouseOver) sw.IsChecked = sw.IsChecked != true; };
        return row;
    }

    // Enter aciona o principal e Esc, o outro.
    static StackPanel Buttons(string other, Action onOther, string main, Action onMain)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        if (other != null) p.Children.Add(Button(other, onOther, false));
        p.Children.Add(Button(main, onMain, true));
        return p;
    }

    static Button Button(string text, Action act, bool main)
    {
        var b = new Button { Content = text, Tag = main ? "Main" : null, IsDefault = main, IsCancel = text == "Cancelar", MinWidth = 104, Margin = new Thickness(8, 0, 0, 0) };
        b.SetResourceReference(StyleProperty, "Btn");
        b.Click += (o, e) => act();
        return b;
    }

    // Imagem de uma das telas, para conferir o visual sem instalar nada.
    public void SavePng(string file, string screen)
    {
        if (screen == "fim") { if (remove) Gone(); else Installed(); }
        if (screen == "erro") { if (remove) AskRemove("O leitor de temperatura não foi removido, então nada mudou. Tente de novo ou desligue essa opção."); else AskInstall("Não deu certo: o arquivo está em uso."); }
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -5000;
        ShowActivated = ShowInTaskbar = false;
        Show();
        UpdateLayout();
        var draw = new DrawingVisual();
        double w = page.ActualWidth + 56, h = page.ActualHeight + 50;
        using (var d = draw.RenderOpen())
        {
            d.DrawRectangle(Background, null, new Rect(0, 0, w, h));
            d.DrawRectangle(new VisualBrush(page) { Stretch = Stretch.None }, null, new Rect(28, 26, page.ActualWidth, page.ActualHeight));
        }
        var image = new RenderTargetBitmap((int)(w * 2), (int)(h * 2), 192, 192, PixelFormats.Pbgra32);
        image.Render(draw);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using (var f = File.Create(file)) png.Save(f);
        Close();
    }
}
