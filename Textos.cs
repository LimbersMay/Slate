using System.Globalization;
using System.Windows;

namespace Slate;

/// <summary>Los textos de la app, en TextosEs.xaml y TextosEn.xaml. Los de la ventana cambian solos al cambiar de idioma.</summary>
public static class Textos
{
    private static ResourceDictionary? _puestos;
    private static CultureInfo _cultura = CultureInfo.CurrentCulture;

    public static string DelSistema => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "es" ? "es" : "en";

    public static void Poner(string idioma)
    {
        // Los números, como los escriba Windows si ya está en ese idioma.
        _cultura = CultureInfo.CurrentCulture.TwoLetterISOLanguageName == idioma ? CultureInfo.CurrentCulture
            : CultureInfo.GetCultureInfo(idioma == "es" ? "es-MX" : "en-US");
        var nuevos = new ResourceDictionary { Source = new Uri(idioma == "es" ? "/TextosEs.xaml" : "/TextosEn.xaml", UriKind.Relative) };
        var todos = Application.Current.Resources.MergedDictionaries;
        todos.Add(nuevos);
        if (_puestos is not null) todos.Remove(_puestos);
        _puestos = nuevos;
    }

    public static string De(string clave, params object?[] datos)
    {
        var texto = (string)Application.Current.FindResource("T." + clave);
        return datos.Length == 0 ? texto : string.Format(_cultura, texto, datos);
    }

    public static string Peso(long b) => b >= 1L << 30
        ? string.Format(_cultura, "{0:0.0} GB", b / (double)(1L << 30))
        : string.Format(_cultura, "{0:0} MB", b / (double)(1L << 20));
}
