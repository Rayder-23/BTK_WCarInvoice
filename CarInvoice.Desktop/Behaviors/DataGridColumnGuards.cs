using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;

namespace CarInvoice.Desktop.Behaviors;

/// <summary>
/// Keeps DataGrid columns from being resized to zero / unrecoverable widths.
/// Set <see cref="MinWidthProperty"/> on a DataGrid (theme default 48).
/// </summary>
public static class DataGridColumnGuards
{
    public const double DefaultMinWidth = 48;

    public static readonly DependencyProperty MinWidthProperty =
        DependencyProperty.RegisterAttached(
            "MinWidth",
            typeof(double),
            typeof(DataGridColumnGuards),
            new PropertyMetadata(double.NaN, OnMinWidthChanged));

    public static void SetMinWidth(DependencyObject element, double value)
        => element.SetValue(MinWidthProperty, value);

    public static double GetMinWidth(DependencyObject element)
        => (double)element.GetValue(MinWidthProperty);

    private static void OnMinWidthChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid grid)
            return;

        Detach(grid);

        if (e.NewValue is double min && !double.IsNaN(min) && min > 0)
        {
            grid.Loaded += OnGridLoaded;
            grid.AutoGeneratingColumn += OnAutoGeneratingColumn;
            grid.Columns.CollectionChanged += OnColumnsChanged;

            if (grid.IsLoaded)
                Apply(grid);
        }
    }

    private static void Detach(DataGrid grid)
    {
        grid.Loaded -= OnGridLoaded;
        grid.AutoGeneratingColumn -= OnAutoGeneratingColumn;
        grid.Columns.CollectionChanged -= OnColumnsChanged;
    }

    private static void OnGridLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is DataGrid grid)
            Apply(grid);
    }

    private static void OnAutoGeneratingColumn(object? sender, DataGridAutoGeneratingColumnEventArgs e)
    {
        if (sender is DataGrid grid)
            GuardColumn(e.Column, ResolveFloor(grid));
    }

    private static void OnColumnsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems is null)
            return;

        // Columns collection doesn't expose its DataGrid; use the theme floor.
        foreach (var item in e.NewItems)
        {
            if (item is DataGridColumn column)
                GuardColumn(column, DefaultMinWidth);
        }
    }

    private static void Apply(DataGrid grid)
    {
        var floor = ResolveFloor(grid);
        foreach (var column in grid.Columns)
            GuardColumn(column, floor);
    }

    private static double ResolveFloor(DataGrid grid)
    {
        var floor = GetMinWidth(grid);
        return double.IsNaN(floor) || floor <= 0 ? DefaultMinWidth : floor;
    }

    private static void GuardColumn(DataGridColumn column, double floor)
    {
        if (floor <= 0)
            floor = DefaultMinWidth;

        if (column.MinWidth < floor)
            column.MinWidth = floor;

        // Absolute widths already collapsed below the floor — restore so the grip stays reachable.
        if (column.Width.IsAbsolute && column.Width.Value < column.MinWidth)
            column.Width = new DataGridLength(column.MinWidth);
    }
}
