using CarInvoice.Desktop.Services;
using Xunit;

namespace CarInvoice.Desktop.Tests;

public class DebouncerTests
{
    [Fact]
    public async Task OnlyTheLastOfQuickCallsProceeds()
    {
        var d = new Debouncer();
        var first = d.WaitAsync(TimeSpan.FromMilliseconds(100));
        var second = d.WaitAsync(TimeSpan.FromMilliseconds(100));
        Assert.False((await first).Proceed);
        Assert.True((await second).Proceed);
    }

    [Fact]
    public async Task RestartCancelsTheTokenOfTheRunningWork()
    {
        var d = new Debouncer();
        var (proceed, token) = await d.WaitAsync(TimeSpan.FromMilliseconds(10));
        Assert.True(proceed);
        Assert.False(token.IsCancellationRequested);
        d.Restart(); // a newer keystroke / explicit lookup
        Assert.True(token.IsCancellationRequested);
    }
}

public class UiStateStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "carinvoice-uistate-" + Guid.NewGuid().ToString("N"));

    public UiStateStoreTests()
    {
        UiStateStore.FilePath = Path.Combine(_dir, "ui-state.json");
        UiStateStore.Reset();
    }

    public void Dispose()
    {
        UiStateStore.Reset();
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    [Fact]
    public void WindowPlacementAndFolders_SurviveARestart()
    {
        Directory.CreateDirectory(_dir);
        UiStateStore.Current.Window = new WindowPlacement { Left = 10, Top = 20, Width = 1100, Height = 700, Maximized = true };
        UiStateStore.RememberFolder(FileDialogs.Excel, Path.Combine(_dir, "book.xlsx"));
        UiStateStore.Save();

        UiStateStore.Reset(); // as if the app restarted
        var w = UiStateStore.Current.Window;
        Assert.NotNull(w);
        Assert.Equal((10d, 20d, 1100d, 700d, true), (w!.Left, w.Top, w.Width, w.Height, w.Maximized));
        Assert.Equal(_dir, UiStateStore.GetLastFolder(FileDialogs.Excel));
        Assert.Equal(_dir, UiStateStore.GetLastFolder("EXCEL")); // keys are case-insensitive
    }

    [Fact]
    public void MissingFolder_IsNotOffered_AndCorruptFile_MeansDefaults()
    {
        Directory.CreateDirectory(_dir);
        UiStateStore.RememberFolder(FileDialogs.Backup, Path.Combine(_dir, "gone", "x.db")); // folder does not exist
        Assert.Null(UiStateStore.GetLastFolder(FileDialogs.Backup));

        File.WriteAllText(UiStateStore.FilePath, "{ not json");
        UiStateStore.Reset();
        Assert.Null(UiStateStore.Current.Window);
        Assert.Empty(UiStateStore.Current.LastFolders);
    }
}
