using System.Windows;
using OzelTarayici.Services;

namespace OzelTarayici;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        ErrorLogService.CleanupOldLogs();
        ErrorLogService.LogInfo("App", $"Özel Tarayıcı başlatıldı ({ErrorLogService.GetAppVersionString()})");

        DispatcherUnhandledException += (_, args) =>
        {
            ErrorLogService.LogError("UI", "Yakalanmayan arayüz hatası", args.Exception);
            args.Handled = true;
            MessageBox.Show(
                $"Beklenmeyen bir hata oluştu:\n{args.Exception.Message}\n\nDetaylar hata loguna kaydedildi.",
                "Özel Tarayıcı",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            var ex = args.ExceptionObject as Exception;
            ErrorLogService.LogError("AppDomain", $"Kritik uygulama hatası (Terminating={args.IsTerminating})", ex);
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            ErrorLogService.LogError("Task", "Gözlemlenmeyen arka plan görev hatası", args.Exception);
            args.SetObserved();
        };

        base.OnStartup(e);
    }
}

