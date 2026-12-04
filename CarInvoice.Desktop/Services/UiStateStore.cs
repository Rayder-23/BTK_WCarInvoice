using System.Text.Json;

namespace CarInvoice.Desktop.Services;

/// <summary>Window position/size, remembered per user.</summary>
public sealed class WindowPlacement
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool Maximized { get; set; }
}

/// <summary>Per-user UI state (not business settings): window placement and last folders used in file dialogs.</summary>
public sealed class UiState
{
    public WindowPlacement? Window { get; set; }
    public Dictionary<string, string> LastFolders { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Loads/saves <see cref="UiState"/> as JSON in %LOCALAPPDATA%\CarInvoice\ui-state.json.
/// Never throws: a missing or corrupt file just means defaults.
/// </summary>
public static class UiStateStore
{
    private static readonly object Gate = new();
    private static UiState? _current;

    public static string FilePath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CarInvoice", "ui-state.json");

    public static UiState Current
    {
        get
        {
            lock (Gate)
                return _current ??= Load();
        }
    }

    /// <summary>Forget the cached state (tests, or after the file changed underneath).</summary>
    public static void Reset()
    {
        lock (Gate)
            _current = null;
    }

    public static void Save()
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                var temp = FilePath + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(_current ?? new UiState(), new JsonSerializerOptions { WriteIndented = true }));
                File.Move(temp, FilePath, overwrite: true); // never leave a half-written file behind
            }
            catch
            {
                // UI state is a convenience; failing to save it must not disturb the user.
            }
        }
    }

    /// <summary>Last folder used for <paramref name="key"/>, only if it still exists.</summary>
    public static string? GetLastFolder(string key)
        => Current.LastFolders.TryGetValue(key, out var dir) && Directory.Exists(dir) ? dir : null;

    /// <summary>Remembers the folder of a picked file (or a picked folder) under <paramref name="key"/>.</summary>
    public static void RememberFolder(string key, string? fileOrFolder)
    {
        if (string.IsNullOrWhiteSpace(fileOrFolder)) return;
        try
        {
            var dir = Directory.Exists(fileOrFolder) ? fileOrFolder : Path.GetDirectoryName(Path.GetFullPath(fileOrFolder));
            if (string.IsNullOrWhiteSpace(dir)) return;
            Current.LastFolders[key] = dir;
            Save();
        }
        catch
        {
            // ignore odd paths
        }
    }

    private static UiState Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var state = JsonSerializer.Deserialize<UiState>(File.ReadAllText(FilePath));
                if (state is not null)
                {
                    state.LastFolders = new Dictionary<string, string>(state.LastFolders ?? new(), StringComparer.OrdinalIgnoreCase);
                    return state;
                }
            }
        }
        catch
        {
            // corrupt file: start fresh
        }
        return new UiState();
    }
}

/// <summary>Open/Save dialogs that start in the folder last used for the same kind of file.</summary>
public static class FileDialogs
{
    public const string Excel = "excel";
    public const string Email = "email";
    public const string EcjPdf = "ecj-pdf";
    public const string Backup = "backup";

    public static bool Show(Microsoft.Win32.FileDialog dialog, string key, string? fallbackFolder = null)
    {
        var last = UiStateStore.GetLastFolder(key);
        if (last is not null)
            dialog.InitialDirectory = last;
        else if (string.IsNullOrEmpty(dialog.InitialDirectory) && fallbackFolder is not null && Directory.Exists(fallbackFolder))
            dialog.InitialDirectory = fallbackFolder;

        if (dialog.ShowDialog() != true)
            return false;
        UiStateStore.RememberFolder(key, dialog.FileName);
        return true;
    }
}
