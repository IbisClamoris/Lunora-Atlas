using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace Lunora_Dayline_Desktop;

public partial class App : Application
{
    private Window? _window;
    private static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Lunora", "Dayline", "desktop-startup.log");

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    private static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(LogPath, $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
        }
        catch { }
    }

    public App()
    {
        Log("App constructor: begin");
        InitializeComponent();
        Log("App constructor: initialized");
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Log("OnLaunched: begin");
        try
        {
            _window = new MainWindow();
            Log("MainWindow constructed");
            _window.Activate();
            Log("Window.Activate called");
            var hwnd = WindowNative.GetWindowHandle(_window);
            Log($"Window HWND: 0x{hwnd.ToInt64():X}");
            if (hwnd != IntPtr.Zero)
            {
                ShowWindow(hwnd, 3); // SW_MAXIMIZE: respect the Windows work area and keep the taskbar unobstructed.
                SetForegroundWindow(hwnd);
                Log("ShowWindow and SetForegroundWindow called");
            }
        }
        catch (Exception ex)
        {
            Log($"STARTUP EXCEPTION: {ex}");
            throw;
        }
    }
}