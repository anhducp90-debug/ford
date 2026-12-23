using Avalonia;

namespace QuanLyNPL.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Unhandled", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Error("Task", e.Exception); e.SetObserved(); };
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();
}

/// <summary>Ghi lỗi vào thư mục logs trong thư mục dữ liệu để hỗ trợ khi có sự cố.</summary>
public static class Log
{
    /// <summary>Báo mỗi lần ghi lỗi (kiểm thử tự động: có lỗi bất ngờ nào là không đạt).</summary>
    public static event Action<string, Exception?>? Written;

    public static void Error(string where, Exception? ex)
    {
        try { Written?.Invoke(where, ex); } catch { }
        try
        {
            var dir = Path.Combine(Ctx.DefaultDataDir(), "logs");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, $"loi_{DateTime.Now:yyyyMM}.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {where}: {ex}\n\n");
        }
        catch { /* không để lỗi ghi log làm sập ứng dụng */ }
    }
}
