using System.Windows;
using System.Runtime.InteropServices;
using System.Diagnostics;

namespace Banyi;
public partial class App : Application
{
    private Mutex? mutex;
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hWnd, int command);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hWnd);
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool test=e.Args.Contains("--self-test");
        bool sample=test||e.Args.Contains("--demo");
        if (!test) {
            mutex=new Mutex(true,@"Local\Banyi.LocalReader.01",out bool created);
            if (!created) {
                var me=Process.GetCurrentProcess();
                foreach (var p in Process.GetProcessesByName(me.ProcessName)) {
                    if (p.Id==me.Id || p.MainWindowHandle==IntPtr.Zero || p.SessionId!=me.SessionId) continue;
                    if (IsIconic(p.MainWindowHandle)) ShowWindowAsync(p.MainWindowHandle,9);
                    SetForegroundWindow(p.MainWindowHandle);
                    break;
                }
                Shutdown(); return;
            }
        }
        var window = new MainWindow(sample,test);
        MainWindow=window;
        window.Show();
    }
    protected override void OnExit(ExitEventArgs e)
    {
        mutex?.Dispose();
        base.OnExit(e);
    }
}
