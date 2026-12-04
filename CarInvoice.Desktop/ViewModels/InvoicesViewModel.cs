using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CarInvoice.Core.Entities;
using CarInvoice.Core.Interfaces;
using CarInvoice.Desktop.Services;
using Microsoft.Win32;

namespace CarInvoice.Desktop.ViewModels;

public partial class InvoicesViewModel : ViewModelBase
{
    private readonly IUnitOfWork _uow;
    private readonly IExcelService _excel;

    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private Invoice? _selectedInvoice;

    public ObservableCollection<Invoice> Invoices { get; } = new();

    public InvoicesViewModel(IUnitOfWork uow, IExcelService excel)
    {
        _uow = uow;
        _excel = excel;
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        var version = ++_loadVersion;
        await RunSafeAsync("Loading invoices", async () =>
        {
            var list = await _uow.Invoices.SearchAsync(SearchText);
            if (version != _loadVersion) return; // a newer search finished / is running: don't overwrite it
            Invoices.Clear();
            foreach (var i in list) Invoices.Add(i);
            SetStatus($"{Invoices.Count} invoice(s)");
        }, showBusy: true);
    }

    [RelayCommand]
    private async Task SearchAsync() => await LoadAsync();

    private readonly Debouncer _searchDebounce = new();
    private int _loadVersion;

    /// <summary>Pause after the last keystroke before the list reloads.</summary>
    internal static TimeSpan SearchDelay { get; set; } = TimeSpan.FromMilliseconds(300);

    // Live search: reload ~300 ms after typing stops (Enter / Search still run immediately).
    partial void OnSearchTextChanged(string value) => _ = DebouncedSearchAsync();

    private async Task DebouncedSearchAsync()
    {
        var (proceed, _) = await _searchDebounce.WaitAsync(SearchDelay);
        if (proceed)
            await LoadAsync();
    }

    [RelayCommand]
    private void OpenDocument(Invoice? invoice)
    {
        if (invoice?.GeneratedDocPath is null || !File.Exists(invoice.GeneratedDocPath))
        {
            SetStatus("Document not found (moved or deleted?).", StatusSeverity.Warning);
            return;
        }
        RunSafe("Opening document", () =>
            Process.Start(new ProcessStartInfo { FileName = invoice.GeneratedDocPath, UseShellExecute = true }));
    }

    [RelayCommand]
    private async Task ExportLedgerAsync()
    {
        var dlg = new SaveFileDialog
        {
            Filter = "Excel (*.xlsx)|*.xlsx",
            FileName = $"invoice_ledger_{DateTime.Now:yyyyMMdd}.xlsx"
        };
        if (!FileDialogs.Show(dlg, FileDialogs.Excel)) return;
        var path = dlg.FileName;
        var rows = Invoices.ToList(); // snapshot on the UI thread, write the workbook off it
        await RunSafeAsync("Ledger export", async () =>
        {
            await Task.Run(() => _excel.ExportInvoicesAsync(rows, path));
            SetStatus($"Ledger exported to {path}", StatusSeverity.Success);
        }, showBusy: true);
    }
}
