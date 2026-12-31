using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace Slate;

public sealed record Dispositivo(string Serie, string Id, string Nombre, int Sdk)
{
    public override string ToString() => Nombre;

    public bool PorWifi => Serie.Contains("._adb-tls") || Serie.Contains(':');

    /// <summary>Lo más parecido a lo pedido que permite su Android: capturar el sonido pide el 11, y seguir oyéndolo, el 13.</summary>
    public ModoSonido Admite(ModoSonido pedido) =>
        Sdk < 30 ? ModoSonido.SinSonido
        : Sdk < 33 && pedido == ModoSonido.GrabarYOir ? ModoSonido.SoloGrabar
        : pedido;
}

public sealed record Servicio(string Nombre, string Tipo, string Direccion)
{
    /// <summary>Android se anuncia como «adb-(número de serie)-(letras al azar)».</summary>
    public bool EsDe(string id) => Nombre.StartsWith($"adb-{id}-");
}

/// <summary>Una fila de la lista: un dispositivo conectado, uno que se anuncia en el wifi, o uno conocido que ahora no está.</summary>
public sealed record Fila(string Clave, string Titulo, string Detalle, string Accion)
{
    public Dispositivo? Conectado { get; init; }
    public string? Direccion { get; init; }
    public Servicio? Codigo { get; init; }
    /// <summary>Número de serie, si se puede olvidar.</summary>
    public string? Id { get; init; }
    public bool Elegida { get; init; }
    public bool Disponible => Accion.Length > 0;
    public bool EnUso { get; init; }
    public bool SePuedeOlvidar => Id is not null;
    public string LeerOlvidar => Textos.De("OlvidarA", Titulo);
    public string Descripcion => $"{Accion} {Titulo}, {Detalle}".Trim();
}

/// <summary>Encuentra scrcpy y habla con adb, que es quien se conecta a los equipos.</summary>
public sealed class Adb
{
    public string Scrcpy { get; }
    public string Ruta { get; }
    private readonly Dictionary<string, Dispositivo> _conocidos = [];
    private readonly Dictionary<string, string> _modelos = [];
    private List<string> _enLinea = [];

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

    public async Task<Dispositivo?> Consultar(string serie)
    {
        if (_conocidos.TryGetValue(serie, out var d)) return d;
        var datos = (await Ejecutar(8000, "-s", serie, "shell",
            "getprop ro.serialno; getprop ro.product.marketname; getprop ro.product.model; getprop ro.build.version.sdk; " +
            "settings get global device_name"))
            .Split('\n').Select(l => l.Trim()).ToArray();
        if (datos.Length < 4 || datos[0].Length == 0) return null;
        // Nombre comercial, si no el que le puso su dueño, y si no el modelo («SM-G975U»).
        var puesto = datos.ElementAtOrDefault(4) is { Length: > 0 } n && n != "null" ? n : datos[2];
        return _conocidos[serie] = new Dispositivo(serie, datos[0], datos[1].Length > 0 ? datos[1] : puesto,
            int.TryParse(datos[3], out var sdk) ? sdk : int.MaxValue);
    }

    /// <summary>
    /// Dispositivos listos, sin repetir (adb puede listar dos veces el mismo), y si hay alguno sin autorizar.
    /// Los olvidados no salen por wifi aunque adb los reconecte por su cuenta; por cable sí, porque enchufarlos es a propósito.
    /// </summary>
    public async Task<(List<Dispositivo> Listos, bool SinPermiso)> Listar(IReadOnlyCollection<string> olvidados)
    {
        var filas = Columnas(await Ejecutar(8000, "devices")).Where(c => c.Length == 2).ToList();
        var listos = new List<Dispositivo>();
        var enLinea = filas.Where(f => f[1] == "device").Select(f => f[0]).ToList();
        foreach (var serie in enLinea.ToList())
        {
            if (await Consultar(serie) is not { } d) continue;
            if (d.PorWifi && olvidados.Contains(d.Id)) enLinea.Remove(serie);
            else listos.Add(d);
        }
        _enLinea = enLinea;

        // Por cable va mejor que por wifi, así que tiene prioridad.
        static int Orden(string s) => s.Contains("._adb-tls") ? 2 : s.Contains(':') ? 1 : 0;
        return (listos.OrderBy(d => Orden(d.Serie)).DistinctBy(d => d.Id).ToList(),
                filas.Any(f => f[1] == "unauthorized"));
    }

