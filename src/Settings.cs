using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;

// Preferências do widget, gravadas em settings.ini ao lado do programa.
class Settings
{
    // O que mostrar
    public bool ShowTitle = false;
    public bool ShowCpu = true;
    public bool ShowGpu = true;
    public bool ShowGpuTemp = true;
    public bool ShowCpuTemp = false; // precisa do sensor (ver CpuSensor)
    public bool ShowVram = false;
    public bool ShowRam = true;
    public bool ShowDisks = true;
    public bool ShowNet = false;
    public bool ShowUptime = false;
    public bool ShowDetails = true;  // linha com GB livres e em uso

    // Vidro
    public double Blur = 4;          // desfoque, em pixels
    public double Refraction = 45;   // quanto a borda "puxa" a imagem, em pixels
    public double Edge = 34;         // largura da borda curva, em pixels
    public double Chroma = 0.12;     // separação de cores na borda
    public double Glow = 0.55;       // brilho do aro
    public double Tint = 0.18;       // força da cor sobre o vidro
    public double Saturation = 1.2;
    public double Noise = 0.01;      // granulado
    public double Radius = 26;       // cantos
    public bool Shine = false;       // estilo Brilhante: reflexo em cima e embaixo, contorno escuro nos lados
    public string TintColor = "#1E2030";

    // Aparência
    public string Accent = "#8CAAEE";
    public string TextMode = "auto"; // auto, light, dark
    public double Scale = 1;
    public double Width = 248;
    public string Theme = "auto";    // janela de ajustes: auto (segue o Windows), light, dark
    public bool Alerts = true;       // barra amarela em 75% e vermelha em 90%

    // Comportamento
    public double Interval = 2;      // segundos
    public bool Locked = false;
    public bool StartWithWindows = true;
    public bool ShowTray = true;     // ícone perto do relógio
    public bool Mirror = false;      // mostra uma cópia em cada um dos outros monitores
    public double X = double.NaN;
    public double Y = double.NaN;
    public string Spot = "";         // lugar pronto na tela (ver Spots); vazio = onde foi solto

    // Tamanho em uso: o escolhido ou, na tela cheia, o que Spots.Fit calculou. Não é gravado.
    public double Zoom { get; set; }
    public double Size { get { return Zoom > 0 ? Zoom : Scale; } }

    static readonly string IniPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.ini");

    static FieldInfo[] Fields()
    {
        return typeof(Settings).GetFields(BindingFlags.Public | BindingFlags.Instance);
    }

    public static Settings Load() { return TryLoad() ?? new Settings(); }

    // Devolve null se o arquivo existe mas não deu para ler: quem chama não pode confundir isso com "tudo no padrão".
    public static Settings TryLoad()
    {
        var s = new Settings();
        string[] lines = null;
        bool read = true;
        Exclusive(() => { if (File.Exists(IniPath)) read = Retry(() => lines = File.ReadAllLines(IniPath)); });
        if (!read) return null;
        if (lines != null) foreach (var line in lines) s.Set(line);
        s.Clean();
        return s;
    }

    // Traz valores inválidos (arquivo editado à mão ou corrompido) para dentro dos limites da janela de ajustes.
    public void Clean()
    {
        var d = new Settings();
        Blur = Fit(Blur, 0, 40, d.Blur);
        Refraction = Fit(Refraction, 0, 100, d.Refraction);
        Edge = Fit(Edge, 4, 80, d.Edge);
        Chroma = Fit(Chroma, 0, 0.5, d.Chroma);
        Glow = Fit(Glow, 0, 1, d.Glow);
        Tint = Fit(Tint, 0, 1, d.Tint);
        Saturation = Fit(Saturation, 0, 2, d.Saturation);
        Noise = Fit(Noise, 0, 0.15, d.Noise);
        Radius = Fit(Radius, 0, 60, d.Radius);
        Scale = Fit(Scale, 0.7, 2, d.Scale);
        Width = Fit(Width, 180, 380, d.Width);
        Interval = Fit(Interval, 1, 30, d.Interval);
        X = Fit(X, -100000, 100000, double.NaN);
        Y = Fit(Y, -100000, 100000, double.NaN);
        if (Array.IndexOf(Spots.Names, Spot) < 0) Spot = "";
        if (Rgb(TintColor, -1) < 0) TintColor = d.TintColor;
        if (Rgb(Accent, -1) < 0) Accent = d.Accent;
        if (TextMode != "light" && TextMode != "dark") TextMode = d.TextMode;
        if (Theme != "light" && Theme != "dark") Theme = d.Theme;
    }

