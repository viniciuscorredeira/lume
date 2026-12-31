using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;
using Microsoft.Win32;

// Instala e remove o Lume só para a conta atual, sem pedir administrador.
// O instalador (setup\Installer.cs) leva o Lume dentro dele. Quem remove é o próprio Lume, aberto com --uninstall.
static class Setup
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int process);

    const string Name = "Lume";
    const string Site = "https://github.com/viniciuscorredeira/lume";
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + Name;
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static readonly string[] Titles = { "Ajustes do Lume", "Lume Widget" };
    static readonly string[] Payload = { "Lume.exe.config", "LICENSE.txt", "THIRD-PARTY.md", "Lume.exe" };

    public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", Name);
    public static readonly string Exe = Path.Combine(Folder, "Lume.exe");
    static readonly string Ini = Path.Combine(Folder, "settings.ini");
    static readonly string MenuLink = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name + ".lnk");
    static readonly string DesktopLink = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Name + ".lnk");

    public static Version Mine { get { return Assembly.GetExecutingAssembly().GetName().Version; } }

    // Versão instalada, ou null.
    public static Version Installed()
    {
        if (!File.Exists(Exe)) return null;
        Version v;
        return Version.TryParse(FileVersionInfo.GetVersionInfo(Exe).FileVersion, out v) ? v : new Version(0, 0, 0, 0);
    }

    public static bool OnDesktop { get { return File.Exists(DesktopLink); } }

    // O que a pessoa já tinha escolhido, para o instalador não mudar numa atualização.
    public static bool StartsWithWindows
    {
        get
        {
            string ini = File.Exists(Ini) ? Ini : PortableIni();
            try { return ini == null || !File.ReadAllLines(ini).Any(l => l.Trim().Equals("StartWithWindows=False", StringComparison.OrdinalIgnoreCase)); }
            catch (IOException) { return true; }
            catch (UnauthorizedAccessException) { return true; }
        }
    }

    public static void Install(bool startWithWindows, bool desktop)
    {
        string old = File.Exists(Ini) ? null : PortableIni(); // antes de fechar o Lume, que diz onde ele está
        CloseLume();
        Directory.CreateDirectory(Folder);
        if (old != null) File.Copy(old, Ini);
        foreach (var file in Payload) Extract(file);
        KeepStartup(startWithWindows);
        Link(MenuLink);
        if (desktop) Link(DesktopLink);
        else RemoveLink(DesktopLink);
        using (var key = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            key.SetValue("DisplayName", Name);
            key.SetValue("DisplayVersion", Mine.ToString(3));
            key.SetValue("Publisher", "viniciuscorredeira");
            key.SetValue("DisplayIcon", Exe);
            key.SetValue("InstallLocation", Folder);
            key.SetValue("UninstallString", "\"" + Exe + "\" --uninstall");
            key.SetValue("QuietUninstallString", "\"" + Exe + "\" --uninstall --quiet");
            key.SetValue("URLInfoAbout", Site);
            key.SetValue("EstimatedSize", (int)(Payload.Sum(f => new FileInfo(Path.Combine(Folder, f)).Length) / 1024), RegistryValueKind.DWord);
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
    }

    public static void Open(string arguments = "")
    {
        using (Process.Start(new ProcessStartInfo(Exe, arguments) { UseShellExecute = true, WorkingDirectory = Folder })) { }
    }

    // Só apaga o que o instalador criou. Outros arquivos que estejam na pasta ficam.
    public static void Uninstall(bool settings)
    {
        CloseLume();
        RemoveLink(MenuLink);
        RemoveLink(DesktopLink);
        using (var run = Registry.CurrentUser.OpenSubKey(RunKey, true))
            if (run != null && string.Equals(run.GetValue(Name) as string, "\"" + Exe + "\"", StringComparison.OrdinalIgnoreCase)) run.DeleteValue(Name, false);
        if (settings) File.Delete(Ini);
        foreach (var file in Payload) if (file != "Lume.exe") File.Delete(Path.Combine(Folder, file));
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
    }

    // Um programa não consegue se apagar enquanto está aberto: o Windows termina o serviço logo depois que ele fecha.
    public static void EraseAfterExit()
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            "/d /c for /l %i in (1,1,30) do if exist \"%LUME_DIR%\\Lume.exe\" (ping -n 2 127.0.0.1 >nul & del /q \"%LUME_DIR%\\Lume.exe\") else (rd \"%LUME_DIR%\" & exit)")
        { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory };
        start.EnvironmentVariables["LUME_DIR"] = Folder;
        using (Process.Start(start)) { }
    }

    static void Extract(string file)
    {
        string target = Path.Combine(Folder, file), temp = target + ".novo";
        using (var from = Assembly.GetExecutingAssembly().GetManifestResourceStream(file))
        using (var to = File.Create(temp)) from.CopyTo(to);
        // Troca de uma vez só. O antivírus pode segurar o arquivo por um instante.
        for (int i = 0; ; i++)
        {
            try
            {
                if (File.Exists(target)) File.Replace(temp, target, null);
                else File.Move(temp, target);
                return;
            }
            catch (IOException) { if (i == 20) throw; }
            catch (UnauthorizedAccessException) { if (i == 20) throw; }
            Thread.Sleep(150);
        }
    }

    // Preferências de quem usava o Lume do zip: onde ele está aberto ou de onde abre com o Windows.
    static string PortableIni()
    {
        var places = new List<string>();
        foreach (var title in Titles)
            using (var p = Owner(title)) if (p != null) places.Add(PathOf(p));
        using (var run = Registry.CurrentUser.OpenSubKey(RunKey)) if (run != null) places.Add((run.GetValue(Name) as string ?? "").Trim('"'));
        foreach (var exe in places)
        {
            if (string.IsNullOrEmpty(exe) || exe.IndexOfAny(Path.GetInvalidPathChars()) >= 0) continue;
            string ini = Path.Combine(Path.GetDirectoryName(exe) ?? "", "settings.ini");
            if (File.Exists(ini)) return ini;
        }
        return null;
    }

    static void KeepStartup(bool on)
    {
        var lines = File.Exists(Ini) ? File.ReadAllLines(Ini).Where(l => !l.TrimStart().StartsWith("StartWithWindows=", StringComparison.OrdinalIgnoreCase)).ToList() : new List<string>();
        lines.Add("StartWithWindows=" + on);
        File.WriteAllLines(Ini, lines);
    }

    static Process Owner(string title)
    {
        IntPtr h = FindWindow(null, title);
        int id;
        if (h == IntPtr.Zero || GetWindowThreadProcessId(h, out id) == 0 || id == Process.GetCurrentProcess().Id) return null;
        try { return Process.GetProcessById(id); }
        catch (ArgumentException) { return null; } // acabou de fechar
    }

    static string PathOf(Process p)
    {
        try { return p.MainModule.FileName; }
        catch (System.ComponentModel.Win32Exception) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    // Pede para fechar, e o Lume grava o que faltar. Só força se ele não responder.
    static void CloseLume()
    {
        foreach (var title in Titles)
            using (var p = Owner(title))
            {
                if (p == null) continue;
                // Uma janela qualquer pode ter o mesmo título, como uma pasta aberta: só fecha se for o Lume.
                if (!string.Equals(Path.GetFileName(PathOf(p) ?? ""), "Lume.exe", StringComparison.OrdinalIgnoreCase)) continue;
                PostMessage(FindWindow(null, title), 0x10, IntPtr.Zero, IntPtr.Zero);
                if (p.WaitForExit(5000)) continue;
                try { p.Kill(); p.WaitForExit(3000); }
                catch (InvalidOperationException) { } // fechou nesse meio-tempo
            }
    }

    // ---------- Atalhos ----------

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLink
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int length, IntPtr data, int flags);
        void GetIDList(out IntPtr list);
        void SetIDList(IntPtr list);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int length);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder folder, int length);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int length);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
        void GetHotkey(out short key);
        void SetHotkey(short key);
        void GetShowCmd(out int command);
        void SetShowCmd(int command);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int length, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string file, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string file, int reserved);
        void Resolve(IntPtr window, int flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    static void Link(string file)
    {
        var link = (IShellLink)new ShellLink();
        link.SetPath(Exe);
        link.SetWorkingDirectory(Folder);
        link.SetDescription("Widget de desempenho do PC");
        ((IPersistFile)link).Save(file, true);
        Marshal.ReleaseComObject(link);
    }

    // Um atalho que a pessoa fez para outro Lume não é nosso.
    static void RemoveLink(string file)
    {
        if (!File.Exists(file)) return;
        var link = (IShellLink)new ShellLink();
        var target = new StringBuilder(1024);
        ((IPersistFile)link).Load(file, 0);
        link.GetPath(target, target.Capacity, IntPtr.Zero, 0);
        Marshal.ReleaseComObject(link);
        if (string.Equals(target.ToString(), Exe, StringComparison.OrdinalIgnoreCase)) File.Delete(file);
    }
}
