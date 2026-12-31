using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

// Cores, controles e ícone das janelas do Lume: ajustes e instalador.
static class Palette
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attribute, ref int value, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadImage(IntPtr module, IntPtr name, int type, int w, int h, int flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);

    public static ResourceDictionary Controls()
    {
        using (var file = Assembly.GetExecutingAssembly().GetManifestResourceStream("Theme.xaml"))
        using (var reader = new StreamReader(file))
        {
            string xaml = reader.ReadToEnd();
            // Respeita o "Efeitos de animação" desligado no Windows.
            if (!SystemParameters.ClientAreaAnimation) xaml = System.Text.RegularExpressions.Regex.Replace(xaml, "Duration=\"[^\"]*\"", "Duration=\"0:0:0\"");
            return (ResourceDictionary)XamlReader.Parse(xaml);
        }
    }

    // O Windows está com os programas no tema claro?
    public static bool SystemLight()
    {
        object system = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
        return !(system is int) || (int)system != 0;
    }

    public static void Paint(Window w, bool light)
    {
        Set(w, "Page", light ? "#FAFAFA" : "#171717");
        Set(w, "Card", light ? "#FFFFFF" : "#262626");
        Set(w, "In", light ? "#FFFFFF" : "#171717");
        Set(w, "Line", light ? "#E5E5E5" : "#383838");
        Set(w, "Hi", light ? "#171717" : "#FAFAFA");
        Set(w, "Tx", light ? "#262626" : "#E5E5E5");
        Set(w, "Tx2", light ? "#6B6B6B" : "#A3A3A3");
        Set(w, "Blue", "#066FD1");
        Set(w, "Link", light ? "#066FD1" : "#6AA9E3");
        Set(w, "Soft", light ? "#12066FD1" : "#26066FD1");
        Set(w, "Off", light ? "#B8B8B8" : "#525252");
        Set(w, "Hover", light ? "#0A000000" : "#0AFFFFFF");
        w.SetResourceReference(Control.ForegroundProperty, "Tx");
        w.SetResourceReference(Control.BackgroundProperty, "Page");

        IntPtr h = new WindowInteropHelper(w).Handle;
        int dark = light ? 0 : 1;
        if (h != IntPtr.Zero) DwmSetWindowAttribute(h, 20, ref dark, 4); // barra de título escura ou clara
    }

    static void Set(Window w, string key, string color) { w.Resources[key] = Solid(color); }

    public static SolidColorBrush Solid(string color)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        b.Freeze();
        return b;
    }

    // O ícone do próprio programa, sem precisar de outro arquivo.
    public static Image Logo(double side)
    {
        var image = new Image { Width = side, Height = side };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        IntPtr icon = LoadImage(GetModuleHandle(null), new IntPtr(32512), 1, 128, 128, 0);
        if (icon == IntPtr.Zero) return image;
        image.Source = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, null);
        DestroyIcon(icon);
        return image;
    }
}
