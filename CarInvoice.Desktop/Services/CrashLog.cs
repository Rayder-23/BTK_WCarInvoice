using System.IO;
using System.Text;

namespace CarInvoice.Desktop.Services;

/// <summary>
/// Appends unhandled-exception details to %LOCALAPPDATA%\CarInvoice\logs\crash.log so a swallowed or
/// fatal error can still be diagnosed. Never throws.
/// </summary>
public static class CrashLog
{
    public static string LogPath { get; internal set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CarInvoice", "logs", "crash.log");

    public static void Write(string source, Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(
                LogPath,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {source}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}",
                Encoding.UTF8);
        }
        catch
        {
            // Logging must never take the app down.
        }
    }
}
