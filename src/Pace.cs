using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;

// Ritmo do arraste. Um mouse de jogo avisa até 1000 vezes por segundo, muito mais do que o monitor mostra.
// Desenha um quadro por atualização da tela (dois a 60 Hz, para o mais novo chegar sempre fresco). A espera vem antes de ler o mouse, então não atrasa o widget.
static class Pace
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWaitableTimerExW(IntPtr security, string name, uint flags, uint access);
    [DllImport("kernel32.dll")] static extern bool SetWaitableTimer(IntPtr timer, ref long due, int period, IntPtr done, IntPtr state, bool resume);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("gdi32.dll")] static extern int GetDeviceCaps(IntPtr dc, int index);

    // 2 = alta precisão (Windows 10 1803 em diante). Sem ele, fica sem limite, como antes.
    static readonly IntPtr timer = CreateWaitableTimerExW(IntPtr.Zero, null, 2, 0x1F0003);
    static readonly double least = Least();
    static long last;

    static double Least()
    {
        int rate;
        using (var g = Graphics.FromHwnd(IntPtr.Zero))
        {
            IntPtr dc = g.GetHdc();
            rate = GetDeviceCaps(dc, 116); // VREFRESH
            g.ReleaseHdc(dc);
        }
        return Math.Min(8, 900.0 / Math.Max(60, Math.Min(500, rate))); // um pouco menos que uma atualização, para nunca perder uma
    }

    public static void Wait()
    {
        double left = least - (Stopwatch.GetTimestamp() - last) * 1000.0 / Stopwatch.Frequency;
        if (left > 0.3 && left <= least && timer != IntPtr.Zero)
        {
            long due = -(long)(left * 10000);
            if (SetWaitableTimer(timer, ref due, 0, IntPtr.Zero, IntPtr.Zero, false)) WaitForSingleObject(timer, 20);
        }
        last = Stopwatch.GetTimestamp();
    }
}
