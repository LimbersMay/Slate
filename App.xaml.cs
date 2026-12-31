using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;

namespace Slate;

public partial class App : Application
{
    private Mutex? _unica;

    protected override void OnStartup(StartupEventArgs e)
    {
        _unica = new Mutex(true, @"Local\Slate", out var primera);
        if (!primera)
        {
            // Ya está abierta: se trae al frente en vez de abrir otra.
            var yo = Process.GetCurrentProcess();
            var otra = Process.GetProcessesByName(yo.ProcessName).FirstOrDefault(p => p.Id != yo.Id);
            if (otra is not null && otra.MainWindowHandle != 0)
            {
                ShowWindow(otra.MainWindowHandle, 9); // SW_RESTORE
                SetForegroundWindow(otra.MainWindowHandle);
            }
            Environment.Exit(0);
        }
        base.OnStartup(e);
    }

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint h);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint h, int cmd);
}
