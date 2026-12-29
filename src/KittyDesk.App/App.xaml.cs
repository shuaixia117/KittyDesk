using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using KittyDesk.App.Platform;
using KittyDesk.App.Services;

namespace KittyDesk.App;

public partial class App : Application
{
    private Mutex? _mutex;
    private AppController? _ctl;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // 猫很小，用软件渲染就够，不在显卡上建设备，把 GPU 留给仿真。
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        string? Arg(string n) { var i = Array.IndexOf(e.Args, n); return i >= 0 && i + 1 < e.Args.Length ? e.Args[i + 1] : null; }
        var root = Path.GetFullPath(Arg("--data-dir") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KittyDesk"));
        var instance = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(root.ToLowerInvariant())))[..12];

        var cmd = Arg("--do") is { } c && Enum.TryParse<AppCommand>(c, true, out var ac) ? ac : (AppCommand?)null;
        _mutex = new Mutex(true, @"Local\KittyDesk." + instance, out var first);
        if (!first)
        {
            // 已经在运行：把命令交过去，自己退出。
            MessageHost.Forward(instance, cmd ?? AppCommand.Show);
            _mutex.Dispose(); _mutex = null; Shutdown(); return;
        }
        if (cmd == AppCommand.Exit) { Shutdown(); return; }

        DispatcherUnhandledException += (_, a) =>
        {
            Log.Error("unhandled", a.Exception);
            a.Handled = true;           // 小助手出错不该连累她手头的事；状态都已即时落盘
            _ctl?.Recover();
        };
        try
        {
            Log.Init(root);
            TimeSpan offset = default;
            if (DateTime.TryParse(Arg("--test-time"), System.Globalization.CultureInfo.InvariantCulture, out var t)) offset = t - DateTime.Now;
            _ctl = new AppController(root, instance, offset, quiet: e.Args.Contains("--autostart"));
            if (cmd is { } x) Dispatcher.BeginInvoke(() => _ctl.Execute(x));
        }
        catch (Exception ex)
        {
            Log.Error("startup", ex);
            MessageBox.Show($"小猫没能启动。\n\n数据目录：{root}\n错误类型：{ex.GetType().Name}\n\n数据没有被改动。可以先确认该目录能读写，再重新打开。", "小猫来接班", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e) { _ctl?.Dispose(); _mutex?.Dispose(); base.OnExit(e); }
}
