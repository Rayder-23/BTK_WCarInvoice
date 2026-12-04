using System.IO;
using System.Windows;
using System.Windows.Controls;
using CarInvoice.Desktop.ViewModels;

namespace CarInvoice.Desktop.Views;

public partial class EcjView : UserControl
{
    public EcjView()
    {
        InitializeComponent();
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = HasPdf(e) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (DataContext is not EcjViewModel vm)
            return;
        if (!HasPdf(e))
            return;

        try
        {
            var files = (string[]?)e.Data.GetData(DataFormats.FileDrop);
            var pdf = files?.FirstOrDefault(f => f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase));
            if (pdf is null || !File.Exists(pdf))
                return;

            await vm.LoadPdfAsync(pdf);
        }
        catch (Exception ex)
        {
            // async void: an escaped exception here would take the whole process down.
            vm.ReportError("Opening dropped PDF", ex);
        }
    }

    private static bool HasPdf(DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
            return false;
        var files = (string[]?)e.Data.GetData(DataFormats.FileDrop);
        return files?.Any(f => f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) == true;
    }
}
