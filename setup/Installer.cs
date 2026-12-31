using System;
using System.Linq;
using System.Threading;
using System.Windows;

// Instalador do Lume: um arquivo só, com o programa dentro.
static class Installer
{
    // Uso normal: sem argumentos. --quiet instala sem janela. Prévia: --png arquivo.png [light|dark] [fim|erro]
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length > 1 && args[0] == "--png")
        {
            new SetupWindow(false, null, args.Length > 2 && args[2] == "light").SavePng(args[1], args.Length > 3 ? args[3] : "");
            return 0;
        }
        bool first;
        using (new Mutex(true, "Lume.Setup", out first))
        {
            if (!first) return 1; // já há um instalador aberto
            if (args.Contains("--quiet"))
            {
                try { Setup.Install(Setup.StartsWithWindows, Setup.OnDesktop); Setup.Open(); return 0; }
                catch (Exception) { return 1; }
            }
            new Application().Run(new SetupWindow(false));
            return 0;
        }
    }
}
