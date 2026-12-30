using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

class Metric
{
    public string Key, Name, Value, Detail;
    public double Fraction = -1; // de 0 a 1; negativo = sem barra
}

// Lê os números do sistema. Só consulta o que o usuário escolheu mostrar.
class Metrics : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    class MemoryStatus
    {
        public uint Length = 64, Load;
        public ulong Total, Avail, TotalPage, AvailPage, TotalVirtual, AvailVirtual, Extended;
    }
    [StructLayout(LayoutKind.Sequential)] struct PdhValue { public uint Status; public double Number; }
    [StructLayout(LayoutKind.Sequential)] struct PdhItem { public IntPtr Name; public PdhValue Value; }

    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx([In, Out] MemoryStatus m);
    [DllImport("kernel32.dll")] static extern ulong GetTickCount64();
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQueryW(string source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr query);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint size, out uint count, IntPtr buffer);

    static readonly CultureInfo Br = new CultureInfo("pt-BR");
    const double GB = 1024.0 * 1024 * 1024;

    long idle0, kernel0, user0, net0Down, net0Up;
    ulong cpuTime, gpuTime;
    double cpu;
    Metric net;
    DateTime netTime;
    List<NetworkInterface> cards;  // placas com gateway
    string cardIds;
    int cardsAt;
    volatile bool cardsChanged;
    readonly GpuTemp gpuTemp = new GpuTemp();
    IntPtr gpuQuery, gpuEngines, gpuMemory;
    readonly double vramTotal = VramTotal();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool GetComputerNameExW(int kind, StringBuilder name, ref int size);

    // Nome do PC como aparece nas Configurações do Windows (Environment.MachineName corta em 15 letras).
    public static readonly string PcName = ReadPcName();

    static string ReadPcName()
    {
        var name = new StringBuilder(256);
        int size = name.Capacity;
        return GetComputerNameExW(5, name, ref size) && name.Length > 0 ? name.ToString() : Environment.MachineName;
    }

    public Metrics()
    {
        GetSystemTimes(out idle0, out kernel0, out user0);
        cpuTime = gpuTime = GetTickCount64();
        if (PdhOpenQueryW(null, IntPtr.Zero, out gpuQuery) == 0)
        {
            PdhAddEnglishCounterW(gpuQuery, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out gpuEngines);
            PdhAddEnglishCounterW(gpuQuery, @"\GPU Adapter Memory(*)\Dedicated Usage", IntPtr.Zero, out gpuMemory);
            PdhCollectQueryData(gpuQuery);
        }
    }

    public void Dispose()
    {
        if (gpuQuery != IntPtr.Zero) PdhCloseQuery(gpuQuery);
        gpuQuery = IntPtr.Zero;
        gpuTemp.Dispose();
        if (cards != null) NetworkChange.NetworkAddressChanged -= CardsChanged;
    }

    public List<Metric> Read(Settings s)
    {
        var list = new List<Metric>();
        Load(list, s.ShowCpu, "cpu", "CPU", Cpu, s.ShowCpuTemp ? CpuTemp.Read() : 0);
        if ((s.ShowGpu || s.ShowVram) && Due(ref gpuTime)) PdhCollectQueryData(gpuQuery);
        Load(list, s.ShowGpu, "gpu", "GPU", Gpu, s.ShowGpuTemp ? gpuTemp.Read() : 0);
        if (s.ShowVram) list.Add(Vram());
        if (s.ShowRam) list.Add(Ram());
        if (s.ShowDisks) Disks(list);
        if (s.ShowNet) list.Add(Net());
        if (s.ShowUptime)
        {
            var t = TimeSpan.FromMilliseconds(GetTickCount64());
            list.Add(new Metric { Key = "up", Name = "Tempo ligado", Value = (t.Days > 0 ? t.Days + " d " : "") + t.Hours + " h " + t.Minutes + " min" });
        }
        return list;
    }

    // Uso de CPU, GPU e rede é uma média desde a leitura anterior. Depois de uma pausa, começa a contar de novo.
    public void Restart(Settings s)
    {
        cpuTime = gpuTime = 0;
        netTime = DateTime.MinValue;
        Read(s);
    }

    // Uso e temperatura na mesma linha. Sem leitura de temperatura, ela não aparece.
    static void Load(List<Metric> list, bool use, string key, string name, Func<double> read, double heat)
    {
        string degrees = heat > 0 ? heat.ToString("0", Br) + " °C" : null;
        if (use)
        {
            var m = Percent(key, name, read(), null);
            if (degrees != null) m.Value = degrees + "  ·  " + m.Value;
            list.Add(m);
        }
        else if (degrees != null) list.Add(new Metric { Key = key + "temp", Name = name, Value = degrees });
    }

    static Metric Percent(string key, string name, double f, string detail)
    {
        f = Math.Max(0, Math.Min(1, f));
        return new Metric { Key = key, Name = name, Fraction = f, Value = (f * 100).ToString("0", Br) + "%", Detail = detail };
    }

    // Uso é uma média entre duas leituras: com menos de meio segundo entre elas, o número sai sem sentido.
    static bool Due(ref ulong last)
    {
        ulong now = GetTickCount64();
        if (now - last < 500) return false;
        last = now;
        return true;
    }

    double Cpu()
    {
        if (!Due(ref cpuTime)) return cpu;
        long i, k, u;
        GetSystemTimes(out i, out k, out u);
        double total = (k - kernel0) + (u - user0), busy = total - (i - idle0); // o tempo de kernel já inclui o ocioso
        idle0 = i; kernel0 = k; user0 = u;
        return cpu = total > 0 ? busy / total : 0;
    }

    static Metric Ram()
    {
        var m = new MemoryStatus();
        GlobalMemoryStatusEx(m);
        double used = m.Total - m.Avail;
        return Percent("ram", "RAM", used / m.Total, (used / GB).ToString("0.0", Br) + " de " + (m.Total / GB).ToString("0", Br) + " GB em uso");
    }

    // Como no Gerenciador de Tarefas: soma os processos por motor da GPU e usa o motor mais ocupado.
    double Gpu()
    {
        var engines = new Dictionary<string, double>();
        foreach (var kv in Array(gpuEngines))
        {
            int i = kv.Key.IndexOf("luid", StringComparison.Ordinal);
            string engine = i >= 0 ? kv.Key.Substring(i) : kv.Key;
            double v;
            engines.TryGetValue(engine, out v);
            engines[engine] = v + kv.Value;
        }
        return engines.Count == 0 ? 0 : engines.Values.Max() / 100;
    }

    Metric Vram()
    {
        double used = Array(gpuMemory).Sum(x => x.Value);
        if (vramTotal <= 0) return new Metric { Key = "vram", Name = "VRAM", Value = (used / GB).ToString("0.0", Br) + " GB" };
        return Percent("vram", "VRAM", used / vramTotal, (used / GB).ToString("0.0", Br) + " de " + (vramTotal / GB).ToString("0", Br) + " GB em uso");
    }

    static double VramTotal()
    {
        double max = 0;
        try
        {
            using (var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                foreach (var n in cls.GetSubKeyNames().Where(x => x.Length == 4))
                    using (var k = cls.OpenSubKey(n))
                    {
                        object v = k.GetValue("HardwareInformation.qwMemorySize");
                        if (v is long) max = Math.Max(max, (long)v);
                    }
        }
        catch (Exception) { } // sem o total, a VRAM aparece sem barra
        return max;
    }

    static List<KeyValuePair<string, double>> Array(IntPtr counter)
    {
        var result = new List<KeyValuePair<string, double>>();
        if (counter == IntPtr.Zero) return result;
        uint size = 0, count;
        PdhGetFormattedCounterArrayW(counter, 0x200, ref size, out count, IntPtr.Zero);
        if (size == 0) return result;
        size += 4096; // folga para processos que surgirem entre as duas chamadas
        IntPtr buf = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArrayW(counter, 0x200, ref size, out count, buf) != 0) return result;
            int step = Marshal.SizeOf(typeof(PdhItem));
            for (int i = 0; i < count; i++)
            {
                var it = (PdhItem)Marshal.PtrToStructure(new IntPtr(buf.ToInt64() + i * step), typeof(PdhItem));
                if (it.Value.Status <= 1) result.Add(new KeyValuePair<string, double>(Marshal.PtrToStringUni(it.Name), it.Value.Number));
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
        return result;
    }

    static string Bytes(double b)
    {
        double gb = b / GB;
        return gb >= 1000 ? (gb / 1024).ToString("0.0", Br) + " TB" : gb.ToString("0", Br) + " GB";
    }

    static void Disks(List<Metric> list)
    {
        foreach (var d in DriveInfo.GetDrives())
        {
            if (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable) continue;
            try
            {
                if (!d.IsReady || d.TotalSize <= 0) continue;
                string letter = d.Name.TrimEnd('\\', ':'), name = string.IsNullOrEmpty(d.VolumeLabel) ? "Disco " + letter : d.VolumeLabel + " (" + letter + ")";
                list.Add(Percent("disk" + d.Name, name, 1 - (double)d.TotalFreeSpace / d.TotalSize,
                    Bytes(d.TotalFreeSpace) + " livres de " + Bytes(d.TotalSize)));
            }
            catch (IOException) { }                  // disco removido durante a leitura
            catch (UnauthorizedAccessException) { }  // disco bloqueado
        }
    }

    void CardsChanged(object o, EventArgs e) { cardsChanged = true; }

    // Só placas com gateway: evita contar duas vezes o tráfego de adaptadores virtuais.
    // Montar a lista é caro, então ela é refeita quando o Windows avisa de uma mudança e, por garantia, a cada minuto.
    void FindCards()
    {
        if (cards == null) NetworkChange.NetworkAddressChanged += CardsChanged;
        else if (!cardsChanged && Environment.TickCount - cardsAt < 60000) return;
        cardsChanged = false; // antes de ler: um aviso no meio da leitura vale para a próxima
        cardsAt = Environment.TickCount;
        cards = cards ?? new List<NetworkInterface>();
        cards.Clear();
        string ids = "";
        foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            if (n.GetIPProperties().GatewayAddresses.Count == 0) continue;
            cards.Add(n);
            ids += n.Id;
        }
        if (ids != cardIds) netTime = DateTime.MinValue; // outras placas, outros totais: começa a contar de novo
        cardIds = ids;
    }

    Metric Net()
    {
        if (net != null && (DateTime.UtcNow - netTime).TotalSeconds < 0.5 && netTime <= DateTime.UtcNow) return net;
        long down = 0, up = 0;
        try
        {
            FindCards();
            foreach (var n in cards)
            {
                var st = n.GetIPStatistics(); // consulta o Windows de novo a cada chamada
                down += st.BytesReceived;
                up += st.BytesSent;
            }
        }
        catch (NetworkInformationException) // uma placa saiu no meio da leitura
        {
            cardsChanged = true;
            cardIds = null;
            netTime = DateTime.MinValue;
        }
        double sec = (DateTime.UtcNow - netTime).TotalSeconds;
        bool valid = netTime != DateTime.MinValue && sec > 0 && down >= net0Down && up >= net0Up;
        var m = new Metric { Key = "net", Name = "Rede", Value = valid ? Speed((down - net0Down) / sec, (up - net0Up) / sec) : "..." };
        net0Down = down; net0Up = up; netTime = DateTime.UtcNow;
        return net = m;
    }

    // Em megabits por segundo, a unidade dos planos de internet (1 byte = 8 bits).
    static string Speed(double down, double up) { return "↓ " + Megabits(down) + "  ↑ " + Megabits(up) + " Mbps"; }

    static string Megabits(double bytes)
    {
        double mb = bytes * 8 / 1e6;
        return mb.ToString(mb < 9.95 ? "0.#" : "0", Br);
    }
}
