<p align="center"><img src="icono.svg" alt="" width="96"></p>

<h1 align="center">Slate</h1>

<p align="center">
  Una app simple y minimalista para grabar en tu PC la pantalla de tu teléfono Android.
</p>

<p align="center"><a href="README.md">English</a> · <b>Español</b></p>

<p align="center">
  <a href="https://github.com/LimbersMay/Slate/releases/latest"><img src="https://img.shields.io/github/v/release/LimbersMay/Slate?style=flat-square" alt="Release"></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/LimbersMay/Slate?style=flat-square" alt="Licencia"></a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-blue?style=flat-square" alt="Windows 10 | 11">
  <img src="https://img.shields.io/badge/.NET-10-512BD4?style=flat-square" alt=".NET 10">
</p>

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/slate-es-dark.png">
    <img src="docs/images/slate-es-light.png" alt="Slate en tres pasos: listo para grabar, grabando y emparejando un dispositivo nuevo" width="900">
  </picture>
</p>

## Por qué Slate

Grabar el teléfono desde la PC suele significar buscar su IP y su puerto, escribir un comando largo y pensar un nombre para el archivo, cada vez. Slate convierte todo eso en un botón.

Hace una sola cosa: grabar. No es un espejo de pantalla, un control remoto ni un editor de video. La abres, pulsas **Grabar** y el video queda en tu PC con un nombre que reconocerás.

