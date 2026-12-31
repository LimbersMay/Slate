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
    private bool _ocupado;
    private bool _cerrando;

    public MainWindow()
    {
        InitializeComponent();
        Nombre.Text = _ajustes.Nombre;
        Sonido.IsChecked = _ajustes.Sonido;
        var opciones = Calidad.Children.Cast<RadioButton>().ToList();
        (opciones.FirstOrDefault(o => (string)o.Tag == _ajustes.Megabits.ToString()) ?? opciones[0]).IsChecked = true;
        _cargado = true;
        MostrarDestino();
        Resumir();
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) =>
        {
            // Al crecer no debe salirse por debajo de la pantalla principal.
            var area = SystemParameters.WorkArea;
            if (Left >= area.Left && Left < area.Right && Top + ActualHeight > area.Bottom)
                Top = Math.Max(area.Top, area.Bottom - ActualHeight);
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
                    Mostrar(Rojo, "No se puede buscar la tableta", e.Message);
                }
            }
            await Task.Delay(2000);
        }
    }

    private async Task Refrescar(Adb adb)
    {
        var (listos, sinPermiso) = await adb.Listar();
        var vista = false;
        string? emparejarEn = null;

        if (listos.Count == 0)
        {
            // La tableta anuncia su IP y su puerto en la red; no hace falta escribirlos.
            var anunciados = await adb.Anunciados();
            emparejarEn = anunciados.FirstOrDefault(s => s.Tipo.StartsWith("_adb-tls-pairing"))?.Direccion;
            foreach (var s in anunciados.Where(s => s.Tipo.StartsWith("_adb-tls-connect")))
            {
                vista = true;
                await adb.Conectar(s.Direccion);
            }
            if (vista) (listos, sinPermiso) = await adb.Listar();
        }

        if (_grabador is not null || _ocupado) return;
        // Se cambia al final: mientras se busca, «Emparejar» sigue valiendo con la dirección anterior.
        _emparejarEn = emparejarEn;
        PonerDispositivos(listos);
        BotonGrabar.IsEnabled = true;
        BotonGrabar.Visibility = TextoBoton.Visibility = listos.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        PanelAjustes.Visibility = listos.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        PanelConexion.Visibility = listos.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        PanelCodigo.Visibility = _emparejarEn is null ? Visibility.Collapsed : Visibility.Visible;

        if (listos.Count > 0)
            Mostrar(Verde, listos.Count == 1 ? $"{listos[0].Nombre} lista" : "Elige qué grabar", "");
        else if (sinPermiso)
            Mostrar(Ambar, "Falta tu permiso", "Mira la tableta y acepta el aviso de depuración.");
        else if (_emparejarEn is not null)
            Mostrar(Ambar, "Lista para emparejar", "Escribe abajo el código que ves en la tableta. No cierres esa ventana hasta terminar.");
        else if (vista)
            Mostrar(Ambar, "¡Encontrada! Falta emparejarla",
                "En Depuración inalámbrica, toca «Vincular dispositivo con código de sincronización».\nSolo se hace una vez.");
        else
            Mostrar(Gris, "Buscando la tableta…",
                "En la tableta, entra en Opciones de desarrollador y activa Depuración inalámbrica.\nUsa el mismo wifi que esta PC, o conéctala por cable.");
    }

    private void PonerDispositivos(List<Dispositivo> listos)
    {
        var anterior = (Dispositivos.SelectedItem as Dispositivo)?.Id;
        if (!Dispositivos.Items.Cast<Dispositivo>().SequenceEqual(listos))
        {
            Dispositivos.ItemsSource = listos;
            Dispositivos.SelectedItem = listos.FirstOrDefault(d => d.Id == anterior) ?? listos.FirstOrDefault();
        }
        Dispositivos.Visibility = listos.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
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
            else Avisar("No se pudo emparejar. Cierra la ventana del código en la tableta, ábrela otra vez y usa el código nuevo.");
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
        if (_adb is null || Dispositivos.SelectedItem is not Dispositivo d) return;
        await (_sesion = Grabar(_adb, d));
    }

    private async Task Grabar(Adb adb, Dispositivo d)
    {
        var automatico = _ajustes.NombreAutomatico;
        var inicio = DateTime.Now;
        Grabador g;
        try
        {
            // Con nombre automático empieza como «Tableta …» y al terminar toma el de la app grabada.
            var archivo = automatico ? _ajustes.ArchivoAutomatico(null, inicio) : _ajustes.ArchivoNumerado();
            g = new Grabador(adb, d, archivo, _ajustes.Megabits, _ajustes.Sonido);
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
        PanelAjustes.Visibility = Dispositivos.Visibility = Visibility.Collapsed;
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
        PanelAjustes.Visibility = Visibility.Visible;
        PonerBoton("", "Grabar");
        BotonGrabar.IsEnabled = false; // Lo reactiva la siguiente comprobación si la tableta sigue ahí.
        Contador.Visibility = Visibility.Collapsed;
        Title = "Slate";
        Mostrar(Gris, "Comprobando la tableta…", "");
        MostrarDestino();
        MostrarResultado(g);
    }

    /// <summary>Mientras dura la grabación, cuenta cada pocos segundos qué app está abierta en la tableta.</summary>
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
            Mostrar(Rojo, "Grabando", "");
            Latir(true);
        }
        var t = _tiempo.Elapsed;
        var reloj = t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes:00}:{t.Seconds:00}";
        Contador.Text = reloj;
        TextoBoton.Text = $"Detener  ·  {Peso(tamano)}";
        Title = $"● {reloj} Slate";
        if (g.FalloSonido) Mostrar(Rojo, "Grabando sin sonido", "La tableta no dejó capturar el sonido; la imagen sí se está grabando.");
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
            Proximo.Text = $"Vacío, se pone solo: la app que grabes y la fecha, como «YouTube {DateTime.Now:yyyy-MM-dd HH-mm}».";
            return;
        }
        try { Proximo.Text = $"Se guardará como {Path.GetFileName(_ajustes.ArchivoNumerado())}"; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Proximo.Text = "No se puede leer esa carpeta."; }
    }

    private void Nombre_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_cargado) return;
        _ajustes.Nombre = Nombre.Text;
        MostrarDestino();
    }

    private void Calidad_Checked(object sender, RoutedEventArgs e)
    {
        _ajustes.Megabits = int.Parse((string)((RadioButton)sender).Tag);
        TextoCalidad.Text = _ajustes.Megabits switch
        {
            16 => "La mejor imagen. Unos 7 GB por hora.",
            8 => "Buena imagen y la mitad de espacio. Unos 3,6 GB por hora.",
            _ => "Para cuando el wifi va lento. Unos 1,8 GB por hora.",
        };
        Resumir();
    }

    private void Sonido_Click(object sender, RoutedEventArgs e)
    {
        _ajustes.Sonido = Sonido.IsChecked == true;
        Resumir();
    }

    private void Resumir()
    {
        var calidad = _ajustes.Megabits switch { 16 => "alta", 8 => "media", _ => "ligera" };
        Resumen.Text = $"Calidad {calidad}, {(_ajustes.Sonido ? "con" : "sin")} sonido";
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
