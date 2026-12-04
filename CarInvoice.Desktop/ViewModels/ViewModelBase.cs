using System.Windows;
using CarInvoice.Core.Services;
using CarInvoice.Desktop.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CarInvoice.Desktop.ViewModels;

public abstract class ViewModelBase : ObservableObject
{
    /// <summary>How long the action bar offers "Undo" after a delete (long enough to read, aim and click).</summary>
    public static TimeSpan UndoWindow { get; set; } = TimeSpan.FromSeconds(15);

    private CancellationTokenSource? _operationCts;
    private bool _canCancelOperation;
    private string? _undoText;
    private Func<Task>? _undo;
    private int _undoVersion;

    protected ViewModelBase()
    {
        CancelOperationCommand = new RelayCommand(CancelOperation, () => CanCancelOperation);
        UndoCommand = new AsyncRelayCommand(UndoAsync, () => _undo is not null);
    }

    // ---------- cancellable operations (OCR, imports) ----------

    /// <summary>True while a cancellable operation runs; drives the Cancel button in the main window.</summary>
    public bool CanCancelOperation
    {
        get => _canCancelOperation;
        private set
        {
            if (SetProperty(ref _canCancelOperation, value))
                CancelOperationCommand.NotifyCanExecuteChanged();
        }
    }

    public IRelayCommand CancelOperationCommand { get; }

    /// <summary>Starts a cancellable operation and returns its token. Pair with <see cref="EndCancellableOperation"/>.</summary>
    protected CancellationToken BeginCancellableOperation()
    {
        var cts = new CancellationTokenSource();
        Interlocked.Exchange(ref _operationCts, cts)?.Dispose();
        CanCancelOperation = true;
        return cts.Token;
    }

    protected void EndCancellableOperation()
    {
        CanCancelOperation = false;
        Interlocked.Exchange(ref _operationCts, null)?.Dispose();
    }

    public void CancelOperation()
    {
        try { _operationCts?.Cancel(); } catch (ObjectDisposedException) { /* already finished */ }
    }

    // ---------- undo ----------

    /// <summary>Text of the pending undo ("Deleted chassis VR2E26"), or null when nothing can be undone.</summary>
    public string? UndoText
    {
        get => _undoText;
        private set
        {
            if (SetProperty(ref _undoText, value))
                OnPropertyChanged(nameof(HasUndo));
        }
    }

    public bool HasUndo => UndoText is not null;

    public IAsyncRelayCommand UndoCommand { get; }

    /// <summary>Shows "Undo" in the status bar for <see cref="UndoWindow"/>; a newer offer replaces an older one.</summary>
    protected void OfferUndo(string text, Func<Task> undo)
    {
        var version = ++_undoVersion;
        _undo = undo;
        UndoText = text;
        UndoCommand.NotifyCanExecuteChanged();
        _ = ExpireUndoAsync(version);
    }

    private async Task ExpireUndoAsync(int version)
    {
        await Task.Delay(UndoWindow);
        if (version == _undoVersion)
            ClearUndo();
    }

    private void ClearUndo()
    {
        _undoVersion++;
        _undo = null;
        UndoText = null;
        UndoCommand.NotifyCanExecuteChanged();
    }

    private async Task UndoAsync()
    {
        var undo = _undo;
        ClearUndo();
        if (undo is not null)
            await RunSafeAsync("Undo", undo);
    }

    private bool _isBusy;
    private string? _statusMessage;
    private StatusSeverity _statusSeverity = StatusSeverity.Neutral;

    public bool IsBusy
    {
        get => _isBusy;
        set => SetProperty(ref _isBusy, value);
    }

    public string? StatusMessage
    {
        get => _statusMessage;
        set
        {
            if (SetProperty(ref _statusMessage, value))
                OnPropertyChanged(nameof(HasStatusMessage));
        }
    }

    public StatusSeverity StatusSeverity
    {
        get => _statusSeverity;
        set => SetProperty(ref _statusSeverity, value);
    }

    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);

    /// <summary>Sets status text and semantic colour in one call.</summary>
    protected void SetStatus(string? message, StatusSeverity severity = StatusSeverity.Neutral)
    {
        StatusSeverity = severity;
        StatusMessage = message;
    }

    /// <summary>
    /// Records <paramref name="ex"/> in the crash log (full detail) and shows a short, actionable
    /// message in the status bar ("Saving settings failed: ..."). Never throws.
    /// </summary>
    public void ReportError(string action, Exception ex)
    {
        try { CrashLog.Write($"{GetType().Name}: {action}", ex); } catch { /* logging must never throw */ }
        SetStatus($"{action} failed: {ErrorText.Describe(ex)}", StatusSeverity.Error);
    }

    /// <summary>
    /// Runs a command body so that nothing escapes: errors become a status message plus a CrashLog
    /// entry instead of an unhandled exception. Optionally shows the busy indicator meanwhile.
    /// </summary>
    protected async Task RunSafeAsync(string action, Func<Task> work, bool showBusy = false)
    {
        if (showBusy) IsBusy = true;
        try
        {
            await work();
        }
        catch (OperationCanceledException)
        {
            SetStatus($"{action} cancelled.", StatusSeverity.Warning);
        }
        catch (Exception ex)
        {
            ReportError(action, ex);
        }
        finally
        {
            if (showBusy) IsBusy = false;
        }
    }

    /// <summary>Synchronous counterpart of <see cref="RunSafeAsync"/>.</summary>
    protected void RunSafe(string action, Action work)
    {
        try
        {
            work();
        }
        catch (Exception ex)
        {
            ReportError(action, ex);
        }
    }

    /// <summary>Yes/No confirmation (defaults to No) before something that cannot be undone.</summary>
    protected static bool Confirm(string message, string title = "CarInvoice")
        => ConfirmOverride?.Invoke(message)
           ?? MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
           == MessageBoxResult.Yes;

    /// <summary>Plain OK message box (import reports, restore result).</summary>
    protected static void Inform(string message, string title, MessageBoxImage icon = MessageBoxImage.Information)
    {
        if (InformOverride is not null)
        {
            InformOverride(message);
            return;
        }
        MessageBox.Show(message, title, MessageBoxButton.OK, icon);
    }

    /// <summary>Test seams: answer confirmations / swallow message boxes without UI.</summary>
    internal static Func<string, bool>? ConfirmOverride { get; set; }
    internal static Action<string>? InformOverride { get; set; }
}
