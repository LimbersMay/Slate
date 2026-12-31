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
    private List<Dispositivo> _listos = [];
    private List<Servicio> _anunciados = [];
    private readonly System.Collections.ObjectModel.ObservableCollection<Fila> _filas = [];
    private IReadOnlyDictionary<string, string> _modelos = new Dictionary<string, string>();
    private readonly HashSet<string> _rechazados = [];
    private string? _porEmparejar;
    private string? _ultimoVideo;
    private string? _recienOlvidado;
    private Dispositivo? _actual;
    /// <summary>Lo que se acaba de conectar a propósito: en cuanto esté listo, pasa a ser el que se graba.</summary>
    private string? _esperado;
    private bool _sinPermiso, _eligiendo;
    private bool _elegido;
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
        Lista.ItemsSource = _filas;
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
        var (listos, sinPermiso) = await adb.Listar(_ajustes.Olvidados);
        var anunciados = new List<Servicio>();

        if (listos.Count == 0 || _eligiendo)
        {
            // Cada equipo anuncia su IP y su puerto en la red; no hace falta escribirlos.
            anunciados = await adb.Anunciados();
            var modelos = await adb.Modelos(anunciados);
            if (_grabador is not null || _ocupado) return;
            (_sinPermiso, _anunciados, _modelos) = (sinPermiso, anunciados, modelos);
            PonerDispositivos(listos);
            PonerFilas();
            Pintar();
            // Solo se conectan solos los que ya se emparejaron; los demás esperan a que se elijan en la lista.
            var porConectar = anunciados.Where(s => s.Tipo.StartsWith("_adb-tls-connect")
                && Adb.Emparejado(s.Nombre) && !_ajustes.Olvidados.Any(s.EsDe)).ToList();
            foreach (var s in porConectar)
                if (await adb.Conectar(s.Direccion)) _rechazados.Remove(s.Nombre);
                else _rechazados.Add(s.Nombre);
            if (porConectar.Count > 0) (listos, sinPermiso) = await adb.Listar(_ajustes.Olvidados);
        }

        if (_grabador is not null || _ocupado) return;
        // Pudo olvidarse uno mientras se buscaba.
        listos.RemoveAll(d => d.PorWifi && _ajustes.Olvidados.Contains(d.Id));
        (_sinPermiso, _anunciados) = (sinPermiso, anunciados);
        foreach (var d in listos.Where(d => _ajustes.Conocidos.GetValueOrDefault(d.Id) != d.Nombre))
        {
            _ajustes.Conocidos[d.Id] = d.Nombre;
            _ajustes.Guardar();
        }
        PonerDispositivos(listos);
        if (_esperado is { } e && listos.FirstOrDefault(d => d.Id == e || e.StartsWith($"adb-{d.Id}-")) is { } nuevo) Usar(nuevo);
        PonerFilas();
        BotonGrabar.IsEnabled = true;
        Pintar();
    }

    /// <summary>Si ya elegiste uno en esta sesión, no se cambia solo; si no, se propone el último que usaste.</summary>
    private void PonerDispositivos(List<Dispositivo> listos)
    {
        _listos = listos;
        _actual = (_elegido ? listos.FirstOrDefault(d => d.Id == _actual?.Id) : null)
            ?? listos.FirstOrDefault(d => d.Id == _ajustes.UltimoEquipo) ?? listos.FirstOrDefault();
    }

    private void Usar(Dispositivo d)
    {
        _actual = d;
        _eligiendo = false;
        _esperado = null;
        Elegir(d);
    }

    private void Elegir(Dispositivo d)
    {
        _elegido = true;
        _ajustes.UltimoEquipo = d.Id;
        _ajustes.Guardar();
    }

    /// <summary>La lista para elegir: los conectados, los que se anuncian en el wifi y los conocidos que ahora no están.</summary>
    private void PonerFilas()
    {
        // Rehacer las filas a mitad de un clic lo perdería; se actualiza en la siguiente vuelta.
        if (Lista.IsMouseOver && System.Windows.Input.Mouse.LeftButton == System.Windows.Input.MouseButtonState.Pressed) return;

        var filas = _listos.Select(d => new Fila(d.Id, d.Nombre, d.PorWifi ? "Conectado por wifi" : "Conectado por cable",
            d == _actual ? "En uso" : "Usar") { Conectado = d, Id = d.PorWifi ? d.Id : null }).ToList();

        var grupos = _anunciados.Where(s => !_listos.Any(d => s.EsDe(d.Id))).GroupBy(s => s.Nombre).OrderBy(g => g.Key).ToList();
        var conCodigo = grupos.Where(g => g.Any(s => s.Tipo.StartsWith("_adb-tls-pairing"))).ToList();
        // Quien abre el código en un dispositivo ya lo está eligiendo.
        if (grupos.All(g => g.Key != _porEmparejar)) _porEmparejar = conCodigo.Count == 1 ? conCodigo[0].Key : null;
        foreach (var g in grupos)
        {
            var emparejado = Adb.Emparejado(g.Key) && !_rechazados.Contains(g.Key);
            var (id, nombre) = _ajustes.Conocidos.FirstOrDefault(c => g.First().EsDe(c.Key));
            var modelo = _modelos.GetValueOrDefault(g.Key, "");
            filas.Add(new Fila(g.Key, nombre ?? (modelo.Length > 0 ? modelo : "Dispositivo nuevo"),
                g.First().Direccion.Split(':')[0], emparejado ? "Conectar" : "Emparejar")
            {
                Direccion = emparejado ? g.FirstOrDefault(s => s.Tipo.StartsWith("_adb-tls-connect"))?.Direccion : null,
                Codigo = g.FirstOrDefault(s => s.Tipo.StartsWith("_adb-tls-pairing")),
                Id = id is not null && !_ajustes.Olvidados.Contains(id) ? id : null,
                Elegida = g.Key == _porEmparejar,
            });
        }

        filas.AddRange(_ajustes.Conocidos
            .Where(c => !_ajustes.Olvidados.Contains(c.Key) && _listos.All(d => d.Id != c.Key) && !grupos.Any(g => g.First().EsDe(c.Key)))
            .Select(c => new Fila(c.Key, c.Value, "No disponible ahora", "") { Id = c.Key }));

        // Solo se tocan las filas que cambian, para no perder el foco ni un clic en las demás.
        for (var i = 0; i < filas.Count; i++)
            if (i == _filas.Count) _filas.Add(filas[i]);
            else if (_filas[i] != filas[i]) _filas[i] = filas[i];
        while (_filas.Count > filas.Count) _filas.RemoveAt(_filas.Count - 1);
    }

    private Fila? FilaElegida => _filas.FirstOrDefault(f => f.Elegida);

    private async void Fila_Click(object sender, RoutedEventArgs e)
    {
        if (_adb is null || _ocupado || ((FrameworkElement)sender).DataContext is not Fila f) return;
        PanelResultado.Visibility = Visibility.Collapsed;
        if (f.Conectado is { } d)
        {
            Usar(d);
            Pintar();
            return;
        }
        if (f.Direccion is { } direccion)
        {
            _ocupado = true;
            try
            {
                Mostrar(Ambar, $"Conectando con {f.Titulo}…", "");
                if (await _adb.Conectar(direccion))
                {
                    Recordar(id => f.Clave.StartsWith($"adb-{id}-"));
                    _esperado = f.Clave;
                    return;
                }
                _rechazados.Add(f.Clave); // El dispositivo ya no reconoce esta PC: hay que emparejar otra vez.
            }
            catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException) { return; }
            finally { _ocupado = false; }
        }
        _porEmparejar = f.Clave;
        PonerFilas();
        Pintar();
        if (PanelCodigo.IsVisible) Codigo.Focus();
    }

    /// <summary>Deja en la ventana solo lo que toca: elegir un dispositivo, o grabar con el que ya está.</summary>
    private void Pintar()
    {
        static Visibility Si(bool v) => v ? Visibility.Visible : Visibility.Collapsed;
        var grabar = _actual is not null && !_eligiendo;

        BotonGrabar.Visibility = TextoBoton.Visibility = BotonCambiar.Visibility = Si(grabar);
        Pantalla.MinHeight = grabar ? 248 : 140; // Al elegir, el sitio es para la lista.
        PanelAjustes.Visibility = Si(grabar);
        PanelOpciones.Visibility = Si(grabar && Opciones.IsChecked == true);
        PanelConexion.Visibility = Si(!grabar);
        PanelCodigo.Visibility = Si(FilaElegida?.Codigo is not null);
        Lista.Visibility = Si(_filas.Count > 0);
        BotonVolver.Visibility = Si(_actual is not null);
        MostrarNotas();

        if (grabar)
        {
            Mostrar(Verde, $"{_actual!.Nombre} conectado", _sinPermiso ? "Acepta el aviso en el otro dispositivo." : "");
            return;
        }
        var (color, estado, ayuda) =
            _sinPermiso ? (Ambar, "Falta tu permiso", "Acepta el aviso en el dispositivo.")
            : FilaElegida is { Codigo: not null } ? (Ambar, "Listo para emparejar", "Escribe el código que ves en el dispositivo.")
            : FilaElegida is not null ? (Ambar, "Falta el código", "En Depuración inalámbrica del dispositivo, toca «Vincular dispositivo con código de sincronización».")
            : (Gris, "Buscando dispositivos…", "¿No aparece el tuyo? Enciende su pantalla y activa Depuración inalámbrica en este wifi, o conéctalo por cable.");
        Mostrar(color, estado, ayuda);
    }

    private void Cambiar_Dispositivo(object sender, RoutedEventArgs e)
    {
        _eligiendo = !_eligiendo;
        (_porEmparejar, _esperado) = (null, null);
        _anunciados = [];
        PanelResultado.Visibility = Visibility.Collapsed;
        PonerFilas();
        Pintar();
    }

    private void Mostrar(Brush color, string estado, string ayuda)
    {
        Punto.Fill = color;
        Estado.Text = estado;
        Ayuda.Text = ayuda;
        Ayuda.Visibility = ayuda.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Deja de conectarse solo a este dispositivo hasta que se elija en la lista o se empareje otra vez.</summary>
    private async void Olvidar_Click(object sender, RoutedEventArgs e)
    {
        if (_adb is null || ((FrameworkElement)sender).DataContext is not Fila { Id: { } id } f) return;
        _ajustes.Olvidados.Add(id);
        _ajustes.Guardar();
        PonerDispositivos(_listos.Where(d => d.Id != id).ToList());
        // Con otro conectado se queda en la lista; si no hay ninguno, al volver uno se pasa directamente a grabar.
        _eligiendo = _actual is not null;
        PonerFilas();
        Pintar();
        Avisar($"{f.Titulo} olvidado. Slate ya no se conectará solo a este dispositivo.");
        _recienOlvidado = id;
        BotonDeshacer.Visibility = Visibility.Visible;
        try { await _adb.Desconectar(id); }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException) { }
    }

    private void Deshacer_Click(object sender, RoutedEventArgs e)
    {
        if (_recienOlvidado is { } id) Recordar(o => o == id);
        PanelResultado.Visibility = Visibility.Collapsed;
        PonerFilas();
        Pintar();
    }

    private void Recordar(Predicate<string> cual)
    {
        if (_ajustes.Olvidados.RemoveAll(cual) > 0) _ajustes.Guardar();
    }

    private async void Emparejar_Click(object sender, RoutedEventArgs e)
    {
        var codigo = Codigo.Text.Replace(" ", "");
        if (_adb is null || FilaElegida is not { Codigo: { } servicio }) return;
        if (codigo.Length != 6 || !codigo.All(char.IsAsciiDigit)) { Avisar("El código tiene 6 dígitos."); return; }
        await Ocupar(BotonEmparejar, "Emparejando…", async () =>
        {
            if (await _adb.Emparejar(servicio.Direccion, codigo))
            {
                Recordar(servicio.EsDe);
                _rechazados.Remove(servicio.Nombre);
                _porEmparejar = null;
                _esperado = servicio.Nombre;
                Codigo.Clear();
                PanelResultado.Visibility = Visibility.Collapsed;
            }
            else Avisar("No se pudo emparejar. Cierra la ventana del código en el dispositivo, ábrela otra vez y usa el código nuevo.");
        });
    }

    private async void Conectar_Click(object sender, RoutedEventArgs e)
    {
        var direccion = Direccion.Text.Trim();
        if (_adb is null || direccion.Length == 0) return;
        await Ocupar(BotonConectar, "Conectando…", async () =>
        {
            if (await _adb.Conectar(direccion))
            {
                if (await _adb.Consultar(direccion) is { } d)
                {
                    Recordar(o => o == d.Id);
                    _esperado = d.Id;
                }
                PanelResultado.Visibility = Visibility.Collapsed;
            }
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
        if (_adb is null || _actual is not { } d) return;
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
        _eligiendo = false;
        PanelAjustes.Visibility = PanelOpciones.Visibility = PanelConexion.Visibility =
            BotonCambiar.Visibility = Visibility.Collapsed;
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
            Mostrar(Rojo, $"Grabando {_actual?.Nombre}", "");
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
        BotonDeshacer.Visibility = Visibility.Collapsed;
        BotonesResultado.Visibility = PanelResultado.Visibility = Visibility.Visible;
    }

    private void Avisar(string texto)
    {
        Resultado.Text = texto;
        BotonesResultado.Visibility = BotonDeshacer.Visibility = Visibility.Collapsed;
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
        var real = _actual?.Admite(pedido) ?? pedido;
        Nota(TextoSonido, real == pedido
            ? pedido switch
            {
                ModoSonido.GrabarYOir => "Se graba en la PC y se sigue oyendo en el dispositivo.",
                ModoSonido.SoloGrabar => "Se graba en la PC y el dispositivo queda en silencio.",
                _ => "El video no tendrá sonido.",
            }
            : real == ModoSonido.SinSonido ? $"{_actual!.Nombre} necesita Android 11 para grabar el sonido."
            : $"{_actual!.Nombre} necesita Android 13 para duplicar: se grabará, pero quedará en silencio.");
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
