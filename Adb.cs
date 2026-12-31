using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace Slate;

public sealed record Dispositivo(string Serie, string Id, string Nombre)
{
    public override string ToString() => Nombre;
}

public sealed record Servicio(string Tipo, string Direccion);

/// <summary>Encuentra scrcpy y habla con adb, que es quien se conecta a la tableta.</summary>
public sealed class Adb
{
    public string Scrcpy { get; }
    public string Ruta { get; }
    private readonly Dictionary<string, Dispositivo> _conocidos = [];

    private Adb(string scrcpy, string adb) => (Scrcpy, Ruta) = (scrcpy, adb);

    public static Adb? Buscar()
    {
        var carpetas = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

        // La carpeta de winget cambia de nombre con cada versión y el PATH puede ir atrasado.
        var winget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WinGet", "Packages");
        if (Directory.Exists(winget))
            foreach (var paquete in Directory.EnumerateDirectories(winget, "Genymobile.scrcpy*"))
                carpetas.AddRange(Directory.EnumerateDirectories(paquete).OrderByDescending(Directory.GetCreationTime));

        string? Encontrar(string exe) => carpetas.Select(c => Path.Combine(c, exe)).FirstOrDefault(File.Exists);

        if (Encontrar("scrcpy.exe") is not { } scrcpy) return null;
        var junto = Path.Combine(Path.GetDirectoryName(scrcpy)!, "adb.exe");
        var adb = File.Exists(junto) ? junto : Encontrar("adb.exe");
        return adb is null ? null : new Adb(scrcpy, adb);
    }

    /// <summary>Arranca el servicio de adb sin capturar su salida: el servicio la heredaría y la lectura no acabaría.</summary>
    public async Task Iniciar()
    {
        using var p = Process.Start(new ProcessStartInfo(Ruta, "start-server") { CreateNoWindow = true })!;
        using var limite = new CancellationTokenSource(15000);
        try { await p.WaitForExitAsync(limite.Token); } catch (OperationCanceledException) { }
    }

    private Task<string> Ejecutar(int ms, params string[] args) => Lanzar(Ruta, ms, args);

    private async Task<string> Lanzar(string exe, int ms, params string[] args)
    {
        var info = new ProcessStartInfo(exe, args)
        {
            CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
        };
        info.Environment["ADB"] = Ruta;
        using var p = Process.Start(info)!;
        using var limite = new CancellationTokenSource(ms);
        try
        {
            var salida = p.StandardOutput.ReadToEndAsync(limite.Token);
            var error = p.StandardError.ReadToEndAsync(limite.Token);
            await p.WaitForExitAsync(limite.Token);
            return await salida + await error;
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(); } catch (InvalidOperationException) { }
            return "";
        }
    }

    private static IEnumerable<string[]> Columnas(string texto) =>
        texto.Split('\n').Select(l => l.TrimEnd('\r').Split('\t', StringSplitOptions.TrimEntries));

    /// <summary>Dispositivos listos, sin repetir (adb lista dos veces la misma tableta), y si hay alguno sin autorizar.</summary>
    public async Task<(List<Dispositivo> Listos, bool SinPermiso)> Listar()
    {
        var filas = Columnas(await Ejecutar(8000, "devices")).Where(c => c.Length == 2).ToList();
        var listos = new List<Dispositivo>();
        foreach (var serie in filas.Where(f => f[1] == "device").Select(f => f[0]))
        {
            if (!_conocidos.TryGetValue(serie, out var d))
            {
                var datos = (await Ejecutar(8000, "-s", serie, "shell",
                    "getprop ro.serialno; getprop ro.product.marketname; getprop ro.product.model"))
                    .Split('\n').Select(l => l.Trim()).ToArray();
                if (datos.Length < 3 || datos[0].Length == 0) continue;
                d = _conocidos[serie] = new Dispositivo(serie, datos[0], datos[1].Length > 0 ? datos[1] : datos[2]);
            }
            listos.Add(d);
        }

        // Por cable va mejor que por wifi, así que tiene prioridad.
        static int Orden(string s) => s.Contains("._adb-tls") ? 2 : s.Contains(':') ? 1 : 0;
        return (listos.OrderBy(d => Orden(d.Serie)).DistinctBy(d => d.Id).ToList(),
                filas.Any(f => f[1] == "unauthorized"));
    }

    /// <summary>Paquete de la app abierta ahora en la tableta, o null si está en la pantalla de inicio.</summary>
    public async Task<string?> AppAbierta(Dispositivo d)
    {
        var texto = await Ejecutar(8000, "-s", d.Serie, "shell",
            "dumpsys activity activities | grep topResumedActivity; " +
            "cmd package resolve-activity --brief -c android.intent.category.HOME -a android.intent.action.MAIN | tail -1");
        var app = Regex.Match(texto, @"topResumedActivity=ActivityRecord\{\S+ u\d+ ([\w.]+)/");
        var inicio = Regex.Match(texto, @"^([\w.]+)/", RegexOptions.Multiline);
        if (!app.Success || app.Groups[1].Value == inicio.Groups[1].Value) return null;
        return app.Groups[1].Value;
    }

    /// <summary>Nombres visibles de las apps instaladas, por paquete.</summary>
    public async Task<Dictionary<string, string>> NombresDeApps(Dispositivo d)
    {
        var nombres = new Dictionary<string, string>();
        // « * Chrome      com.android.chrome»; si el nombre es largo, el paquete va en la línea siguiente.
        foreach (Match m in Regex.Matches(await Lanzar(Scrcpy, 15000, "-s", d.Serie, "--list-apps"),
                     @"^ *[*-] (.+?)\s+(\w+(?:\.\w+)+)\s*$", RegexOptions.Multiline))
            nombres[m.Groups[2].Value] = m.Groups[1].Value.Trim();
        return nombres;
    }

    public async Task<List<Servicio>> Anunciados() =>
        Columnas(await Ejecutar(8000, "mdns", "services"))
            .Where(c => c.Length == 3).Select(c => new Servicio(c[1], c[2])).ToList();

    public async Task<bool> Conectar(string direccion) =>
        (await Ejecutar(12000, "connect", direccion)).Contains("connected to", StringComparison.OrdinalIgnoreCase);

    public async Task<bool> Emparejar(string direccion, string codigo) =>
        (await Ejecutar(20000, "pair", direccion, codigo)).Contains("Successfully paired", StringComparison.OrdinalIgnoreCase);
}
