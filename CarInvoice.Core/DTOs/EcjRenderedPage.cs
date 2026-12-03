namespace CarInvoice.Core.DTOs;

/// <summary>One PDF page rendered to PNG at a fixed DPI.</summary>
public sealed class EcjRenderedPage
{
    public required byte[] PngBytes { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public int PageIndex { get; init; }
}
