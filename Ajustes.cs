using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Slate;

[JsonConverter(typeof(JsonStringEnumConverter<ModoSonido>))]
public enum ModoSonido { GrabarYOir, SoloGrabar, SinSonido }

/// <summary>Lo que la app recuerda entre una vez y otra.</summary>
public sealed class Ajustes
{
    /// <summary>«es» o «en». Al principio, el de Windows.</summary>
    public string? Idioma { get; set; }
    /// <summary>Vacío: el nombre se pone solo, con la app grabada y la fecha.</summary>
    public string Nombre { get; set; } = "";
    public string Carpeta { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Slate");
    public int Megabits { get; set; } = 16;
    public int Fps { get; set; } = 60;
    /// <summary>Lado mayor del video en píxeles; 0 es la resolución original.</summary>
    public int Resolucion { get; set; } = 1920;
    public string Formato { get; set; } = "mkv";
    public bool Toques { get; set; }
    public ModoSonido Audio { get; set; } = ModoSonido.GrabarYOir;
    /// <summary>El equipo elegido por última vez, para volver a proponerlo.</summary>
    public string? UltimoEquipo { get; set; }
    /// <summary>Nombre de los dispositivos ya usados, por número de serie: al anunciarse en la red no lo dicen.</summary>
    public Dictionary<string, string> Conocidos { get; set; } = [];
    /// <summary>Números de serie de los dispositivos a los que ya no hay que conectarse solo.</summary>
    public List<string> Olvidados { get; set; } = [];
    /// <summary>Así se guardaba el sonido antes de haber tres modos. Solo se lee.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Sonido { get; set; }
    /// <summary>Nombres de apps ya consultados (paquete → nombre); preguntarlos al equipo tarda unos segundos.</summary>
    public Dictionary<string, string> Apps { get; set; } = [];

    private static readonly string Archivo = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Slate", "ajustes.json");

    public static Ajustes Cargar()
    {
        try
        {
            var a = JsonSerializer.Deserialize<Ajustes>(File.ReadAllText(Archivo)) ?? new();
            if (a.Sonido == false) a.Audio = ModoSonido.SinSonido;
            a.Sonido = null;
            if (a.Formato != "mp4") a.Formato = "mkv";
            // Sin idioma guardado viene de una versión anterior, que solo estaba en español.
            if (a.Idioma != "en") a.Idioma = "es";
            return a;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new() { Idioma = Textos.DelSistema }; }
    }

    public void Guardar()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Archivo)!);
            File.WriteAllText(Archivo, JsonSerializer.Serialize(this));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static string Limpiar(string nombre) =>
        string.Concat(nombre.Split(Path.GetInvalidFileNameChars())).Trim(' ', '.');

    [JsonIgnore]
    public bool NombreAutomatico => Limpiar(Nombre).Length == 0;

    /// <summary>«YouTube 2026-12-30 23-45.mkv», o con « (2)» si ya existe.</summary>
    public string ArchivoAutomatico(string appOEquipo, DateTime inicio)
    {
        var nombre = Limpiar(appOEquipo);
        var texto = $"{(nombre.Length > 0 ? nombre : Textos.De("SinNombre"))} {inicio:yyyy-MM-dd HH-mm}";
        var ruta = Path.Combine(Carpeta, $"{texto}.{Formato}");
        for (var n = 2; File.Exists(ruta); n++) ruta = Path.Combine(Carpeta, $"{texto} ({n}).{Formato}");
        return ruta;
    }

    /// <summary>Siguiente número libre del nombre escrito (yango_01, yango_02…). Nunca devuelve un archivo que ya exista.</summary>
    public string ArchivoNumerado()
    {
        var nombre = Limpiar(Nombre);

        var patron = new Regex($@"^{Regex.Escape(nombre)}_(\d{{1,6}})\.(mkv|mp4)$", RegexOptions.IgnoreCase);
        var ultimo = 0;
        if (Directory.Exists(Carpeta))
            foreach (var ruta in Directory.EnumerateFiles(Carpeta))
                if (patron.Match(Path.GetFileName(ruta)) is { Success: true } m)
                    ultimo = Math.Max(ultimo, int.Parse(m.Groups[1].Value));

        return Path.Combine(Carpeta, $"{nombre}_{ultimo + 1:00}.{Formato}");
    }
}
