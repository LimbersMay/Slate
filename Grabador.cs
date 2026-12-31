using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Slate;

/// <summary>Una grabación: lanza scrcpy sin ventana y lo detiene como lo haría Ctrl+C, para que cierre bien el video.</summary>
public sealed class Grabador
{
    private readonly Process _p;
    private readonly List<string> _registro = [];
    public string Archivo { get; private set; }
    public bool Empezo { get; private set; }
    public bool DetenidaPorUsuario { get; private set; }
    public Task Fin { get; }

    public Grabador(Adb adb, Dispositivo d, string archivo, Ajustes a)
    {
        Archivo = archivo;
        Directory.CreateDirectory(Path.GetDirectoryName(archivo)!);

        List<string> args =
        [
            "-s", d.Serie, "--video-codec=h265", $"--max-fps={a.Fps}", $"--video-bit-rate={a.Megabits}M",
            "--no-playback", "--no-window", $"--record={archivo}",
        ];
        if (a.Resolucion > 0) args.Add($"--max-size={a.Resolucion}");
        if (a.Toques) args.Add("--show-touches");
        args.AddRange(d.Admite(a.Audio) switch
        {
            ModoSonido.GrabarYOir => ["--audio-codec=aac", "--audio-dup"],
            ModoSonido.SoloGrabar => ["--audio-codec=aac"],
            _ => (string[])["--no-audio"],
        });

        var info = new ProcessStartInfo(adb.Scrcpy, args)
        {
            CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        info.Environment["ADB"] = adb.Ruta;

        _p = new Process { StartInfo = info };
        _p.OutputDataReceived += (_, e) => Anotar(e.Data);
        _p.ErrorDataReceived += (_, e) => Anotar(e.Data);
        // scrcpy hereda de esta app si atiende o no Ctrl+C; sin él, no se podría detener bien.
        SetConsoleCtrlHandler(0, false);
        _p.Start();
        Trabajo.Incluir(_p);
        _p.BeginOutputReadLine();
        _p.BeginErrorReadLine();
        Fin = _p.WaitForExitAsync();
    }

    private void Anotar(string? linea)
    {
        if (string.IsNullOrWhiteSpace(linea)) return;
        lock (_registro) _registro.Add(linea.Trim());
        if (linea.Contains("Recording started", StringComparison.OrdinalIgnoreCase)) Empezo = true;
    }

    private bool Hay(Func<string, bool> filtro) { lock (_registro) return _registro.Any(filtro); }

    public bool FalloSonido => Hay(l =>
        (l.Contains("ERROR") || l.Contains("WARN")) && l.Contains("audio", StringComparison.OrdinalIgnoreCase));

    public string UltimoError
    {
        get { lock (_registro) return _registro.LastOrDefault(l => l.Contains("ERROR")) ?? _registro.LastOrDefault() ?? ""; }
    }

    /// <summary>Tamaño real: mientras otro programa escribe, el que da la carpeta va atrasado.</summary>
    public long Tamano()
    {
        try
        {
            using var f = new FileStream(Archivo, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return f.Length;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    /// <summary>Cambia el nombre del video ya terminado. Si no se puede, se queda con el que tenía.</summary>
    public void Renombrar(string ruta)
    {
        try { File.Move(Archivo, ruta); Archivo = ruta; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public Task Detener()
    {
        DetenidaPorUsuario = true;
        return Task.Run(() =>
        {
            if (!_p.HasExited && AttachConsole((uint)_p.Id))
            {
                // Esta app comparte un momento la consola de scrcpy, así que tiene que ignorar su propio Ctrl+C.
                SetConsoleCtrlHandler(0, true);
                GenerateConsoleCtrlEvent(0, 0);
                _p.WaitForExit(15000);
                FreeConsole();
                SetConsoleCtrlHandler(0, false);
            }
            if (!_p.HasExited) _p.Kill(true);
        });
    }

    [DllImport("kernel32.dll")] private static extern bool AttachConsole(uint pid);
    [DllImport("kernel32.dll")] private static extern bool FreeConsole();
    [DllImport("kernel32.dll")] private static extern bool SetConsoleCtrlHandler(nint h, bool add);
    [DllImport("kernel32.dll")] private static extern bool GenerateConsoleCtrlEvent(uint ev, uint grupo);
}

/// <summary>Ata scrcpy a la app: si esta se cierra a la fuerza, no queda una grabación invisible en marcha.</summary>
internal static class Trabajo
{
    private static readonly nint Manija = Crear();

    public static void Incluir(Process p) => AssignProcessToJobObject(Manija, p.Handle);

    private static nint Crear()
    {
        var h = CreateJobObjectW(0, null);
        var info = new Limites { LimitFlags = 0x2000 }; // KILL_ON_JOB_CLOSE
        SetInformationJobObject(h, 9, ref info, (uint)Marshal.SizeOf<Limites>());
        return h;
    }

    // JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    [StructLayout(LayoutKind.Sequential)]
    private struct Limites
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
        public ulong Io1, Io2, Io3, Io4, Io5, Io6;
        public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateJobObjectW(nint sec, string? nombre);
    [DllImport("kernel32.dll")] private static extern bool SetInformationJobObject(nint h, int clase, ref Limites info, uint tam);
    [DllImport("kernel32.dll")] private static extern bool AssignProcessToJobObject(nint h, nint proceso);
}
