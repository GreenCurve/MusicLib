using Microsoft.UI.Xaml;

namespace MusicLib.WinApp;

public partial class App : Application
{
    // Pages need the Window's HWND for file pickers (unpackaged apps have no
    // implicit "current window" the way packaged apps do).
    public static Window? MainWindowInstance { get; private set; }

    public App()
    {
        // An unpackaged WinUI app that fails while loading a page just exits without a message, so
        // anything unhandled is written to %LocalAppData%\MusicLib\crash.log.
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogCrash(e.ExceptionObject as Exception);
        UnhandledException += (_, e) => LogCrash(e.Exception);

        try
        {
            InitializeComponent();
            var nativeDir = System.IO.Path.Combine(AppContext.BaseDirectory, "libvlc", "win-x64");
            LibVLCSharp.Shared.Core.Initialize(nativeDir);
        }
        catch (Exception ex)
        {
            LogCrash(ex);
            throw;
        }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            MainWindowInstance = new MainWindow();
            MainWindowInstance.Activate();
        }
        catch (Exception ex)
        {
            LogCrash(ex);
            throw;
        }
    }

    private static void LogCrash(Exception? ex)
    {
        try
        {
            var dir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MusicLib");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "crash.log"), $"{DateTime.Now:u}\n{ex}\n\n");
        }
        catch
        {
            // logging must never be the thing that fails
        }
    }
}
