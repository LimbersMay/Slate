using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Slate;

public partial class MainWindow : Window
{
    private static readonly Brush Verde = new SolidColorBrush(Color.FromRgb(0x2E, 0xA0, 0x43));
    private static readonly Brush Ambar = new SolidColorBrush(Color.FromRgb(0xD9, 0x8E, 0x04));
    private static readonly Brush Rojo = new SolidColorBrush(Color.FromRgb(0xE0, 0x3E, 0x2D));
    private static readonly Brush Gris = new SolidColorBrush(Color.FromRgb(0x8A, 0x8A, 0x8A));

    private readonly Ajustes _ajustes = Ajustes.Cargar();
    private readonly DispatcherTimer _reloj = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly Stopwatch _tiempo = new();
    private readonly bool _cargado;
    private Adb? _adb;
    private Grabador? _grabador;
    private Task _sesion = Task.CompletedTask;
    private string? _emparejarEn;
    private string? _ultimoVideo;
    private HashSet<string> _antesDeAnadir = [];
    private bool _visto, _sinPermiso, _anadiendo;
    private bool _elegido, _poniendo;
    private bool _ocupado;
    private bool _cerrando;

    public MainWindow()
    {
        InitializeComponent();
        Nombre.Text = _ajustes.Nombre;
        Marcar(GrupoSonido, _ajustes.Audio);
        Marcar(GrupoCalidad, _ajustes.Megabits);
        Marcar(GrupoFps, _ajustes.Fps);
        Marcar(GrupoResolucion, _ajustes.Resolucion);
        Marcar(GrupoFormato, _ajustes.Formato);
        Toques.IsChecked = _ajustes.Toques;
        _cargado = true;
        MostrarDestino();
        MostrarNotas();
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) =>
        {
            // Al crecer no debe salirse de la pantalla principal.
            var area = SystemParameters.WorkArea;
            if (Left < area.Left || Left >= area.Right) return;
            if (Top + ActualHeight > area.Bottom) Top = Math.Max(area.Top, area.Bottom - ActualHeight);
            if (Left + ActualWidth > area.Right) Left = Math.Max(area.Left, area.Right - ActualWidth);
        };
        _reloj.Tick += (_, _) => ActualizarContador();
        Loaded += async (_, _) => await Vigilar();
        Closing += AlCerrar;
    }

    // ---------- Conexión ----------

    private async Task Vigilar()
    {
        _adb = Adb.Buscar();
        if (_adb is null)
        {
            Mostrar(Rojo, "Falta scrcpy", "Instálalo desde una terminal con «winget install Genymobile.scrcpy» y vuelve a abrir la app.");
            return;
        }
        await _adb.Iniciar();
        while (!_cerrando)
        {
            if (_grabador is null && !_ocupado)
            {
                try { await Refrescar(_adb); }
                catch (Exception e) when (e is Win32Exception or IOException or InvalidOperationException)
                {
                    Mostrar(Rojo, "No se puede buscar el dispositivo", e.Message);
                }
            }
            await Task.Delay(2000);
        }
    }

    private async Task Refrescar(Adb adb)
    {
        var (listos, sinPermiso) = await adb.Listar();
        var visto = false;
        string? emparejarEn = null;

        if (listos.Count == 0 || _anadiendo)
        {
            // Cada equipo anuncia su IP y su puerto en la red; no hace falta escribirlos.
            var anunciados = await adb.Anunciados();
            emparejarEn = anunciados.FirstOrDefault(s => s.Tipo.StartsWith("_adb-tls-pairing"))?.Direccion;
            var porConectar = anunciados.Where(s => s.Tipo.StartsWith("_adb-tls-connect")).ToList();
            foreach (var s in porConectar)
                if (!await adb.Conectar(s.Direccion)) visto = true;
            if (porConectar.Count > 0) (listos, sinPermiso) = await adb.Listar();
        }

        if (_grabador is not null || _ocupado) return;
        // Se cambia al final: mientras se busca, «Emparejar» sigue valiendo con la dirección anterior.
        (_emparejarEn, _visto, _sinPermiso) = (emparejarEn, visto, sinPermiso);
        if (_anadiendo && listos.FirstOrDefault(d => !_antesDeAnadir.Contains(d.Id)) is { } nuevo)
        {
            _anadiendo = false;
            _elegido = false;
            _ajustes.UltimoEquipo = nuevo.Id;
        }
        PonerDispositivos(listos);
        BotonGrabar.IsEnabled = true;
        Pintar();
    }

    private Dispositivo? Actual => Dispositivos.SelectedItem as Dispositivo;

    /// <summary>Deja en la ventana solo lo que toca: conectar un equipo, o grabar con el que ya está.</summary>
    private void Pintar()
    {
        static Visibility Si(bool v) => v ? Visibility.Visible : Visibility.Collapsed;
        var hay = Actual is not null;
        var conectar = !hay || _anadiendo;

        BotonGrabar.Visibility = TextoBoton.Visibility = Si(hay);
        Dispositivos.Visibility = Si(Dispositivos.Items.Count > 1);
        PanelAjustes.Visibility = Si(!conectar);
        PanelOpciones.Visibility = Si(!conectar && Opciones.IsChecked == true);
        PanelConexion.Visibility = Si(conectar);
        PanelCodigo.Visibility = Si(_emparejarEn is not null);
        TextoAnadir.Visibility = Si(hay);
        BotonAnadir.Visibility = Si(hay);
        BotonAnadir.Content = _anadiendo ? "Cancelar" : "Añadir dispositivo";
        MostrarNotas();

        var (color, estado, ayuda) =
            _sinPermiso ? (Ambar, "Falta tu permiso", "Acepta el aviso en el dispositivo.")
            : _emparejarEn is not null ? (Ambar, "Listo para emparejar", "Escribe el código que ves en el dispositivo.")
            : _visto ? (Ambar, "Encontrado, falta emparejarlo", "En Depuración inalámbrica, toca «Vincular dispositivo con código de sincronización».")
            : (Gris, "Buscando tu dispositivo…", "Activa Depuración inalámbrica en el mismo wifi, o conéctalo por cable.");
        if (Actual is { } d)
        {
            TextoAnadir.Text = ayuda;
            Mostrar(Verde, $"{d.Nombre} conectado",
                _sinPermiso && !_anadiendo ? "Acepta el aviso en el otro dispositivo." : "");
        }
        else Mostrar(color, estado, ayuda);
    }

    private void PonerDispositivos(List<Dispositivo> listos)
    {
        if (Dispositivos.Items.Cast<Dispositivo>().SequenceEqual(listos) && (listos.Count == 0 || Actual is not null)
            && (_elegido || Actual?.Id == _ajustes.UltimoEquipo || listos.All(d => d.Id != _ajustes.UltimoEquipo))) return;
        // Si ya elegiste uno en esta sesión, no se cambia solo; si no, se propone el último que usaste.
        var anterior = _elegido ? Actual?.Id : null;
        _poniendo = true;
        Dispositivos.ItemsSource = listos;
        Dispositivos.SelectedItem = listos.FirstOrDefault(d => d.Id == anterior)
            ?? listos.FirstOrDefault(d => d.Id == _ajustes.UltimoEquipo) ?? listos.FirstOrDefault();
        _poniendo = false;
    }

    private void Dispositivos_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_poniendo || Actual is null) return;
        Elegir(Actual);
        Pintar();
    }

    private void Elegir(Dispositivo d)
    {
        _elegido = true;
        _ajustes.UltimoEquipo = d.Id;
        _ajustes.Guardar();
    }

    private void Anadir_Click(object sender, RoutedEventArgs e)
    {
        _anadiendo = !_anadiendo;
        _antesDeAnadir = Dispositivos.Items.Cast<Dispositivo>().Select(d => d.Id).ToHashSet();
        (_emparejarEn, _visto) = (null, false);
        PanelResultado.Visibility = Visibility.Collapsed;
        Pintar();
    }

    private void Mostrar(Brush color, string estado, string ayuda)
    {
        Punto.Fill = color;
        Estado.Text = estado;
        Ayuda.Text = ayuda;
        Ayuda.Visibility = ayuda.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void Emparejar_Click(object sender, RoutedEventArgs e)
    {
        var codigo = Codigo.Text.Replace(" ", "");
        if (_adb is null || _emparejarEn is not { } direccion) return;
        if (codigo.Length != 6 || !codigo.All(char.IsAsciiDigit)) { Avisar("El código tiene 6 dígitos."); return; }
        await Ocupar(BotonEmparejar, "Emparejando…", async () =>
        {
            if (await _adb.Emparejar(direccion, codigo)) { Codigo.Clear(); PanelResultado.Visibility = Visibility.Collapsed; }
            else Avisar("No se pudo emparejar. Cierra la ventana del código en el dispositivo, ábrela otra vez y usa el código nuevo.");
        });
    }

    private async void Conectar_Click(object sender, RoutedEventArgs e)
    {
        var direccion = Direccion.Text.Trim();
        if (_adb is null || direccion.Length == 0) return;
        await Ocupar(BotonConectar, "Conectando…", async () =>
        {
            if (await _adb.Conectar(direccion)) PanelResultado.Visibility = Visibility.Collapsed;
            else Avisar($"No se pudo conectar con {direccion}. Revisa la IP y el puerto; el puerto cambia cada vez que reactivas la depuración.");
        });
    }

    private async Task Ocupar(Button boton, string texto, Func<Task> tarea)
    {
        var original = boton.Content;
        (_ocupado, boton.IsEnabled, boton.Content) = (true, false, texto);
        try { await tarea(); }
        finally { (_ocupado, boton.IsEnabled, boton.Content) = (false, true, original); }
    }

    // ---------- Grabación ----------

    private async void Grabar_Click(object sender, RoutedEventArgs e)
    {
        if (_grabador is not null) { await Detener(); return; }
        if (_adb is null || Actual is not { } d) return;
        await (_sesion = Grabar(_adb, d));
    }

    private async Task Grabar(Adb adb, Dispositivo d)
    {
        Elegir(d);
        var automatico = _ajustes.NombreAutomatico;
        var inicio = DateTime.Now;
        Grabador g;
        try
        {
            // Con nombre automático empieza con el del equipo y al terminar toma el de la app grabada.
            var archivo = automatico ? _ajustes.ArchivoAutomatico(d.Nombre, inicio) : _ajustes.ArchivoNumerado();
            g = new Grabador(adb, d, archivo, _ajustes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            Avisar($"No se pudo empezar a grabar: {ex.Message}");
            return;
        }

        _grabador = g;
        _ajustes.Guardar();
        _tiempo.Reset();
        PanelResultado.Visibility = Visibility.Collapsed;
        _anadiendo = false;
        PanelAjustes.Visibility = PanelOpciones.Visibility = PanelConexion.Visibility =
            Dispositivos.Visibility = BotonAnadir.Visibility = Visibility.Collapsed;
        PonerBoton("grabando", "Detener");
        Contador.Text = "00:00";
        Contador.Visibility = Visibility.Visible;
        Mostrar(Ambar, "Preparando…", "");
        _reloj.Start();

        var apps = new Dictionary<string, int>();
        if (automatico) _ = AnotarApps(adb, d, g, apps);
        await g.Fin;

        _reloj.Stop();
        _tiempo.Stop();
        if (automatico && apps.Count > 0 && g.Tamano() > 0)
        {
            BotonGrabar.IsEnabled = false;
            PonerBoton("grabando", "Guardando…");
            if (await NombreDeApp(adb, d, apps.MaxBy(a => a.Value).Key) is { } app)
                g.Renombrar(_ajustes.ArchivoAutomatico(app, inicio));
        }
        _grabador = null;
        Latir(false);
        Pintar();
        PonerBoton("", "Grabar");
        BotonGrabar.IsEnabled = false; // Lo reactiva la siguiente comprobación si el equipo sigue ahí.
        Contador.Visibility = Visibility.Collapsed;
        Title = "Slate";
        Mostrar(Gris, "Comprobando el dispositivo…", "");
        MostrarDestino();
        MostrarResultado(g);
    }

    /// <summary>Mientras dura la grabación, cuenta cada pocos segundos qué app está abierta en el equipo.</summary>
    private static async Task AnotarApps(Adb adb, Dispositivo d, Grabador g, Dictionary<string, int> apps)
    {
        while (!g.Fin.IsCompleted)
        {
            try
            {
                if (await adb.AppAbierta(d) is { } app) apps[app] = apps.GetValueOrDefault(app) + 1;
            }
            catch (Exception e) when (e is Win32Exception or IOException or InvalidOperationException) { }
            await Task.WhenAny(g.Fin, Task.Delay(4000));
        }
    }

    private async Task<string?> NombreDeApp(Adb adb, Dispositivo d, string paquete)
    {
        if (!_ajustes.Apps.ContainsKey(paquete))
        {
            try
            {
                foreach (var (clave, nombre) in await adb.NombresDeApps(d)) _ajustes.Apps[clave] = nombre;
                _ajustes.Guardar();
            }
            catch (Exception e) when (e is Win32Exception or IOException or InvalidOperationException) { }
        }
        return _ajustes.Apps.GetValueOrDefault(paquete);
    }

    private async Task Detener()
    {
        if (_grabador is not { } g || g.DetenidaPorUsuario) return;
        BotonGrabar.IsEnabled = false;
        PonerBoton("grabando", "Guardando…");
        await g.Detener();
    }

    private void ActualizarContador()
    {
        if (_grabador is not { } g || g.DetenidaPorUsuario) return;
        var tamano = g.Tamano();
        if (!_tiempo.IsRunning)
        {
            if (!g.Empezo && tamano == 0) return;
            _tiempo.Start();
            Mostrar(Rojo, $"Grabando {Actual?.Nombre}", "");
            Latir(true);
        }
        var t = _tiempo.Elapsed;
        var reloj = t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes:00}:{t.Seconds:00}";
        Contador.Text = reloj;
        TextoBoton.Text = $"Detener  ·  {Peso(tamano)}";
        Title = $"● {reloj} Slate";
        if (g.FalloSonido) Mostrar(Rojo, "Grabando sin sonido", "La imagen sí se está grabando.");
    }

    private void PonerBoton(string modo, string texto)
    {
        BotonGrabar.Tag = modo;
        TextoBoton.Text = texto;
        System.Windows.Automation.AutomationProperties.SetName(BotonGrabar, texto);
    }

    /// <summary>El punto rojo late mientras graba, salvo que Windows tenga las animaciones apagadas.</summary>
    private void Latir(bool si) => Punto.BeginAnimation(OpacityProperty,
        si && SystemParameters.ClientAreaAnimation
            ? new DoubleAnimation(1, 0.25, TimeSpan.FromSeconds(0.9)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever }
            : null);

    private void MostrarResultado(Grabador g)
    {
        var tamano = g.Tamano();
        if (tamano == 0)
        {
            Avisar(g.DetenidaPorUsuario
                ? "Se detuvo antes de empezar, así que no hay video."
                : $"No se pudo grabar. scrcpy dijo: {g.UltimoError}");
            return;
        }
        _ultimoVideo = g.Archivo;
        var t = _tiempo.Elapsed;
        var guardado = $"{Path.GetFileName(g.Archivo)} ({(int)t.TotalMinutes} min {t.Seconds} s, {Peso(tamano)})";
        Resultado.Text = (g.DetenidaPorUsuario ? "Guardado: " : "La grabación se cortó sola, probablemente por la conexión. Se guardó hasta ahí: ")
            + guardado + (g.FalloSonido ? ". Quedó sin sonido." : "");
        BotonesResultado.Visibility = PanelResultado.Visibility = Visibility.Visible;
    }

    private void Avisar(string texto)
    {
        Resultado.Text = texto;
        BotonesResultado.Visibility = Visibility.Collapsed;
        PanelResultado.Visibility = Visibility.Visible;
    }

    private static string Peso(long b) => b >= 1L << 30 ? $"{b / (double)(1L << 30):0.0} GB" : $"{b / (double)(1L << 20):0} MB";

    private async void AlCerrar(object? sender, CancelEventArgs e)
    {
        _ajustes.Guardar();
        if (_grabador is null) { _cerrando = true; return; }
        // Primero se termina de guardar el video y luego se cierra.
        e.Cancel = true;
        if (_cerrando) return;
        _cerrando = true;
        await Detener();
        await _sesion;
        Close();
    }

    // ---------- Ajustes ----------

    private void MostrarDestino()
    {
        // Basta con el final de la ruta; la completa sale al pasar el ratón.
        Carpeta.Text = string.Join(" › ", _ajustes.Carpeta.Split('\\', StringSplitOptions.RemoveEmptyEntries).TakeLast(2));
        Carpeta.ToolTip = _ajustes.Carpeta;
        if (_ajustes.NombreAutomatico)
        {
            Proximo.Visibility = Visibility.Collapsed;
            return;
        }
        Proximo.Visibility = Visibility.Visible;
        try { Proximo.Text = $"{Path.GetFileName(_ajustes.ArchivoNumerado())}"; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Proximo.Text = "No se puede leer esa carpeta."; }
    }

    private void Nombre_TextChanged(object sender, TextChangedEventArgs e)
    {
        NombreVacio.Visibility = Nombre.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!_cargado) return;
        _ajustes.Nombre = Nombre.Text;
        MostrarDestino();
    }

    private static void Marcar(Panel grupo, object valor)
    {
        var opciones = grupo.Children.Cast<RadioButton>().ToList();
        (opciones.FirstOrDefault(o => (string)o.Tag == valor.ToString()) ?? opciones[0]).IsChecked = true;
    }

    private void Opcion_Checked(object sender, RoutedEventArgs e)
    {
        var opcion = (RadioButton)sender;
        var valor = (string)opcion.Tag;
        switch (opcion.GroupName)
        {
            case "Sonido": _ajustes.Audio = Enum.Parse<ModoSonido>(valor); break;
            case "Calidad": _ajustes.Megabits = int.Parse(valor); break;
            case "Fps": _ajustes.Fps = int.Parse(valor); break;
            case "Resolucion": _ajustes.Resolucion = int.Parse(valor); break;
            case "Formato": _ajustes.Formato = valor; break;
        }
        if (!_cargado) return;
        MostrarDestino();
        MostrarNotas();
    }

    private void Toques_Cambio(object sender, RoutedEventArgs e) => _ajustes.Toques = Toques.IsChecked == true;

    private void Opciones_Cambio(object sender, RoutedEventArgs e) => Pintar();

    /// <summary>Muestra solo lo que cambia la decisión: dónde se oye, cuánto ocupa y lo que el equipo o el formato no permiten.</summary>
    private void MostrarNotas()
    {
        static void Nota(TextBlock donde, string texto)
        {
            donde.Text = texto;
            donde.Visibility = texto.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        var pedido = _ajustes.Audio;
        var real = Actual?.Admite(pedido) ?? pedido;
        Nota(TextoSonido, real == pedido
            ? pedido switch
            {
                ModoSonido.GrabarYOir => "Se graba en la PC y se sigue oyendo en el dispositivo.",
                ModoSonido.SoloGrabar => "Se graba en la PC y el dispositivo queda en silencio.",
                _ => "El video no tendrá sonido.",
            }
            : real == ModoSonido.SinSonido ? $"{Actual!.Nombre} necesita Android 11 para grabar el sonido."
            : $"{Actual!.Nombre} necesita Android 13 para duplicar: se grabará, pero quedará en silencio.");
        Nota(TextoCalidad, _ajustes.Megabits switch { 16 => "7 GB por hora", 8 => "3,6 GB por hora", _ => "1,8 GB por hora" });
        Nota(TextoFormato, _ajustes.Formato == "mp4" ? "Si la PC se apaga mientras grabas, el video se pierde." : "");

        var calidad = _ajustes.Megabits switch { 16 => "Alta", 8 => "Media", _ => "Ligera" };
        var sonido = real switch { ModoSonido.GrabarYOir => "sonido duplicado", ModoSonido.SoloGrabar => "dispositivo en silencio", _ => "sin sonido" };
        Resumen.Text = $"{calidad}, {_ajustes.Fps} fps, {sonido}";
    }

    private void Cambiar_Click(object sender, RoutedEventArgs e)
    {
        var dialogo = new OpenFolderDialog { Title = "Carpeta para las grabaciones" };
        if (Directory.Exists(_ajustes.Carpeta)) dialogo.InitialDirectory = _ajustes.Carpeta;
        if (dialogo.ShowDialog(this) != true) return;
        _ajustes.Carpeta = dialogo.FolderName;
        _ajustes.Guardar();
        MostrarDestino();
    }

    private void Ver_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(_ultimoVideo!) { UseShellExecute = true }); }
        catch (Win32Exception ex) { Avisar($"No se pudo abrir el video: {ex.Message}"); }
    }

    private void Abrir_Click(object sender, RoutedEventArgs e) =>
        Process.Start("explorer.exe", $"/select,\"{_ultimoVideo}\"");
}
