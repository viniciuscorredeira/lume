using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

// Lugares prontos na tela. O lugar escolhido fica valendo: se o widget ou a tela mudar de tamanho, ele volta para lá.
// Arrastar o widget solta. No "full" o widget cresce até caber na tela.
static class Spots
{
    const int Margin = 24;

    // A ordem é o número usado na mensagem entre a janela de ajustes e o widget; 0 = lugar livre.
    public static readonly string[] Names = { "", "top-left", "top", "top-right", "left", "center", "right", "bottom-left", "bottom", "bottom-right", "full" };
    public static readonly string[] Labels = { "Livre", "Cima à esquerda", "Cima", "Cima à direita", "Esquerda", "Centro", "Direita", "Baixo à esquerda", "Baixo", "Baixo à direita", "Tela cheia" };

    public static int Index(string spot) { return Math.Max(0, Array.IndexOf(Names, spot)); }

    // Coluna e linha do lugar: 0, 1 ou 2.
    public static Point Cell(int index) { return index < 1 || index > 9 ? new Point(1, 1) : new Point((index - 1) % 3, (index - 1) / 3); }

    // Canto do widget no lugar pedido, dentro da área livre da tela (sem a barra de tarefas).
    public static Point At(string spot, Size size, Rectangle work)
    {
        var c = Cell(Index(spot));
        return new Point(Along(c.X, work.Left, work.Right, size.Width), Along(c.Y, work.Top, work.Bottom, size.Height));
    }

    static int Along(int cell, int from, int to, int length)
    {
        int middle = from + (to - from - length) / 2;
        if (cell == 1 || to - from < length + Margin * 2) return Math.Max(from, middle);
        return cell == 0 ? from + Margin : to - Margin - length;
    }

    // Calcula o tamanho do "full": o maior que cabe na tela ou, espelhado, em todas elas.
    public static void Fit(Settings s, List<Metric> data, double dpi, Screen here)
    {
        s.Zoom = 0;
        if (s.Spot != "full") return;
        s.Zoom = 1;
        Size one;
        using (var pen = new Renderer(s, dpi)) one = pen.Measure(data);
        var areas = (s.Mirror ? Screen.AllScreens : new[] { here }).Select(x => x.WorkingArea);
        s.Zoom = Math.Max(0.3, areas.Min(a => Math.Min((a.Width - Margin * 2.0) / one.Width, (a.Height - Margin * 2.0) / one.Height)));
    }
}
