<p align="center"><img src="icono.svg" alt="" width="96"></p>

<h1 align="center">Slate</h1>

<p align="center">
  A simple, minimalist app to record your Android phone's screen on your PC.
</p>

<p align="center"><b>English</b> · <a href="README.es.md">Español</a></p>

<p align="center">
  <a href="https://github.com/LimbersMay/Slate/releases/latest"><img src="https://img.shields.io/github/v/release/LimbersMay/Slate?style=flat-square" alt="Release"></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/LimbersMay/Slate?style=flat-square" alt="License"></a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-blue?style=flat-square" alt="Windows 10 | 11">
  <img src="https://img.shields.io/badge/.NET-10-512BD4?style=flat-square" alt=".NET 10">
</p>

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/slate-en-dark.png">
    <img src="docs/images/slate-en-light.png" alt="Slate in three steps: ready to record, recording, and pairing a new device" width="900">
  </picture>
</p>

## Why Slate

Recording your phone from a PC usually means looking up its IP and port, typing a long command and thinking of a file name, every single time. Slate turns all of that into one button.

It does one thing: record. It is not a screen mirror, a remote control or a video editor. You open it, press **Record**, and the video is saved on your PC with a name you will recognize.

Recording is handled by [scrcpy](https://github.com/Genymobile/scrcpy), an open source tool. Slate takes care of everything around it.

## Features

- **One button.** Press the coral block to record, press it again to stop.
- **Connects on its own.** Devices you have already paired are found over Wi-Fi, even when their port changes. USB works too.
- **Names that make sense.** Each video is named after the app you recorded and the date: `YouTube 2026-12-30 23-45.mkv`. Nothing is ever overwritten.
- **Sound your way.** Record it and keep hearing it on the device, record it on the PC only, or leave it out.
- **Several devices.** Switch between them from one list. One is recorded at a time.
- **English and Spanish**, with light and dark themes that follow Windows.

## Requirements

- Windows 10 or 11, 64-bit.
- [scrcpy](https://github.com/Genymobile/scrcpy), which does the actual recording.
- An Android device that can encode H.265. Pairing over Wi-Fi needs Android 11 or later; older devices can use a USB cable.

| Android version | Sound |
| --- | --- |
| 13 or later | Recorded, and you can keep hearing it on the device |
| 11 and 12 | Recorded, but the device stays silent |
| 10 or earlier | Not available |

## Installation

1. Install scrcpy from a terminal:

   ```sh
   winget install Genymobile.scrcpy
   ```

2. Download `Slate-<version>-win-x64.exe` from the [latest release](https://github.com/LimbersMay/Slate/releases/latest) and open it. There is nothing else to install.

The executable is not signed, so Windows SmartScreen may warn you the first time. To check your download, compare its hash with `SHA256SUMS.txt` from the same release:

```powershell
Get-FileHash .\Slate-1.0.0-win-x64.exe
```

## Usage

### Connect a device for the first time

1. On the device, turn on [Developer options](https://developer.android.com/studio/debug/dev-options) and then **Wireless debugging**. It must be on the same Wi-Fi network as the PC.
2. Open Slate and choose your device from the list.
3. On the device, tap **Pair device with pairing code** and type the six digits into Slate.

You only do this once per device. With a cable, turn on **USB debugging**, plug the device in and accept the prompt.

### Record

Press **Record** and use your device as usual. Press the block again to stop: Slate finishes the file and offers to play it or open its folder. If you close the app while recording, the video is saved first.

### Options

| Option | Values |
| --- | --- |
| Sound | PC and device, PC only, no sound |
| Quality | High (16 Mb/s), medium (8 Mb/s), low (4 Mb/s) |
| Frame rate | Up to 60 or 30 fps |
| Resolution | 1920 px on the longest side, or the original |
| Name | Automatic, or your own with a number: `demo_01`, `demo_02`… |
| Format | MKV, which survives a power cut, or MP4, which is easier to edit |
| Folder | `Videos\Slate` by default |
| Show touches | Marks where you touch the screen |
| Language | English or Spanish. The first time, it follows Windows |

## Troubleshooting

| Problem | What to do |
| --- | --- |
| The device is not listed | Turn its screen on and check that Wireless debugging is on and both are on the same network. You can also enter its IP and port |
| It asks for a code again | The device no longer recognizes this PC. Pair it again |
| The video has no sound | Some apps block audio capture. On Android 11, unlock the screen before recording |
| Recording gets cut off | The Wi-Fi signal may be weak. Lower the quality or use a cable. What was recorded in MKV is kept |

## Privacy and security

- Everything stays between your device and your PC. Slate has no accounts, no telemetry and no servers.
- It only connects on its own to devices already paired with this PC, never to others it finds on the network.
- **Forget** stops Slate from connecting to a device. To revoke the PC's access completely, remove it on the device, under Wireless debugging.
- On public networks, turn Wireless debugging off when you are not recording.

## Building from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) and PowerShell 7.

```sh
git clone https://github.com/LimbersMay/Slate.git
cd Slate
dotnet run
```

| Script | What it does |
| --- | --- |
| `instalar.ps1` | Builds Slate, installs it for your user and creates the shortcuts |
| `publicar.ps1` | Builds the single-file executable for a release in `dist/` |

The code is written in Spanish:

| Path | Contents |
| --- | --- |
| `MainWindow.xaml` and `.cs` | The window |
| `Adb.cs` | Finds, connects and pairs devices through adb |
| `Grabador.cs` | Runs scrcpy without a window and stops it cleanly |
| `Ajustes.cs` | Preferences (`%APPDATA%\Slate\ajustes.json`) and file names |
| `Textos.cs`, `TextosEn.xaml`, `TextosEs.xaml` | Interface texts, one file per language |
| `Tema.cs` and `Estilos.xaml` | Colors and controls |
| `docs/design/` | Design rounds for the icon and the interface |

## Contributing

Bug reports and ideas are welcome in [Issues](https://github.com/LimbersMay/Slate/issues). Include your Windows and Android versions and the message Slate showed. Changes are listed in the [changelog](CHANGELOG.md) (in Spanish).

## License

[MIT](LICENSE) © Limbers May

Slate relies on [scrcpy](https://github.com/Genymobile/scrcpy) by Genymobile, distributed separately under the Apache 2.0 license. Slate is an independent project and is not affiliated with Genymobile.
