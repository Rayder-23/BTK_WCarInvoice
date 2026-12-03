using System.Globalization;
using System.IO;
using System.Windows.Data;

namespace CarInvoice.Desktop.Converters;

/// <summary>Shows only the file name from a full path (ledger DOCUMENT column).</summary>
public sealed class FileNameConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string path || string.IsNullOrWhiteSpace(path))
            return string.Empty;

        try
        {
            return Path.GetFileName(path.Trim());
        }
        catch
        {
            return path;
        }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}
