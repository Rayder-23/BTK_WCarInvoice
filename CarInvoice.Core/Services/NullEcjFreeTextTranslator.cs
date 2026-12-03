using CarInvoice.Core.Interfaces;

namespace CarInvoice.Core.Services;

/// <summary>No-op free-text ML translator used when no ONNX model pack is installed.</summary>
public sealed class NullEcjFreeTextTranslator : IEcjFreeTextTranslator
{
    public bool IsAvailable => false;

    public Task<string> TranslateAsync(string japaneseText, CancellationToken ct = default)
        => Task.FromResult(japaneseText ?? string.Empty);
}
