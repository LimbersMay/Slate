using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Slate;

/// <summary>Lo que la app recuerda entre una vez y otra.</summary>
public sealed class Ajustes
{
    /// <summary>Vacío: el nombre se pone solo, con la app grabada y la fecha.</summary>
    public string Nombre { get; set; } = "";
    public string Carpeta { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Tableta");
    public int Megabits { get; set; } = 16;
    public bool Sonido { get; set; } = true;
    /// <summary>Nombres de apps ya consultados (paquete → nombre); preguntarlos a la tableta tarda unos segundos.</summary>
    public Dictionary<string, string> Apps { get; set; } = [];

    private static readonly string Archivo = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Slate", "ajustes.json");

    public static Ajustes Cargar()
    {
        try { return JsonSerializer.Deserialize<Ajustes>(File.ReadAllText(Archivo)) ?? new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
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

    public bool NombreAutomatico => Limpiar(Nombre).Length == 0;

    /// <summary>«YouTube 2026-12-30 23-45.mkv», o con « (2)» si ya existe. Sin app conocida, usa «Tableta».</summary>
    public string ArchivoAutomatico(string? app, DateTime inicio)
    {
        var nombre = Limpiar(app ?? "");
        var texto = $"{(nombre.Length > 0 ? nombre : "Tableta")} {inicio:yyyy-MM-dd HH-mm}";
        var ruta = Path.Combine(Carpeta, texto + ".mkv");
        for (var n = 2; File.Exists(ruta); n++) ruta = Path.Combine(Carpeta, $"{texto} ({n}).mkv");
        return ruta;
    }

    /// <summary>Siguiente número libre del nombre escrito (yango_01, yango_02…). Nunca devuelve un archivo que ya exista.</summary>
    public string ArchivoNumerado()
    {
        var nombre = Limpiar(Nombre);

        var patron = new Regex($@"^{Regex.Escape(nombre)}_(\d{{1,6}})\.mkv$", RegexOptions.IgnoreCase);
        var ultimo = 0;
        if (Directory.Exists(Carpeta))
            foreach (var ruta in Directory.EnumerateFiles(Carpeta, "*.mkv"))
                if (patron.Match(Path.GetFileName(ruta)) is { Success: true } m)
                    ultimo = Math.Max(ultimo, int.Parse(m.Groups[1].Value));

        return Path.Combine(Carpeta, $"{nombre}_{ultimo + 1:00}.mkv");
    }
}
