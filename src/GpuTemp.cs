using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

// Temperatura da placa de vídeo, pela mesma consulta do Gerenciador de Tarefas. Não precisa de administrador nem de driver extra.
// Vale para qualquer marca; a placa que não informar a temperatura fica sem o número.
class GpuTemp : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] struct Adapter { public uint Handle, LuidLow; public int LuidHigh; public uint Sources; public int Present; }
    [StructLayout(LayoutKind.Sequential)] struct AdapterList { public uint Count; public IntPtr Items; }
    [StructLayout(LayoutKind.Sequential)] struct Query { public uint Handle; public int Type; public IntPtr Data; public uint Size; }
    [StructLayout(LayoutKind.Sequential)] struct PerfData { public uint Index; public ulong MemoryFrequency, MaxMemoryFrequency, MaxMemoryFrequencyOC, MemoryBandwidth, PcieBandwidth; public uint FanRpm, Power, Temperature; public byte PowerOverride; }
    [DllImport("gdi32.dll")] static extern int D3DKMTEnumAdapters2(ref AdapterList list);
    [DllImport("gdi32.dll")] static extern int D3DKMTQueryAdapterInfo(ref Query query);
    [DllImport("gdi32.dll")] static extern int D3DKMTCloseAdapter(ref uint handle);

    readonly List<uint> adapters = new List<uint>(); // só as placas que informam a temperatura
    int retryAt = Environment.TickCount;
    bool missing; // Windows sem essa consulta

    // Em graus Celsius; 0 se nenhuma placa informar. Com mais de uma, vale a mais quente.
    public double Read()
    {
        if (adapters.Count == 0)
        {
            if (missing || Environment.TickCount - retryAt < 0) return 0;
            retryAt = Environment.TickCount + 30000;
            try { Open(); }
            catch (EntryPointNotFoundException) { missing = true; }
        }
        double max = 0;
        foreach (uint a in adapters) max = Math.Max(max, Ask(a));
        if (max == 0) Dispose(); // o driver reiniciou ou a placa saiu: abre de novo depois
        return max;
    }

    void Open()
    {
        var list = new AdapterList();
        int size = Marshal.SizeOf(typeof(Adapter));
        if (D3DKMTEnumAdapters2(ref list) != 0 || list.Count == 0) return;
        list.Items = Marshal.AllocHGlobal(size * (int)list.Count);
        try
        {
            if (D3DKMTEnumAdapters2(ref list) != 0) return;
            for (int i = 0; i < list.Count; i++)
            {
                uint h = ((Adapter)Marshal.PtrToStructure(new IntPtr(list.Items.ToInt64() + i * size), typeof(Adapter))).Handle;
                if (Ask(h) > 0) adapters.Add(h);
                else D3DKMTCloseAdapter(ref h);
            }
        }
        finally { Marshal.FreeHGlobal(list.Items); }
    }

    static unsafe double Ask(uint adapter)
    {
        var data = new PerfData();
        var q = new Query { Handle = adapter, Type = 62, Data = new IntPtr(&data), Size = (uint)sizeof(PerfData) }; // 62 = KMTQAITYPE_ADAPTERPERFDATA
        double c = D3DKMTQueryAdapterInfo(ref q) == 0 ? data.Temperature / 10.0 : 0; // vem em décimos de grau
        return c < 150 ? c : 0;
    }

    public void Dispose()
    {
        foreach (uint a in adapters) { uint h = a; D3DKMTCloseAdapter(ref h); }
        adapters.Clear();
    }
}
