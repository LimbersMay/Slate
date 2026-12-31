# Slate

App de Windows para grabar la pantalla de una tableta o un teléfono Android con un botón. Por dentro usa
[scrcpy](https://github.com/Genymobile/scrcpy); la app encuentra el equipo, lo conecta, pone nombre al video y lo
cierra bien al terminar.

## Uso

1. En el equipo, activa **Depuración inalámbrica** (o conéctalo por cable). Debe usar el mismo wifi que la PC.
2. Abre **Slate** y espera a que diga que está conectado.
3. Pulsa el bloque coral para grabar y otra vez para detener.

La primera vez hay que emparejarlo: elígelo en la lista y, en su Depuración inalámbrica, toca «Vincular dispositivo con
código de sincronización» y escribe el código en la app; al sexto dígito se empareja solo. Para pasar a otro, usa **Cambiar**. Se graba uno
cada vez.

La lista muestra los conectados, los que hay en el wifi y los ya conocidos. Con la pantalla apagada no se anuncian, así
que salen como no disponibles.
Slate solo se conecta por su cuenta a los ya emparejados con esta PC; con **Olvidar** deja de hacerlo hasta que se elijan
en la lista. El permiso de la PC lo guarda el dispositivo: para quitarlo del todo, elimínala allí, en
Depuración inalámbrica.

Los videos nunca se sobrescriben. Sin nombre escrito, llevan el de la app que más tiempo estuvo abierta y la fecha
(`YouTube 2026-12-30 23-45.mkv`); con nombre, van numerados (`yango_01.mkv`).

### Opciones

- **Sonido:** duplicado, que se graba y se sigue oyendo en el equipo (Android 13); solo en la PC, que lo deja en silencio
  (Android 11); o sin sonido.
- **Calidad:** 16, 8 o 4 Mb/s. **Fluidez:** hasta 60 o 30 fps. **Resolución:** 1920 o la original.
- **Formato:** MKV, que conserva lo grabado si la PC se apaga, o MP4, más fácil de editar.
- **Toques:** muestra en el video dónde se toca la pantalla.

El video se graba en H.265, así que el equipo tiene que admitirlo.

## Instalar o actualizar

Requiere el SDK de .NET 10 y scrcpy (`winget install Genymobile.scrcpy`).

    pwsh .\instalar.ps1

## Código

- `Adb.cs`: busca scrcpy y adb, encuentra los equipos en la red, los conecta y los empareja.
- `Grabador.cs`: lanza scrcpy sin ventana y lo detiene con Ctrl+C.
- `Ajustes.cs`: preferencias (`%APPDATA%\Slate\ajustes.json`) y nombre del siguiente video.
- `MainWindow.xaml` y `.cs`: la ventana.
- `Estilos.xaml` y `Tema.cs`: el aspecto de los controles y los colores, claros u oscuros según Windows.
- `docs/design`: las rondas de propuestas de icono e interfaz.
