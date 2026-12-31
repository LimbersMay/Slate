using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace Slate;

/// <summary>Los colores de la app, claros u oscuros según esté Windows, incluida la barra de título.</summary>
internal static class Tema
{
    private static bool Oscuro => Registry.GetValue(
        @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;

    /// <summary>Pone los colores y los cambia si se cambia el tema de Windows con la app abierta.</summary>
    public static void Seguir(Window ventana)
    {
        Poner(ventana);
        ventana.SourceInitialized += (_, _) => Poner(ventana);
        UserPreferenceChangedEventHandler alCambiar = (_, _) => ventana.Dispatcher.BeginInvoke(() => Poner(ventana));
        SystemEvents.UserPreferenceChanged += alCambiar;
        ventana.Closed += (_, _) => SystemEvents.UserPreferenceChanged -= alCambiar;
    }

    private static void Poner(Window ventana)
    {
        var oscuro = Oscuro;
        void Color(string clave, string enOscuro, string enClaro) =>
            Application.Current.Resources[clave] = Pincel((Color)ColorConverter.ConvertFromString(oscuro ? enOscuro : enClaro));

        Color("Fondo", "#14161B", "#F3F1EC");
        Color("Celda", "#22252D", "#E3E0D8");
        Color("Celda2", "#2E323C", "#D5D1C7");
        Color("Texto", "#F3F1EC", "#14161B");
        Color("Gris", "#A9ADB8", "#565862");
        Color("Verde", "#5FCE8A", "#1F8A4C");
        Color("Ambar", "#FFB547", "#A86500");
        Color("Rojo", "#FF8A7C", "#B3261A");
        Color("Coral", "#FF5A47", "#FF5A47");
        Color("CoralEncima", "#FF6D5C", "#FF6D5C");
        Color("CoralPulsado", "#F04A37", "#F04A37");
        Color("Tinta", "#14161B", "#14161B");

        if (SystemParameters.HighContrast)
        {
            var r = Application.Current.Resources;
            r["Fondo"] = r["Celda"] = SystemColors.WindowBrush;
            r["Celda2"] = SystemColors.ControlBrush;
            r["Texto"] = r["Gris"] = r["Verde"] = r["Ambar"] = r["Rojo"] = SystemColors.WindowTextBrush;
            r["Coral"] = r["CoralEncima"] = r["CoralPulsado"] = SystemColors.HighlightBrush;
            r["Tinta"] = SystemColors.HighlightTextBrush;
        }

        var h = new WindowInteropHelper(ventana).Handle;
        if (h == 0) return;
        Barra(h, 20, oscuro ? 1 : 0); // Botones claros u oscuros.
        Barra(h, 35, SystemParameters.HighContrast ? -1 : Bgr("Fondo"));
        Barra(h, 36, SystemParameters.HighContrast ? -1 : Bgr("Texto"));
    }

    private static SolidColorBrush Pincel(Color c)
    {
        var p = new SolidColorBrush(c);
        p.Freeze();
        return p;
    }

    private static int Bgr(string clave)
    {
        var c = ((SolidColorBrush)Application.Current.Resources[clave]).Color;
        return c.R | c.G << 8 | c.B << 16;
    }

    private static void Barra(nint h, int atributo, int valor) => DwmSetWindowAttribute(h, atributo, ref valor, sizeof(int));

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint h, int atributo, ref int valor, int tam);
}
