using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

// Diz se alguém consegue ver o widget: PC bloqueado, tela desligada ou um programa por cima.
class Sight : IDisposable
{
    public enum State { Seen, Covered, Off }

    delegate bool Each(IntPtr h, IntPtr p);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [DllImport("user32.dll")] static extern bool EnumWindows(Each each, IntPtr p);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern int GetWindowRgnBox(IntPtr h, out RECT r);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32.dll")] static extern bool GetLayeredWindowAttributes(IntPtr h, out int key, out byte alpha, out int flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder name, int size);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int what, out int value, int size);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int what, out RECT value, int size);
    [DllImport("wtsapi32.dll")] static extern bool WTSRegisterSessionNotification(IntPtr h, int flags);
    [DllImport("wtsapi32.dll")] static extern bool WTSUnRegisterSessionNotification(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr RegisterPowerSettingNotification(IntPtr h, ref Guid setting, int flags);
    [DllImport("user32.dll")] static extern bool UnregisterPowerSettingNotification(IntPtr h);

    readonly IntPtr window, power;
    readonly Each each;
    readonly StringBuilder name = new StringBuilder(64);
    readonly List<Rectangle> left = new List<Rectangle>(); // partes do widget que ainda não foram encontradas cobertas
    // Janelas que cobriam o widget na última procura completa, e onde elas e o widget estavam.
    readonly List<KeyValuePair<IntPtr, Rectangle>> covers = new List<KeyValuePair<IntPtr, Rectangle>>();
    readonly List<Rectangle> hidden = new List<Rectangle>();
    int searched;
    bool locked, away, dark;

    public Sight(IntPtr window)
    {
        this.window = window;
        each = Check;
        WTSRegisterSessionNotification(window, 0);
        var display = new Guid("6FE69556-704A-47A0-8F24-C28D936FDA47"); // GUID_CONSOLE_DISPLAY_STATE
        power = RegisterPowerSettingNotification(window, ref display, 0);
    }

    public void Dispose()
    {
        WTSUnRegisterSessionNotification(window);
        if (power != IntPtr.Zero) UnregisterPowerSettingNotification(power);
    }

    public bool Off { get { return locked || away || dark; } }

    // Devolve true se o aviso do Windows pode ter mudado a resposta.
    public bool Hear(Message m)
    {
        if (m.Msg != 0x2B1 && m.Msg != 0x218) return false;
        int what = (int)m.WParam.ToInt64();
        if (m.Msg == 0x2B1) // WM_WTSSESSION_CHANGE
        {
            if (what == 7) locked = true;
            else if (what == 8) locked = away = false;
            else if (what == 2 || what == 4) away = true;
            else if (what == 1 || what == 3) away = false;
            else return false;
            return true;
        }
        // WM_POWERBROADCAST
        if (what != 0x8013 || m.LParam == IntPtr.Zero) return what == 7 || what == 0x12; // o PC voltou da suspensão
        bool was = dark;
        dark = Marshal.ReadInt32(m.LParam, 20) == 0; // 0 = desligada
        return dark != was;
    }

    // Alguém mexeu no widget ou no ícone: o PC está em uso, mesmo que um aviso tenha se perdido.
    public void Touch() { locked = away = dark = false; }

    // "parts" são as áreas do widget e das cópias. Só está coberto se todas estiverem, cada uma por uma janela só.
    public State Look(IEnumerable<Rectangle> parts)
    {
        if (Off) return State.Off;
        left.Clear();
        left.AddRange(parts);
        if (Same()) return State.Covered;
        hidden.Clear();
        covers.Clear();
        // Caminho curto: no meio do widget quem aparece é ele mesmo.
        foreach (var part in left)
        {
            IntPtr h = WindowFromPoint(new Point(part.X + part.Width / 2, part.Y + part.Height / 2));
            if (h == window || Control.FromHandle(h) is LayeredForm) return State.Seen;
        }
        hidden.AddRange(left);
        EnumWindows(each, IntPtr.Zero);
        if (left.Count > 0) hidden.Clear();
        searched = Environment.TickCount;
        return left.Count == 0 ? State.Covered : State.Seen;
    }

    // As mesmas janelas continuam por cima, sem precisar procurar em todas. A cada 5 s procura de novo, por garantia.
    bool Same()
    {
        if (hidden.Count == 0 || hidden.Count != left.Count || Environment.TickCount - searched > 5000) return false;
        for (int i = 0; i < left.Count; i++) if (left[i] != hidden[i]) return false;
        foreach (var c in covers)
        {
            RECT r;
            if (!IsWindowVisible(c.Key) || IsIconic(c.Key) || !GetWindowRect(c.Key, out r)) return false;
            if (Rectangle.FromLTRB(r.L, r.T, r.R, r.B) != c.Value || !Solid(c.Key, c.Value)) return false;
        }
        return true;
    }

    // As janelas vêm da mais alta para a mais baixa. Devolve false para parar.
    bool Check(IntPtr h, IntPtr p)
    {
        if (h == window) return false;
        RECT r;
        if (!IsWindowVisible(h) || IsIconic(h) || !GetWindowRect(h, out r)) return true;
        var area = Rectangle.FromLTRB(r.L, r.T, r.R, r.B);
        if (!Covers(area) || !Solid(h, area)) return true;
        name.Length = 0;
        GetClassName(h, name, name.Capacity);
        string kind = name.ToString();
        if (kind == "Progman" || kind == "WorkerW") return false; // daqui para baixo é a área de trabalho
        if (kind == "CASCADIA_HOSTING_WINDOW_CLASS") return true; // o Terminal pode ser translúcido e não avisa
        var outer = area;
        if (DwmGetWindowAttribute(h, 9, out r, 16) == 0) area = Rectangle.FromLTRB(r.L, r.T, r.R, r.B); // sem a borda invisível
        int before = left.Count;
        for (int i = left.Count - 1; i >= 0; i--) if (area.Contains(left[i])) left.RemoveAt(i);
        if (left.Count < before) covers.Add(new KeyValuePair<IntPtr, Rectangle>(h, outer));
        return left.Count > 0;
    }

    bool Covers(Rectangle area)
    {
        foreach (var part in left) if (area.Contains(part)) return true;
        return false;
    }

    // Janela que pode deixar ver o que está atrás não conta.
    static bool Solid(IntPtr h, Rectangle area)
    {
        int v, style = GetWindowLong(h, -20);
        if ((style & 0x20) != 0) return false; // deixa os cliques passarem
        if ((style & 0x80000) != 0)
        {
            int key, flags;
            byte alpha;
            if (!GetLayeredWindowAttributes(h, out key, out alpha, out flags) || flags != 2 || alpha != 255) return false;
        }
        if (DwmGetWindowAttribute(h, 14, out v, 4) == 0 && v != 0) return false; // escondida ou em outra área de trabalho
        if (DwmGetWindowAttribute(h, 38, out v, 4) == 0 && v == 3) return false; // acrílico
        RECT r;
        int shape = GetWindowRgnBox(h, out r);
        return shape == 0 || shape == 2 && r.L <= 0 && r.T <= 0 && r.R >= area.Width && r.B >= area.Height;
    }
}
