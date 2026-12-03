using CarInvoice.Core.Interfaces;

namespace CarInvoice.Core.Services;

/// <summary>
/// Optional offline ONNX free-text translator probe.
/// Becomes available when a model pack is installed under
/// <c>%LocalAppData%\CarInvoice\Models\ecj-ja-en\</c> containing
/// <c>model.onnx</c> and <c>runner.ready</c>. Without the pack, glossary/code tables handle ECJ translation.
/// </summary>
public sealed class OnnxEcjFreeTextTranslator : IEcjFreeTextTranslator
{
    private readonly string _modelDir;
    private readonly object _lock = new();
    private bool _probed;
    private bool _available;

    public OnnxEcjFreeTextTranslator(string? modelDirectory = null)
    {
        _modelDir = modelDirectory
            ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CarInvoice", "Models", "ecj-ja-en");
    }

    public bool IsAvailable
    {
        get
        {
            EnsureProbed();
            return _available;
        }
    }

    public Task<string> TranslateAsync(string japaneseText, CancellationToken ct = default)
    {
        // Pack-provided runners can replace this method later; until then leave text unchanged
        // so the hybrid translator keeps glossary / code-table results.
        return Task.FromResult(japaneseText ?? string.Empty);
    }

    private void EnsureProbed()
    {
        if (_probed) return;
        lock (_lock)
        {
            if (_probed) return;
            _probed = true;
            var modelPath = Path.Combine(_modelDir, "model.onnx");
            var runner = Path.Combine(_modelDir, "runner.ready");
            _available = File.Exists(modelPath) && File.Exists(runner);
        }
    }
}
