using System.IO;
using System.Windows;
using System.Windows.Threading;
using Application = System.Windows.Application;

namespace WtOverlay;

public partial class App : Application
{
    private static readonly string LogPath =
        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "overlay_log.txt");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Глобальный перехват ошибок — вместо краша пишем в лог и продолжаем
        DispatcherUnhandledException += (_, args) =>
        {
            Log($"UI: {args.Exception}");
            args.Handled = true; // приложение продолжает работать
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Log($"FATAL: {args.ExceptionObject}");
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log($"TASK: {args.Exception}");
            args.SetObserved();
        };

        // Окно создаём вручную (StartupUri в App.xaml больше не задаётся)
        var win = new Views.MainWindow();
        win.Show();
    }

    public static void Log(string message)
    {
        try
        {
            File.AppendAllText(LogPath, $"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}");
        }
        catch { /* лог не должен ронять приложение */ }
    }
}
