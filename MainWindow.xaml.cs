using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Path = System.IO.Path;

namespace Slate;

public partial class MainWindow : Window
{
    private readonly Ajustes _ajustes = Ajustes.Cargar();
    private readonly DispatcherTimer _reloj = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly Stopwatch _tiempo = new();
    private readonly bool _cargado;
    private Adb? _adb;
    private Grabador? _grabador;
    private Task _sesion = Task.CompletedTask;
    private List<Dispositivo> _listos = [];
    private List<Servicio> _anunciados = [];
    private List<Fila> _filas = [];
    /// <summary>Las filas que van antes y después de la que se está emparejando.</summary>
    private readonly ObservableCollection<Fila> _antes = [], _despues = [];
    private IReadOnlyDictionary<string, string> _modelos = new Dictionary<string, string>();
    private readonly HashSet<string> _rechazados = [];
    private string? _porEmparejar;
    /// <summary>El que se dejó de emparejar a mano: no se vuelve a proponer solo.</summary>
    private string? _descartado;
    private string? _ultimoVideo;
    /// <summary>Cómo se llamará el video, y la app que se está grabando ahora si se conoce su nombre.</summary>
    private string _destino = "", _appAhora = "";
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
        Tema.Seguir(this);
        Textos.Poner(_ajustes.Idioma!);
        InitializeComponent();
        for (var i = 0; i < 6; i++) Casillas.Children.Add(NuevaCasilla());
        Idioma.ItemsSource = new Opcion[] { new("es", "Español", ""), new("en", "English", "") };
        Marcar(Idioma, _ajustes.Idioma!);
        Nombre.Text = _ajustes.Nombre;
        Marcar(GrupoSonido, _ajustes.Audio);
        LlenarMenus();
        Marcar(GrupoFormato, _ajustes.Formato);
        Toques.IsChecked = _ajustes.Toques;
        _cargado = true;
        Lista.ItemsSource = _antes;
        ListaDespues.ItemsSource = _despues;
        MostrarDestino();
        MostrarNotas();
        // En pantallas bajas encoge; lo absorben el bloque de grabar o la lista.
        Contenido.Height = Math.Min(Contenido.Height, SystemParameters.WorkArea.Height - 40);
        Pintar();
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
            Vacio("Rojo", Textos.De("FaltaScrcpy"), Textos.De("FaltaScrcpyAyuda"));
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
                    Vacio("Rojo", Textos.De("NoBusca"), e.Message);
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
        if (Codigo.Text.Length == 6) await Emparejar(); // Se escribió antes de que el dispositivo anunciara el código.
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
        if (PanelLista.IsMouseOver && Mouse.LeftButton == MouseButtonState.Pressed) return;

        var filas = _listos.Select(d => new Fila(d.Id, d.Nombre, Textos.De(d.PorWifi ? "Wifi" : "Cable"),
            Textos.De(d == _actual ? "EnUso" : "Usar")) { Conectado = d, EnUso = d == _actual, Id = d.PorWifi ? d.Id : null }).ToList();

        var grupos = _anunciados.Where(s => !_listos.Any(d => s.EsDe(d.Id))).GroupBy(s => s.Nombre).OrderBy(g => g.Key).ToList();
        var conCodigo = grupos.Where(g => g.Any(s => s.Tipo.StartsWith("_adb-tls-pairing"))).ToList();
        // Quien abre el código en un dispositivo ya lo está eligiendo.
        if (grupos.All(g => g.Key != _porEmparejar))
            _porEmparejar = conCodigo.Count == 1 && conCodigo[0].Key != _descartado ? conCodigo[0].Key : null;
        foreach (var g in grupos)
        {
            var emparejado = Adb.Emparejado(g.Key) && !_rechazados.Contains(g.Key);
            var (id, nombre) = _ajustes.Conocidos.FirstOrDefault(c => g.First().EsDe(c.Key));
            var modelo = _modelos.GetValueOrDefault(g.Key, "");
            filas.Add(new Fila(g.Key, nombre ?? (modelo.Length > 0 ? modelo : Textos.De("DispositivoNuevo")),
                g.First().Direccion.Split(':')[0], Textos.De(emparejado ? "Conectar" : "Emparejar"))
            {
                Direccion = emparejado ? g.FirstOrDefault(s => s.Tipo.StartsWith("_adb-tls-connect"))?.Direccion : null,
                Codigo = g.FirstOrDefault(s => s.Tipo.StartsWith("_adb-tls-pairing")),
                Id = id is not null && !_ajustes.Olvidados.Contains(id) ? id : null,
                Elegida = g.Key == _porEmparejar,
            });
        }

