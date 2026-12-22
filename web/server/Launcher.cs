using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;

// 运维总管 OpsMaster · 网页版启动器
// 由 csc 编译为 启动网页版.exe / 停止网页版.exe，图标来自 web\assets\icons
internal static class OpsLauncher
{
    [STAThread]
    private static void Main(string[] args)
    {
        string exePath = Assembly.GetExecutingAssembly().Location;
        string root = Path.GetDirectoryName(exePath);
#if OPS_STOP
        const bool isStop = true;
#else
        const bool isStop = false;
#endif
        string script = Path.Combine(root, "web", "server", isStop ? "stop.ps1" : "launch.ps1");

        string psArgs = "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\"";
        foreach (string a in args)
        {
            psArgs += " " + a;
        }

        try
        {
            ProcessStartInfo psi = new ProcessStartInfo("powershell.exe", psArgs);
            psi.UseShellExecute = true;
            psi.WorkingDirectory = root;
            psi.WindowStyle = isStop ? ProcessWindowStyle.Normal : ProcessWindowStyle.Hidden;
            Process.Start(psi);
        }
        catch (Exception ex)
        {
            try
            {
                File.AppendAllText(
                    Path.Combine(Path.GetTempPath(), "ops_launcher_error.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + ex + Environment.NewLine);
            }
            catch { }
        }
    }
}
