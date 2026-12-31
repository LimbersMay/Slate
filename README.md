# Slate

App de Windows para grabar la pantalla de una tableta Android con un botón. Por dentro usa
[scrcpy](https://github.com/Genymobile/scrcpy); la app encuentra la tableta, la conecta, pone nombre al video y lo
cierra bien al terminar.

## Uso

1. En la tableta, activa **Depuración inalámbrica** (o conéctala por cable). Debe usar el mismo wifi que la PC.
2. Abre **Slate** y espera a que diga que está lista.
3. Pulsa el botón rojo para grabar y otra vez para detener.

La primera vez en cada PC pide emparejar: en Depuración inalámbrica, toca «Vincular dispositivo con código de
sincronización» y escribe el código en la app.

Los videos se guardan en `Videos\Tableta` y nunca se sobrescriben. Sin nombre escrito, llevan el de la app que más
tiempo estuvo abierta y la fecha (`YouTube 2026-12-30 23-45.mkv`); con nombre, van numerados (`yango_01.mkv`).

## Instalar o actualizar

Requiere el SDK de .NET 10 y scrcpy (`winget install Genymobile.scrcpy`).

    pwsh .\instalar.ps1

## Código

- `Adb.cs`: busca scrcpy y adb, encuentra la tableta en la red, la conecta y la empareja.
- `Grabador.cs`: lanza scrcpy sin ventana y lo detiene con Ctrl+C.
- `Ajustes.cs`: preferencias (`%APPDATA%\Slate\ajustes.json`) y nombre del siguiente video.
- `MainWindow.xaml` y `.cs`: la ventana.