De grabar se encarga [scrcpy](https://github.com/Genymobile/scrcpy), una herramienta de código abierto. Slate se ocupa de todo lo demás.

## Características

- **Un solo botón.** Pulsa el bloque coral para grabar y otra vez para detener.
- **Se conecta solo.** Encuentra por wifi los dispositivos que ya emparejaste, aunque cambie su puerto. También funciona por USB.
- **Nombres con sentido.** Cada video lleva el nombre de la app que grabaste y la fecha: `YouTube 2026-12-30 23-45.mkv`. Nunca se sobrescribe nada.
- **El sonido, como quieras.** Grábalo y síguelo oyendo en el dispositivo, grábalo solo en la PC o déjalo fuera.
- **Varios dispositivos.** Cambia entre ellos desde una lista. Se graba uno cada vez.
- **Español e inglés**, con tema claro y oscuro según Windows.

## Requisitos

- Windows 10 u 11 de 64 bits.
- [scrcpy](https://github.com/Genymobile/scrcpy), que es quien graba.
- Un dispositivo Android que pueda codificar en H.265. Emparejar por wifi pide Android 11 o posterior; los anteriores pueden usar un cable USB.

| Versión de Android | Sonido |
| --- | --- |
| 13 o posterior | Se graba y puedes seguir oyéndolo en el dispositivo |
| 11 y 12 | Se graba, pero el dispositivo queda en silencio |
| 10 o anterior | No disponible |

## Instalación

1. Instala scrcpy desde una terminal:

   ```sh
   winget install Genymobile.scrcpy
   ```

2. Descarga `Slate-<versión>-win-x64.exe` de la [última versión](https://github.com/LimbersMay/Slate/releases/latest) y ábrelo. No hay que instalar nada más.

El ejecutable no está firmado, así que Windows SmartScreen puede avisarte la primera vez. Para comprobar la descarga, compara su hash con el de `SHA256SUMS.txt`, en la misma versión:

```powershell
Get-FileHash .\Slate-1.0.0-win-x64.exe
```

## Uso

### Conectar un dispositivo por primera vez

1. En el dispositivo, activa las [Opciones de desarrollador](https://developer.android.com/studio/debug/dev-options?hl=es-419) y luego la **Depuración inalámbrica**. Debe estar en el mismo wifi que la PC.
2. Abre Slate y elige tu dispositivo en la lista.
3. En el dispositivo, toca **Vincular dispositivo con código de sincronización** y escribe los seis dígitos en Slate.

Solo se hace una vez por dispositivo. Con cable, activa la **Depuración USB**, conéctalo y acepta el aviso.

### Grabar

Pulsa **Grabar** y usa el dispositivo con normalidad. Pulsa otra vez el bloque para detener: Slate termina el archivo y te ofrece verlo o abrir su carpeta. Si cierras la app mientras graba, primero guarda el video.

### Opciones

| Opción | Valores |
| --- | --- |
| Sonido | Duplicado (en la PC y en el dispositivo), solo en la PC, sin sonido |
| Calidad | Alta (16 Mb/s), media (8 Mb/s), ligera (4 Mb/s) |
| Fluidez | Hasta 60 o 30 fps |
| Resolución | 1920 px en el lado mayor, o la original |
| Nombre | Automático, o el tuyo con número: `demo_01`, `demo_02`… |
| Formato | MKV, que resiste un corte de luz, o MP4, más fácil de editar |
| Carpeta | `Videos\Slate` al principio |
| Mostrar toques | Marca dónde tocas la pantalla |
| Idioma | Español o inglés. La primera vez, el de Windows |

## Solución de problemas

| Problema | Qué hacer |
| --- | --- |
| El dispositivo no aparece | Enciende su pantalla y comprueba que la Depuración inalámbrica está activa y que ambos usan la misma red. También puedes escribir su IP y puerto |
| Vuelve a pedir un código | El dispositivo ya no reconoce esta PC. Emparéjalo otra vez |
| El video no tiene sonido | Algunas apps bloquean la captura. En Android 11, desbloquea la pantalla antes de grabar |
| La grabación se corta | Puede que la señal wifi sea débil. Baja la calidad o usa un cable. Lo grabado en MKV se conserva |

## Privacidad y seguridad

- Todo queda entre tu dispositivo y tu PC. Slate no tiene cuentas, telemetría ni servidores.
- Solo se conecta por su cuenta a los dispositivos ya emparejados con esta PC, nunca a otros que encuentre en la red.
- **Olvidar** hace que Slate deje de conectarse a un dispositivo. Para quitarle del todo el permiso a la PC, elimínala en el dispositivo, en Depuración inalámbrica.
- En redes públicas, apaga la Depuración inalámbrica cuando no grabes.

## Compilar desde el código

Necesitas el [SDK de .NET 10](https://dotnet.microsoft.com/download) y PowerShell 7.

```sh
git clone https://github.com/LimbersMay/Slate.git
cd Slate
dotnet run
```

| Script | Qué hace |
| --- | --- |
| `instalar.ps1` | Compila Slate, la instala para tu usuario y crea los accesos directos |
| `publicar.ps1` | Genera en `dist/` el ejecutable de un solo archivo para publicarlo |

| Ruta | Contenido |
| --- | --- |
| `MainWindow.xaml` y `.cs` | La ventana |
| `Adb.cs` | Encuentra, conecta y empareja los dispositivos con adb |
| `Grabador.cs` | Lanza scrcpy sin ventana y lo detiene bien |
| `Ajustes.cs` | Preferencias (`%APPDATA%\Slate\ajustes.json`) y nombres de archivo |
| `Textos.cs`, `TextosEs.xaml`, `TextosEn.xaml` | Textos de la interfaz, un archivo por idioma |
| `Tema.cs` y `Estilos.xaml` | Colores y controles |
| `docs/design/` | Rondas de diseño del icono y la interfaz |

## Contribuir

Los errores y las ideas son bienvenidos en [Issues](https://github.com/LimbersMay/Slate/issues). Incluye tu versión de Windows y de Android y el mensaje que mostró Slate. Los cambios están en el [registro de cambios](CHANGELOG.md).

## Licencia

[MIT](LICENSE) © Limbers May

Slate funciona gracias a [scrcpy](https://github.com/Genymobile/scrcpy), de Genymobile, que se distribuye aparte con licencia Apache 2.0. Slate es un proyecto independiente, sin relación con Genymobile.
