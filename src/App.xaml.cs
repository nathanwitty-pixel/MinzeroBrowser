using System.Windows;
using System.Windows.Threading;

namespace Minzero;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        if (SelfTest.Run(e.Args, this)) return;
        if (!SingleInstance.First())
        {
            if (SingleInstance.Send(e.Args)) { Shutdown(); return; }
        }
        DispatcherUnhandledException += OnCrash;
        Updater.CleanUp();
        base.OnStartup(e);
        var window = new MainWindow(e.Args);
        MainWindow = window;
        window.Show();
        SingleInstance.Listen(args => window.Received(args));
    }

    static void OnCrash(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try { System.IO.File.AppendAllText(Paths.File("errors.log"), $"{DateTime.Now:u} {e.Exception}\n\n"); } catch { }
        e.Handled = true; // a browser keeps going; the log says what went wrong
    }
}
