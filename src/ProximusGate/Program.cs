using System.Windows.Forms;
using ProximusGate.Core;
using ProximusGate.UI;

namespace ProximusGate;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        using var mutex = new Mutex(true, "ProximusGate_Desktop_SingleInstance_v1", out bool createdNew);
        if (!createdNew)
        {
            MessageBox.Show(
                "ProximusGate уже запущен (проверьте значок в системном трее возле часов).",
                "ProximusGate",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information
            );
            return;
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);

        AppDomain.CurrentDomain.UnhandledException += (_, _) => SystemProxyManager.RestoreSystemProxy();
        Application.ApplicationExit += (_, _) => SystemProxyManager.RestoreSystemProxy();

        bool isAutoStart = args.Any(a => a.Equals("--autostart", StringComparison.OrdinalIgnoreCase));
        var repo = new ConfigRepository();

        Application.Run(new MainForm(repo, isAutoStart));
    }
}