    /// <summary>Paquete de la app abierta ahora en el equipo, o null si está en la pantalla de inicio.</summary>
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

    /// <summary>Equipos que se anuncian en la red y todavía no están conectados.</summary>
    public async Task<List<Servicio>> Anunciados() =>
        Columnas(await Ejecutar(8000, "mdns", "services"))
            .Where(c => c.Length == 3).Select(c => new Servicio(c[0], c[1], c[2]))
            .Where(s => !_enLinea.Any(e => e == s.Direccion || e.StartsWith(s.Nombre + "._adb"))).ToList();

    /// <summary>Modelo que dice ser cada dispositivo anunciado, por nombre de anuncio. Los Android antiguos no lo dicen.</summary>
    public async Task<IReadOnlyDictionary<string, string>> Modelos(List<Servicio> anunciados)
    {
        if (anunciados.All(s => _modelos.ContainsKey(s.Nombre))) return _modelos;
        // Esta orden no termina nunca: da la lista actual y sigue avisando de cambios. Basta con la lista.
        var texto = new System.Text.StringBuilder();
        using var p = new Process
        {
            StartInfo = new ProcessStartInfo(Ruta, ["mdns", "track-services", "--proto-text"])
            {
                CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            },
        };
        p.OutputDataReceived += (_, e) => { lock (texto) texto.AppendLine(e.Data); };
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        var hay = false;
        for (var i = 0; i < 15 && !hay && !p.HasExited; i++)
        {
            await Task.Delay(200);
            lock (texto) hay = texto.Length > 0;
        }
        await Task.Delay(300);
        var termino = p.HasExited;
        try { p.Kill(); } catch (InvalidOperationException) { }

        string leido;
        lock (texto) leido = texto.ToString();
        foreach (Match m in Regex.Matches(leido, @"instance: ""([^""]+)""[^}]*?product_model: ""([^""]+)"""))
            _modelos[m.Groups[1].Value] = m.Groups[2].Value;
        // Si no dio tiempo a que respondiera, se vuelve a preguntar en la siguiente vuelta.
        if (hay || termino) foreach (var s in anunciados) _modelos.TryAdd(s.Nombre, "");
        return _modelos;
    }

    /// <summary>
    /// Si ya se emparejó con esta PC. adb apunta el nombre de cada uno en este archivo; sin esto, se llamaría a
    /// cualquier dispositivo del wifi con la depuración activa, aunque fuera de otra persona.
    /// </summary>
    public static bool Emparejado(string anuncio)
    {
        var archivo = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".android", "adb_known_hosts.pb");
        try { return File.ReadAllText(archivo).Contains(anuncio, StringComparison.Ordinal); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public async Task<bool> Conectar(string direccion) =>
        (await Ejecutar(12000, "connect", direccion)).Contains("connected to", StringComparison.OrdinalIgnoreCase);

    /// <summary>Corta todas las conexiones por wifi con ese dispositivo.</summary>
    public async Task Desconectar(string id)
    {
        foreach (var fila in Columnas(await Ejecutar(8000, "devices")).Where(c => c.Length == 2))
            if (_conocidos.TryGetValue(fila[0], out var d) && d.Id == id && d.PorWifi)
                await Ejecutar(8000, "disconnect", d.Serie);
    }

    public async Task<bool> Emparejar(string direccion, string codigo) =>
        (await Ejecutar(20000, "pair", direccion, codigo)).Contains("Successfully paired", StringComparison.OrdinalIgnoreCase);
}
