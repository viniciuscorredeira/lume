using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

static class Program
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessage(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, int msg, IntPtr w, IntPtr l, int flags, int wait, out IntPtr result);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int command);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Rect r);
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int L, T, R, B; }

    // Mensagem com que a janela de configurações avisa o widget de que algo mudou.
    public static readonly int ReloadMessage = RegisterWindowMessage("Lume.Reload");

    // Mensagem que leva o widget para outro ponto da tela (x, y).
    public static readonly int MoveMessage = RegisterWindowMessage("Lume.Move");

    // Mensagem que põe o widget num lugar pronto (número em Spots.Names) e responde em qual ele está. AskSpot só pergunta.
    public static readonly int SpotMessage = RegisterWindowMessage("Lume.Spot");
    public const int AskSpot = 99;

    // Lugar pronto em que o widget ficou; -1 se ele não estiver aberto ou não responder.
    public static int WidgetSpot(int index)
    {
        IntPtr h = FindWindow(null, WidgetForm.WindowTitle), result;
        if (h == IntPtr.Zero || SendMessageTimeout(h, SpotMessage, new IntPtr(index), IntPtr.Zero, 2, 1000, out result) == IntPtr.Zero) return -1;
        return result.ToInt32();
    }

    public static void NotifyWidget()
    {
        IntPtr h = FindWindow(null, WidgetForm.WindowTitle);
        if (h != IntPtr.Zero) PostMessage(h, ReloadMessage, IntPtr.Zero, IntPtr.Zero);
    }

    public static void MoveWidget(Point p)
    {
        IntPtr h = FindWindow(null, WidgetForm.WindowTitle);
        if (h != IntPtr.Zero) PostMessage(h, MoveMessage, new IntPtr(p.X), new IntPtr(p.Y));
    }

    // Onde o widget está agora; false se ele não estiver aberto.
    public static bool WidgetPlace(out Point p)
    {
        IntPtr h = FindWindow(null, WidgetForm.WindowTitle);
        Rect r = new Rect();
        bool open = h != IntPtr.Zero && GetWindowRect(h, out r);
        p = new Point(r.L, r.T);
        return open;
    }

    // Liga ou desliga a abertura junto com o Windows (só para o usuário atual).
    public static void SyncStartup(Settings s)
    {
        try
        {
            using (var run = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
            {
                string command = "\"" + Assembly.GetExecutingAssembly().Location + "\"";
                run.DeleteValue("DiskWidget", false); // nome do programa antes de virar Lume
                if (!s.StartWithWindows) run.DeleteValue("Lume", false);
                else if ((run.GetValue("Lume") as string) != command) run.SetValue("Lume", command);
            }
        }
        catch (UnauthorizedAccessException) { }
        catch (IOException) { }
    }

    // Uso normal: sem argumentos. --settings abre só a janela de configurações.
    // Prévia: --png arquivo.png [Nome=valor ...]   ou   --settings-png arquivo.png [largura] [light|dark] [pos|con|apa|ger|sob]
    [STAThread]
    static void Main(string[] args)
    {
        string mode = args.Length > 0 ? args[0] : "";
        if (mode.EndsWith("png") && (args.Length < 2 || !Directory.Exists(Path.GetDirectoryName(Path.GetFullPath(args[1]))))) { Environment.ExitCode = 2; return; }
        if (mode == "--cpu-sensor") { Environment.ExitCode = CpuSensor.Publish(); return; }
        if (mode == "--cpu-on") { Environment.ExitCode = CpuSensor.Install(); return; }
        if (mode == "--cpu-off") { Environment.ExitCode = CpuSensor.Uninstall(); return; }
        if (mode == "--uninstall") { Environment.ExitCode = RunUninstall(args); return; }
        var s = Settings.Load();
        if (mode == "--settings" || mode == "--settings-png") RunSettings(s, args.Length > 1 ? args : null);
        else RunWidget(s, mode == "--png" ? args : null);
    }

    // Os dois métodos ficam separados para o widget nunca carregar o WPF.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void RunWidget(Settings s, string[] preview)
    {
        SetProcessDPIAware();
        if (preview != null)
        {
            foreach (var a in preview.Skip(2)) s.Set(a);
            s.Clean();
            using (var f = new WidgetForm(s)) f.SavePng(preview[1]);
            return;
        }
        bool first;
        using (new Mutex(true, "Lume.SingleInstance", out first))
        {
            if (!first) { WidgetForm.OpenSettings(); return; } // atalho clicado com o widget já aberto
            SyncStartup(s);
            while (true)
            {
                using (var f = new WidgetForm(s))
                {
                    System.Windows.Forms.Application.Run(f);
                    if (f.ClosedByUser) return;
                }
                // O Explorer reiniciou e levou a janela junto: abre de novo.
                Thread.Sleep(3000);
                s = Settings.Load();
            }
        }
    }

    // Remove o Lume instalado. --quiet remove sem perguntar e guarda as preferências.
    // Prévia: --uninstall --png arquivo.png [light|dark] [fim|erro]
    [MethodImpl(MethodImplOptions.NoInlining)]
    static int RunUninstall(string[] args)
    {
        Func<bool> sensor = CpuSensor.Installed ? () => CpuSensor.Elevate(false) == CpuSensor.Ok : (Func<bool>)null;
        if (args.Length > 2 && args[1] == "--png")
        {
            new SetupWindow(true, sensor, args.Length > 3 && args[3] == "light").SavePng(args[2], args.Length > 4 ? args[4] : "");
            return 0;
        }
        // Fora da pasta de instalação (versão do zip) não há o que remover aqui.
        if (!string.Equals(Assembly.GetExecutingAssembly().Location, Setup.Exe, StringComparison.OrdinalIgnoreCase)) return 2;
        Directory.SetCurrentDirectory(Environment.SystemDirectory); // solta a pasta, para ela poder ser apagada
        if (args.Contains("--quiet"))
        {
            try { Setup.Uninstall(false); }
            catch (Exception) { return 1; }
        }
        else
        {
            var w = new SetupWindow(true, sensor);
            new System.Windows.Application().Run(w);
            if (!w.Removed) return 1;
        }
        Setup.EraseAfterExit();
        return 0;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void RunSettings(Settings s, string[] preview)
    {
        if (preview != null)
        {
            new SettingsWindow(s, preview.Length > 3 ? preview[3] : null, preview.Length > 4 ? preview[4] : null).SavePng(preview[1], preview.Length > 2 ? double.Parse(preview[2]) : 1240);
            return;
        }
        bool first;
        using (new Mutex(true, "Lume.Settings", out first))
        {
            if (first) new System.Windows.Application().Run(new SettingsWindow(s));
            else
            {
                // Já está aberta: traz para a frente, restaurando se estiver minimizada.
                IntPtr h = FindWindow(null, SettingsWindow.WindowTitle);
                if (h == IntPtr.Zero) return;
                if (IsIconic(h)) ShowWindow(h, 9);
                SetForegroundWindow(h);
            }
        }
    }
}
