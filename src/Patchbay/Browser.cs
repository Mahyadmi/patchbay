using System.Diagnostics;

namespace Patchbay;

internal static class Browser
{
    public static void Open(WebApplication app)
    {
        var url = app.Urls.First().Replace("0.0.0.0", "localhost").Replace("[::]", "localhost").Replace("*", "localhost");
        try
        {
            if (OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            else if (OperatingSystem.IsMacOS()) Process.Start("open", url);
        }
        catch (Exception e) { app.Logger.LogInformation("Open {Url} in your browser. ({Reason})", url, e.Message); }
    }
}
