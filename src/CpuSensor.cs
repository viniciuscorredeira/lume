using System;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

// Leitura da temperatura do processador, pelo driver aberto PawnIO. É opcional e desligada de fábrica.
// O Windows só libera o driver para administradores. Por isso a leitura fica num processo à parte, que uma tarefa
// do Windows abre ao ligar o PC, e o widget continua sendo um programa comum.
// A cópia que roda com permissão alta fica em Arquivos de Programas, onde outros programas não conseguem trocá-la.
static class CpuSensor
{
    const string Task = "Lume - temperatura da CPU";
    const string DriverUrl = "https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe";
    const string DriverHash = "1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032";
    public const int Ok = 0, Failed = 1, NoAdmin = 2, NoDriver = 3, NeedsRestart = 4, Canceled = 5;

    static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Lume");
    static readonly string Exe = Path.Combine(Folder, "LumeSensor.exe");

    public static bool Installed { get { return File.Exists(Exe); } }

    // Leitor e driver já estão no PC: ligar e desligar a temperatura não precisa de mais nada.
    public static bool Ready { get { return Installed && DriverInstalled(); } }

    // ---------- Chamado pelos ajustes ----------

    // Abre o Lume como administrador para instalar ou remover o leitor. Demora: chame fora da tela.
    public static int Elevate(bool on)
    {
        try
        {
            var start = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, on ? "--cpu-on" : "--cpu-off") { Verb = "runas", UseShellExecute = true };
            using (var p = Process.Start(start)) { p.WaitForExit(); return p.ExitCode; }
        }
        catch (System.ComponentModel.Win32Exception) { return Canceled; } // a pessoa disse não ao Windows
    }

    // ---------- Como administrador ----------

    public static int Install()
    {
        if (!Admin()) return NoAdmin;
        try
        {
            Stop();
            Directory.CreateDirectory(Folder);
            bool restart = false;
            if (!DriverInstalled())
            {
                int code = InstallDriver();
                restart = code == 3010;
                if (code != 0 && !restart) return NoDriver;
            }
            string me = Assembly.GetExecutingAssembly().Location;
            File.Copy(me, Exe, true);
            if (File.Exists(me + ".config")) File.Copy(me + ".config", Exe + ".config", true);
            string xml = Path.Combine(Folder, "tarefa.xml");
            File.WriteAllText(xml, TaskXml(), Encoding.Unicode);
            int made = Run("schtasks.exe", "/create /f /tn \"" + Task + "\" /xml \"" + xml + "\"");
            File.Delete(xml);
            if (made != 0) return Failed;
            if (restart) return NeedsRestart;
            return Run("schtasks.exe", "/run /tn \"" + Task + "\"") == 0 ? Ok : Failed;
        }
        catch (WebException) { return NoDriver; }
        catch (Exception) { return Failed; }
    }

    // Tira a tarefa e o sensor. O PawnIO fica, porque outros programas podem estar usando.
    public static int Uninstall()
    {
        if (!Admin()) return NoAdmin;
        try
        {
            Stop();
            Run("schtasks.exe", "/delete /f /tn \"" + Task + "\"");
            foreach (var f in new[] { Exe, Exe + ".config" }) if (File.Exists(f)) File.Delete(f);
            if (Directory.Exists(Folder) && Directory.GetFileSystemEntries(Folder).Length == 0) Directory.Delete(Folder);
            return Ok;
        }
        catch (Exception) { return Failed; }
    }

    static bool Admin()
    {
        using (var id = WindowsIdentity.GetCurrent()) return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    static void Stop()
    {
        if (!Installed) return;
        Run("schtasks.exe", "/end /tn \"" + Task + "\"");
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Exe)))
            using (p)
            {
                try { p.Kill(); } catch (InvalidOperationException) { } // já tinha fechado
                p.WaitForExit(5000);
            }
    }

    public static bool DriverInstalled()
    {
        using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
        using (var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO")) return key != null;
    }

    // Baixa o instalador oficial, sempre a mesma versão, e só abre se o arquivo for exatamente o esperado.
    static int InstallDriver()
    {
        string file = Path.Combine(Folder, "PawnIO_setup.exe");
        try
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2
            using (var web = new WebClient())
            {
                byte[] bytes = web.DownloadData(DriverUrl);
                using (var sha = SHA256.Create())
                    if (BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "") != DriverHash) return -1;
                File.WriteAllBytes(file, bytes);
            }
            return Run(file, "-install -silent");
        }
        finally { if (File.Exists(file)) File.Delete(file); }
    }

    static int Run(string file, string args)
    {
        string path = Path.IsPathRooted(file) ? file : Path.Combine(Environment.SystemDirectory, file);
        using (var p = Process.Start(new ProcessStartInfo(path, args) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory }))
        {
            p.WaitForExit();
            return p.ExitCode;
        }
    }

    // Abre ao ligar o PC, antes mesmo de entrar na conta, sem limite de tempo e também na bateria.
    static string TaskXml()
    {
        return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\n<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">" +
            "<RegistrationInfo><Description>Lê a temperatura do processador para o Lume. Para tirar, use Remover em Ajustes do Lume, na página Geral.</Description></RegistrationInfo>" +
            "<Triggers><BootTrigger><Enabled>true</Enabled></BootTrigger></Triggers>" +
            "<Principals><Principal id=\"Author\"><UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel></Principal></Principals>" +
            "<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>" +
            "<ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Priority>7</Priority><RestartOnFailure><Interval>PT1M</Interval><Count>3</Count></RestartOnFailure></Settings>" +
            "<Actions Context=\"Author\"><Exec><Command>" + System.Security.SecurityElement.Escape(Exe) + "</Command><Arguments>--cpu-sensor</Arguments></Exec></Actions></Task>";
    }

    // ---------- O sensor ----------

    public static int Publish()
    {
        var access = new MemoryMappedFileSecurity(); // qualquer conta do PC lê; só o sistema e administradores escrevem
        access.AddAccessRule(new AccessRule<MemoryMappedFileRights>(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), MemoryMappedFileRights.FullControl, AccessControlType.Allow));
        access.AddAccessRule(new AccessRule<MemoryMappedFileRights>(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), MemoryMappedFileRights.FullControl, AccessControlType.Allow));
        access.AddAccessRule(new AccessRule<MemoryMappedFileRights>(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null), MemoryMappedFileRights.Read, AccessControlType.Allow));
        try
        {
            using (var map = MemoryMappedFile.CreateNew(CpuTemp.Channel, CpuTemp.Length, MemoryMappedFileAccess.ReadWrite, MemoryMappedFileOptions.None, access, HandleInheritability.None))
            using (var view = map.CreateViewAccessor())
            using (var ask = Asking())
            using (var chip = new Chip())
            {
                var idle = Stopwatch.StartNew();
                while (true)
                {
                    // Ninguém pediu a temperatura no último minuto (opção desligada ou Lume fechado): dorme até alguém pedir.
                    if (ask.WaitOne(0)) idle.Restart();
                    else if (idle.ElapsedMilliseconds > 60000) { ask.WaitOne(); idle.Restart(); }
                    double c = chip.Read();
                    view.Write(0, c);
                    view.Write(8, DateTime.UtcNow.Ticks);
                    Thread.Sleep(c > 0 ? 2000 : 10000); // sem leitura, tenta de novo com calma
                }
            }
        }
        catch (IOException) { return Failed; } // já há um sensor aberto
        catch (UnauthorizedAccessException) { return NoAdmin; }
    }

    // Qualquer conta do PC pode pedir a leitura, e só isso.
    static EventWaitHandle Asking()
    {
        var access = new EventWaitHandleSecurity();
        access.AddAccessRule(new EventWaitHandleAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), EventWaitHandleRights.FullControl, AccessControlType.Allow));
        access.AddAccessRule(new EventWaitHandleAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), EventWaitHandleRights.FullControl, AccessControlType.Allow));
        access.AddAccessRule(new EventWaitHandleAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null), EventWaitHandleRights.Modify, AccessControlType.Allow));
        bool made;
        return new EventWaitHandle(false, EventResetMode.AutoReset, CpuTemp.Asking, out made, access);
    }

    // Conversa com o PawnIO. O módulo oficial e assinado de cada marca só dá acesso aos registros da lista dele.
    class Chip : IDisposable
    {
        const uint Load = 41394u << 16 | 0x821 << 2, Execute = 41394u << 16 | 0x841 << 2;
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte[] input, int inputSize, byte[] output, int outputSize, out int read, IntPtr overlapped);

        readonly string name;
        readonly bool amd, intel;
        readonly Mutex bus = Bus();
        SafeFileHandle driver;

        public Chip()
        {
            using (var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
            {
                string vendor = k.GetValue("VendorIdentifier") as string;
                name = k.GetValue("ProcessorNameString") as string ?? "";
                amd = vendor == "AuthenticAMD";
                intel = vendor == "GenuineIntel";
            }
        }

        public double Read()
        {
            if (!amd && !intel || driver == null && !Open()) return 0;
            ulong a, b;
            if (amd)
            {
                // Outros programas de sensores usam o mesmo caminho: um por vez.
                bool mine;
                try { mine = bus.WaitOne(500); }
                catch (AbandonedMutexException) { mine = true; }
                if (!mine) return 0;
                bool ok;
                try { ok = Ask("ioctl_read_smn", 0x59800, out a); }
                finally { bus.ReleaseMutex(); }
                return ok ? Amd((uint)a, name) : Lost();
            }
            return Ask("ioctl_read_msr", 0x1A2, out a) && Ask("ioctl_read_msr", 0x1B1, out b) ? Intel(a, b) : Lost();
        }

        double Lost() { Dispose(); return 0; } // o driver foi atualizado ou removido: abre de novo na próxima

        bool Open()
        {
            byte[] module;
            using (var r = Assembly.GetExecutingAssembly().GetManifestResourceStream(amd ? "AMDFamily17.bin" : "IntelMSR.bin"))
            using (var m = new MemoryStream())
            {
                if (r == null) return false;
                r.CopyTo(m);
                module = m.ToArray();
            }
            driver = CreateFileW(@"\\?\GLOBALROOT\Device\PawnIO", 0xC0000000, 3, IntPtr.Zero, 3, 0x80, IntPtr.Zero);
            int read;
            if (!driver.IsInvalid && DeviceIoControl(driver, Load, module, module.Length, null, 0, out read, IntPtr.Zero)) return true;
            Dispose();
            return false;
        }

        bool Ask(string function, long register, out ulong value)
        {
            var input = new byte[40]; // 32 letras do nome e o registro
            Encoding.ASCII.GetBytes(function, 0, function.Length, input, 0);
            BitConverter.GetBytes(register).CopyTo(input, 32);
            var output = new byte[8];
            int read;
            bool ok = DeviceIoControl(driver, Execute, input, input.Length, output, output.Length, out read, IntPtr.Zero) && read == 8;
            value = BitConverter.ToUInt64(output, 0);
            return ok;
        }

        public void Dispose()
        {
            if (driver != null) driver.Dispose();
            driver = null;
        }

        static Mutex Bus()
        {
            var all = new MutexSecurity();
            all.AddAccessRule(new MutexAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null), MutexRights.FullControl, AccessControlType.Allow));
            bool made;
            try { return new Mutex(false, "Global\\Access_PCI", out made, all); }
            catch (UnauthorizedAccessException) { return Mutex.OpenExisting("Global\\Access_PCI", MutexRights.Synchronize | MutexRights.Modify); }
        }
    }

    // Ryzen: bits 21 a 31, em oitavos de grau. Alguns modelos somam um valor fixo, que é descontado (mesma tabela do Linux, k10temp).
    static double Amd(uint raw, string name)
    {
        if (raw >> 21 == 0) return 0;
        double c = (raw >> 21) * 0.125;
        if ((raw & 1u << 19) != 0 || (raw >> 16 & 3) == 3) c -= 49;
        if (name.Contains("1600X") || name.Contains("1700X") || name.Contains("1800X")) c -= 20;
        else if (name.Contains("Threadripper 19") || name.Contains("Threadripper 29")) c -= 27;
        else if (name.Contains("2700X")) c -= 10;
        return c;
    }

    // Intel: o processador informa quantos graus faltam para o limite dele.
    static double Intel(ulong target, ulong status)
    {
        double limit = target >> 16 & 0xFF;
        return limit > 0 ? limit - (status >> 16 & 0x7F) : 0;
    }
}