        filas.AddRange(_ajustes.Conocidos
            .Where(c => !_ajustes.Olvidados.Contains(c.Key) && _listos.All(d => d.Id != c.Key) && !grupos.Any(g => g.First().EsDe(c.Key)))
            .Select(c => new Fila(c.Key, c.Value, Textos.De("NoDisponible"), "") { Id = c.Key }));

        _filas = filas;
        var elegida = filas.FindIndex(f => f.Elegida);
        Igualar(_antes, elegida < 0 ? filas : filas[..elegida]);
        Igualar(_despues, elegida < 0 ? [] : filas[(elegida + 1)..]);
    }

    /// <summary>Solo toca las filas que cambian, para no perder el foco ni un clic en las demás.</summary>
    private static void Igualar(ObservableCollection<Fila> actuales, List<Fila> nuevas)
    {
        for (var i = 0; i < nuevas.Count; i++)
            if (i == actuales.Count) actuales.Add(nuevas[i]);
            else if (actuales[i] != nuevas[i]) actuales[i] = nuevas[i];
        while (actuales.Count > nuevas.Count) actuales.RemoveAt(actuales.Count - 1);
    }

    private Fila? FilaElegida => _filas.FirstOrDefault(f => f.Elegida);

    private async void Fila_Click(object sender, RoutedEventArgs e)
    {
        if (_adb is null || _ocupado || ((FrameworkElement)sender).DataContext is not Fila f) return;
        QuitarAviso();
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
                Mostrar("Ambar", Textos.De("ConectandoCon", f.Titulo));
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
        (_porEmparejar, _descartado) = (f.Clave, null);
        Codigo.Clear();
        PonerFilas();
        Pintar();
        PanelCodigo.UpdateLayout();
        PanelCodigo.BringIntoView();
        Codigo.Focus();
    }

    private void Cancelar_Click(object sender, RoutedEventArgs e)
    {
        (_descartado, _porEmparejar) = (_porEmparejar, null);
        PonerFilas();
        Pintar();
    }

    private static Visibility Si(bool v) => v ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Deja en la ventana solo lo que toca: elegir un dispositivo, grabar, o detener.</summary>
    private void Pintar()
    {
        var grabando = _grabador is not null;
        var grabar = grabando || (_actual is not null && !_eligiendo);

        BotonGrabar.Visibility = Si(grabar);
        BotonCambiar.Visibility = PanelAjustes.Visibility = Si(grabar && !grabando);
        BotonVolver.Visibility = Si(!grabar && _actual is not null);
        PanelLista.Visibility = PanelIp.Visibility = Si(!grabar);
        PanelVacio.Visibility = Si(_filas.Count == 0);
        PanelCodigo.Visibility = Si(FilaElegida is not null);
        if (FilaElegida is { } elegida) TextoEmparejar.Text = elegida.Titulo;
        else if (Codigo.Text.Length > 0) Codigo.Clear();
        else NotaCodigo("");
        MostrarNotas();
        PintarBoton();
        if (grabando) return;

        Latir(!grabar && _filas.Count == 0);
        if (grabar) { Mostrar("Verde", Textos.De("Conectado", _actual!.Nombre)); return; }

        if (_sinPermiso) Mostrar("Ambar", Textos.De("FaltaPermiso"));
        else if (FilaElegida is not null) Mostrar("Ambar", Textos.De("FaltaCodigo"));
        else if (_filas.Count > 0) Mostrar("Gris", Textos.De("Elige"));
        else Mostrar("Gris", Textos.De("Buscando"));
        TituloVacio.Text = Textos.De(_sinPermiso ? "Acepta" : "Enciende");
        TextoVacio.Text = _sinPermiso ? "" : Textos.De("EnciendeAyuda");
        Ayuda.Text = Textos.De(_sinPermiso ? "Acepta" : "NoAparece");
        Ayuda.Visibility = Si(_filas.Count > 0 && FilaElegida is null);
    }

    /// <summary>Lo que dice el bloque de grabar en cada momento.</summary>
    private void PintarBoton()
    {
        var grabando = _grabador is not null;
        var guardando = _grabador is { DetenidaPorUsuario: true } || (grabando && !BotonGrabar.IsEnabled);
        var corto = !grabando && PanelResultado.Visibility == Visibility.Visible;

        Contador.Visibility = TextoPeso.Visibility = Si(grabando && !guardando);
        TextoPulsa.Visibility = Si(grabando && !guardando);
        TextoPulsa.Text = Textos.De(_grabador?.FalloSonido == true ? "DetenerSinSonido" : "Detener");
        TextoBoton.Visibility = Si(!grabando || guardando);
        TextoBoton.FontSize = corto || guardando ? 38 : 54;
        TextoBoton.Text = Textos.De(guardando ? "Guardando" : corto && BotonesResultado.Visibility == Visibility.Visible ? "GrabarOtro" : "Grabar");
        Proximo.Visibility = Si(!corto);
        Proximo.Text = !grabando ? _destino
            : !_ajustes.NombreAutomatico ? Path.GetFileName(_grabador!.Archivo)
            : _appAhora;
        System.Windows.Automation.AutomationProperties.SetName(BotonGrabar, Textos.De(guardando ? "Guardando" : grabando ? "Detener" : "Grabar"));
        System.Windows.Automation.AutomationProperties.SetHelpText(BotonGrabar, Proximo.Text);
    }

    private void Cambiar_Dispositivo(object sender, RoutedEventArgs e)
    {
        _eligiendo = !_eligiendo;
        (_porEmparejar, _descartado, _esperado) = (null, null, null);
        _anunciados = [];
        QuitarAviso();
        PonerFilas();
        Pintar();
    }

    private void Mostrar(string color, string estado)
    {
        Punto.SetResourceReference(Shape.FillProperty, color);
        Estado.Text = estado;
    }

    /// <summary>Ocupa el sitio de la lista con un mensaje, cuando ni siquiera se puede buscar.</summary>
    private void Vacio(string color, string estado, string texto)
    {
        (_listos, _anunciados, _actual) = ([], [], null);
        _filas = [];
        Igualar(_antes, []);
        Igualar(_despues, []);
        Pintar();
        Latir(false);
        Mostrar(color, estado);
        (TituloVacio.Text, TextoVacio.Text) = (estado, texto);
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
        Avisar(Textos.De("Olvidado", f.Titulo));
        _recienOlvidado = id;
        BotonDeshacer.Visibility = Visibility.Visible;
        try { await _adb.Desconectar(id); }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException) { }
    }

    private void Deshacer_Click(object sender, RoutedEventArgs e)
    {
        if (_recienOlvidado is { } id) Recordar(o => o == id);
        QuitarAviso();
        PonerFilas();
        Pintar();
    }

    private void Recordar(Predicate<string> cual)
    {
        if (_ajustes.Olvidados.RemoveAll(cual) > 0) _ajustes.Guardar();
    }

    private static Border NuevaCasilla()
    {
        var texto = new TextBlock { FontSize = 24, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        texto.SetResourceReference(TextBlock.FontFamilyProperty, "LetraGrande");
        var casilla = new Border { CornerRadius = new CornerRadius(6), Margin = new Thickness(3, 0, 3, 0), BorderThickness = new Thickness(2), Child = texto };
        casilla.SetResourceReference(Border.BackgroundProperty, "Celda2");
        casilla.SetResourceReference(Border.BorderBrushProperty, "Celda2");
        return casilla;
    }

    private void PintarCasillas()
    {
        for (var i = 0; i < 6; i++)
        {
            var casilla = (Border)Casillas.Children[i];
            ((TextBlock)casilla.Child).Text = i < Codigo.Text.Length ? Codigo.Text[i].ToString() : "";
            casilla.SetResourceReference(Border.BorderBrushProperty,
                Codigo.IsKeyboardFocused && i == Math.Min(Codigo.Text.Length, 5) ? "Texto" : "Celda2");
        }
    }

    private void Codigo_Foco(object sender, KeyboardFocusChangedEventArgs e) => PintarCasillas();

    /// <summary>Al completar los seis dígitos se empareja, sin pulsar nada más.</summary>
    private async void Codigo_TextChanged(object sender, TextChangedEventArgs e)
    {
        var digitos = string.Concat(Codigo.Text.Where(char.IsAsciiDigit).Take(6));
        if (digitos != Codigo.Text)
        {
            Codigo.Text = digitos; // Vuelve a entrar aquí con el texto ya limpio.
            Codigo.CaretIndex = digitos.Length;
            return;
        }
        PintarCasillas();
        if (digitos.Length is > 0 and < 6) NotaCodigo("");
        if (digitos.Length == 6) await Emparejar();
    }

    private void NotaCodigo(string texto, bool error = false)
    {
        TextoCodigo.Text = texto;
        TextoCodigo.Visibility = Si(texto.Length > 0);
        TextoCodigo.SetResourceReference(TextBlock.ForegroundProperty, error ? "Rojo" : "Texto");
    }

    private async Task Emparejar()
    {
        var codigo = Codigo.Text;
        if (_adb is null || _ocupado || codigo.Length != 6) return;
        if (FilaElegida is not { Codigo: { } servicio })
        {
            NotaCodigo(Textos.De("EsperandoCodigo"));
            return;
        }
        (_ocupado, Codigo.IsReadOnly) = (true, true);
        NotaCodigo(Textos.De("Emparejando"));
        var bien = false;
        try { bien = await _adb.Emparejar(servicio.Direccion, codigo); }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException) { }
        finally { (_ocupado, Codigo.IsReadOnly) = (false, false); }

        Codigo.Clear();
        if (!bien)
        {
            NotaCodigo(Textos.De("CodigoMal"), true);
            return;
        }
        Recordar(servicio.EsDe);
        _rechazados.Remove(servicio.Nombre);
        _porEmparejar = null;
        _esperado = servicio.Nombre;
        QuitarAviso();
        PonerFilas();
        Pintar();
        Mostrar("Ambar", Textos.De("Emparejado"));
    }

    private void Ip_Click(object sender, RoutedEventArgs e)
    {
        CampoIp.Visibility = Si(CampoIp.Visibility != Visibility.Visible);
        if (CampoIp.Visibility == Visibility.Visible) Direccion.Focus();
    }

    private async void Conectar_Click(object sender, RoutedEventArgs e)
    {
        var direccion = Direccion.Text.Trim();
        if (_adb is null || direccion.Length == 0) return;
        await Ocupar(BotonConectar, Textos.De("Conectando"), async () =>
        {
            if (await _adb.Conectar(direccion))
            {
                if (await _adb.Consultar(direccion) is { } d)
                {
                    Recordar(o => o == d.Id);
                    _esperado = d.Id;
                }
                QuitarAviso();
            }
            else Avisar(Textos.De("NoConecta", direccion));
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
            Avisar(Textos.De("NoEmpieza", ex.Message));
            return;
        }

        _grabador = g;
        _ajustes.Guardar();
        _tiempo.Reset();
        QuitarAviso();
        _eligiendo = false;
        _appAhora = "";
        Contador.Text = "00:00";
        TextoPeso.Text = "";
        Pintar();
        Latir(false);
        Mostrar("Ambar", Textos.De("Preparando"));
        _reloj.Start();

        var apps = new Dictionary<string, int>();
        if (automatico) _ = AnotarApps(adb, d, g, apps);
        await g.Fin;

        _reloj.Stop();
        _tiempo.Stop();
        if (automatico && apps.Count > 0 && g.Tamano() > 0)
        {
            BotonGrabar.IsEnabled = false;
            PintarBoton();
            if (await NombreDeApp(adb, d, apps.MaxBy(a => a.Value).Key) is { } app)
                g.Renombrar(_ajustes.ArchivoAutomatico(app, inicio));
        }
        _grabador = null;
        BotonGrabar.IsEnabled = false; // Lo reactiva la siguiente comprobación si el equipo sigue ahí.
        Title = "Slate";
        Pintar();
        Mostrar("Gris", Textos.De("Comprobando"));
        MostrarDestino();
        MostrarResultado(g);
    }

    /// <summary>Mientras dura la grabación, cuenta cada pocos segundos qué app está abierta en el equipo.</summary>
    private async Task AnotarApps(Adb adb, Dispositivo d, Grabador g, Dictionary<string, int> apps)
    {
        while (!g.Fin.IsCompleted)
        {
            try
            {
                if (await adb.AppAbierta(d) is { } app)
                {
                    apps[app] = apps.GetValueOrDefault(app) + 1;
                    _appAhora = _ajustes.Apps.GetValueOrDefault(app, "");
                    PintarBoton();
                }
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
        PintarBoton();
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
            Mostrar("Coral", Textos.De("Grabando", _actual?.Nombre));
        }
        var t = _tiempo.Elapsed;
        var reloj = t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes:00}:{t.Seconds:00}";
        Contador.Text = reloj;
        TextoPeso.Text = Textos.Peso(tamano);
        Title = $"● {reloj} Slate";
        if (g.FalloSonido) { Mostrar("Rojo", Textos.De("GrabandoSinSonido")); PintarBoton(); }
    }

    /// <summary>Con el bloque enfocado, un espacio escrito sin querer cortaría la grabación. Con Intro sí se detiene.</summary>
    private void Grabar_Tecla(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && _grabador is not null) e.Handled = true;
    }

    /// <summary>El punto late mientras busca, salvo que Windows tenga las animaciones apagadas.</summary>
    private void Latir(bool si)
    {
        if (si == Punto.HasAnimatedProperties) return;
        Punto.BeginAnimation(OpacityProperty, si && SystemParameters.ClientAreaAnimation
            ? new DoubleAnimation(1, 0.25, TimeSpan.FromSeconds(0.9)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever }
            : null);
    }

    private void MostrarResultado(Grabador g)
    {
        var tamano = g.Tamano();
        if (tamano == 0)
        {
            Avisar(g.DetenidaPorUsuario
                ? Textos.De("SinVideo")
                : Textos.De("NoGraba", g.UltimoError));
            return;
        }
        _ultimoVideo = g.Archivo;
        var t = _tiempo.Elapsed;
        var nombre = Path.GetFileName(g.Archivo);
        var datos = Textos.De("Duracion", (int)t.TotalMinutes, t.Seconds, Textos.Peso(tamano));
        var sinSonido = g.FalloSonido ? Textos.De("QuedoSinSonido") : "";
        var cortada = Textos.De("Cortado");
        BotonDeshacer.Visibility = Visibility.Collapsed;
        BotonesResultado.Visibility = Visibility.Visible;
        PonerResultado(nombre, g.DetenidaPorUsuario ? datos + sinSonido : $"{cortada} {datos}{sinSonido}",
            $"{(g.DetenidaPorUsuario ? Textos.De("Guardado") : cortada)} {nombre} ({datos}){sinSonido}");
    }

    private void Avisar(string texto)
    {
        BotonesResultado.Visibility = BotonDeshacer.Visibility = Visibility.Collapsed;
        PonerResultado("", texto, texto);
    }

    /// <summary>El aviso de abajo: un título en negrita, su detalle y lo que leen los lectores de pantalla.</summary>
    private void PonerResultado(string titulo, string detalle, string leido)
    {
        Resultado.Inlines.Clear();
        if (titulo.Length > 0)
        {
            Resultado.Inlines.Add(new Run(titulo) { FontWeight = FontWeights.SemiBold });
            Resultado.Inlines.Add(new LineBreak());
        }
        Resultado.Inlines.Add(new Run(detalle));
        System.Windows.Automation.AutomationProperties.SetName(Resultado, leido);
        PanelResultado.Visibility = Visibility.Visible;
        PintarBoton();
    }

    private void QuitarAviso()
    {
        PanelResultado.Visibility = Visibility.Collapsed;
        PintarBoton();
    }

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
        try
        {
            _destino = _ajustes.NombreAutomatico ? "" : Path.GetFileName(_ajustes.ArchivoNumerado());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _destino = Textos.De("CarpetaMal"); }
        PintarBoton();
    }

    private void Nombre_TextChanged(object sender, TextChangedEventArgs e)
    {
        NombreVacio.Visibility = Nombre.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!_cargado) return;
        _ajustes.Nombre = Nombre.Text;
        MostrarDestino();
    }

    private sealed record Opcion(string Valor, string Texto, string Nota)
    {
        public override string ToString() => Texto;
    }

    private static void Marcar(Panel grupo, object valor)
    {
        var opciones = grupo.Children.Cast<RadioButton>().ToList();
        (opciones.FirstOrDefault(o => (string)o.Tag == valor.ToString()) ?? opciones[0]).IsChecked = true;
    }

    private void LlenarMenus()
    {
        Opcion Tamano(string valor, string nombre, double gigas) => new(valor, Textos.De(nombre), Textos.De("PorHora", gigas));
        Calidad.ItemsSource = new[] { Tamano("16", "Alta", 7), Tamano("8", "Media", 3.6), Tamano("4", "Ligera", 1.8) };
        Fluidez.ItemsSource = new Opcion[] { new("60", "60 fps", ""), new("30", "30 fps", "") };
        Resolucion.ItemsSource = new Opcion[] { new("1920", "1920", ""), new("0", Textos.De("Original"), "") };
        Marcar(Calidad, _ajustes.Megabits);
        Marcar(Fluidez, _ajustes.Fps);
        Marcar(Resolucion, _ajustes.Resolucion);
    }

    private static void Marcar(ComboBox menu, object valor)
    {
        var opciones = menu.Items.Cast<Opcion>().ToList();
        menu.SelectedItem = opciones.FirstOrDefault(o => o.Valor == valor.ToString()) ?? opciones[0];
    }

    private void Segmento_Checked(object sender, RoutedEventArgs e)
    {
        var opcion = (RadioButton)sender;
        if (opcion.GroupName == "Sonido") _ajustes.Audio = Enum.Parse<ModoSonido>((string)opcion.Tag);
        else _ajustes.Formato = (string)opcion.Tag;
        AlCambiarOpcion();
    }

    private void Menu_Cambio(object sender, SelectionChangedEventArgs e)
    {
        if (((ComboBox)sender).SelectedItem is not Opcion elegida) return; // Al rellenar los menús se vacían un momento.
        var valor = int.Parse(elegida.Valor);
        if (sender == Calidad) _ajustes.Megabits = valor;
        else if (sender == Fluidez) _ajustes.Fps = valor;
        else _ajustes.Resolucion = valor;
        AlCambiarOpcion();
    }

    private void Idioma_Cambio(object sender, SelectionChangedEventArgs e)
    {
        if (!_cargado) return;
        _ajustes.Idioma = ((Opcion)Idioma.SelectedItem).Valor;
        _ajustes.Guardar();
        Textos.Poner(_ajustes.Idioma);
        LlenarMenus();
        QuitarAviso();
        PonerFilas();
        MostrarDestino();
        Pintar();
    }

    private void AlCambiarOpcion()
    {
        if (!_cargado) return;
        MostrarDestino();
        MostrarNotas();
    }

    private void Toques_Cambio(object sender, RoutedEventArgs e) => _ajustes.Toques = Toques.IsChecked == true;

    private void Mas_Click(object sender, RoutedEventArgs e)
    {
        var archivo = PaginaArchivo.Visibility != Visibility.Visible;
        PaginaArchivo.Visibility = Si(archivo);
        PaginaImagen.Visibility = Si(!archivo);
        BotonMas.SetResourceReference(ContentProperty, archivo ? "T.MenosOpciones" : "T.MasOpciones");
    }

    /// <summary>Solo avisa de lo que este dispositivo no permite, o de lo que se puede perder.</summary>
    private void MostrarNotas()
    {
        static void Nota(TextBlock donde, string texto)
        {
            donde.Text = texto;
            donde.Visibility = Si(texto.Length > 0);
        }

        var pedido = _ajustes.Audio;
        var real = _actual?.Admite(pedido) ?? pedido;
        Nota(TextoSonido, real == pedido ? ""
            : real == ModoSonido.SinSonido ? Textos.De("PideAndroid11")
            : Textos.De("PideAndroid13"));
        Nota(TextoFormato, _ajustes.Formato == "mp4" ? Textos.De("Mp4Aviso") : "");
    }

    private void Cambiar_Click(object sender, RoutedEventArgs e)
    {
        var dialogo = new OpenFolderDialog { Title = Textos.De("CarpetaTitulo") };
        if (Directory.Exists(_ajustes.Carpeta)) dialogo.InitialDirectory = _ajustes.Carpeta;
        if (dialogo.ShowDialog(this) != true) return;
        _ajustes.Carpeta = dialogo.FolderName;
        _ajustes.Guardar();
        MostrarDestino();
    }

    private void Ver_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(_ultimoVideo!) { UseShellExecute = true }); }
        catch (Win32Exception ex) { Avisar(Textos.De("NoAbre", ex.Message)); }
    }

    private void Abrir_Click(object sender, RoutedEventArgs e) =>
        Process.Start("explorer.exe", $"/select,\"{_ultimoVideo}\"");
}
