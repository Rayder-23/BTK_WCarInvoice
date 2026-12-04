using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CarInvoice.Core.Entities;
using CarInvoice.Core.Interfaces;
using CarInvoice.Desktop.Services;
using Microsoft.Win32;

namespace CarInvoice.Desktop.ViewModels;

public partial class VehiclesViewModel : ViewModelBase
{
    private readonly IUnitOfWork _uow;
    private readonly IExcelService _excel;

    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private Vehicle? _selectedVehicle;
    [ObservableProperty] private bool _isDetailsOpen;

    public ObservableCollection<Vehicle> Vehicles { get; } = new();

    public VehiclesViewModel(IUnitOfWork uow, IExcelService excel)
    {
        _uow = uow;
        _excel = excel;
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        var version = ++_loadVersion;
        await RunSafeAsync("Loading vehicles", async () =>
        {
            var list = await _uow.Vehicles.SearchAsync(SearchText);
            if (version != _loadVersion) return; // a newer search finished / is running: don't overwrite it
            Vehicles.Clear();
            foreach (var v in list) Vehicles.Add(v);
            SetStatus($"{Vehicles.Count} vehicle(s)");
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
    private void ShowDetails(Vehicle? vehicle)
    {
        SelectedVehicle = vehicle;
        IsDetailsOpen = vehicle is not null;
    }

    [RelayCommand]
    private async Task ExportAsync()
    {
        var dlg = new SaveFileDialog
        {
            Filter = "Excel (*.xlsx)|*.xlsx",
            FileName = $"vehicles_{DateTime.Now:yyyyMMdd}.xlsx"
        };
        if (!FileDialogs.Show(dlg, FileDialogs.Excel)) return;
        var path = dlg.FileName;
        var rows = Vehicles.ToList(); // snapshot on the UI thread, write the workbook off it
        await RunSafeAsync("Vehicle export", async () =>
        {
            await Task.Run(() => _excel.ExportVehiclesAsync(rows, path));
            SetStatus($"Exported to {path}", StatusSeverity.Success);
        }, showBusy: true);
    }
}