    static double Fit(double v, double min, double max, double standard)
    {
        return double.IsNaN(v) ? standard : Math.Max(min, Math.Min(max, v));
    }

    // Aplica uma linha "Nome=valor"; ignora nomes desconhecidos e valores inválidos.
    public void Set(string line)
    {
        int i = line.IndexOf('=');
        if (i < 1) return;
        var f = typeof(Settings).GetField(line.Substring(0, i).Trim(), BindingFlags.Public | BindingFlags.Instance);
        string v = line.Substring(i + 1).Trim();
        if (f == null) return;
        if (f.FieldType == typeof(string)) f.SetValue(this, v);
        else if (f.FieldType == typeof(bool)) { bool b; if (bool.TryParse(v, out b)) f.SetValue(this, b); }
        else { double d; if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) f.SetValue(this, d); }
    }

    // Grava num arquivo temporário e troca, para uma queda de energia não deixar o arquivo pela metade.
    public bool Save()
    {
        var sb = new StringBuilder();
        foreach (var f in Fields())
            sb.AppendLine(f.Name + "=" + Convert.ToString(f.GetValue(this), CultureInfo.InvariantCulture));
        bool done = false;
        Exclusive(() => done = Retry(() =>
        {
            string temp = IniPath + ".tmp";
            File.WriteAllText(temp, sb.ToString());
            if (File.Exists(IniPath)) File.Replace(temp, IniPath, null);
            else File.Move(temp, IniPath);
        }));
        return done;
    }

    // O widget é dono da posição e a janela de ajustes é dona do resto: um nunca apaga o que o outro gravou.
    public static void SavePlace(int x, int y, string spot)
    {
        Exclusive(() => { var s = TryLoad(); if (s == null) return; s.X = x; s.Y = y; s.Spot = spot; s.Save(); });
    }

    public bool SaveAllButPlace()
    {
        bool done = false;
        Exclusive(() => { var now = TryLoad(); if (now == null) return; X = now.X; Y = now.Y; Spot = now.Spot; done = Save(); });
        return done;
    }

    // Um processo por vez no arquivo.
    static void Exclusive(Action action)
    {
        using (var gate = new Mutex(false, "Lume.File"))
        {
            bool mine;
            try { mine = gate.WaitOne(2000); }
            catch (AbandonedMutexException) { mine = true; }
            try { action(); }
            finally { if (mine) gate.ReleaseMutex(); }
        }
    }

    // Insiste se outro programa (antivírus, editor) estiver com o arquivo aberto. Devolve false se não conseguiu.
    static bool Retry(Action action)
    {
        for (int i = 0; i < 10; i++)
        {
            try { action(); return true; }
            catch (IOException) { Thread.Sleep(15); }
            catch (UnauthorizedAccessException) { Thread.Sleep(15); }
        }
        return false;
    }

    // "#RRGGBB" -> 0xRRGGBB
    public static int Rgb(string hex, int fallback)
    {
        int v;
        return hex != null && hex.Length == 7 && hex[0] == '#' && int.TryParse(hex.Substring(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out v) ? v : fallback;
    }

    // Volta tudo ao padrão, menos a posição na tela.
    public void Reset()
    {
        var d = new Settings { X = X, Y = Y, Spot = Spot };
        foreach (var f in Fields()) f.SetValue(this, f.GetValue(d));
    }
}
