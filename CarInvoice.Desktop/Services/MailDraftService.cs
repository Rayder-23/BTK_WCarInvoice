using System.Diagnostics;
using System.Text;

namespace CarInvoice.Desktop.Services;

/// <summary>
/// "Email Invoice": opens a mailto: draft in the user's default mail client and selects the generated
/// invoice file in Explorer so it can be dragged/attached. No Outlook / COM dependency.
/// </summary>
public sealed class MailDraftService
{
    public MailDraftOutcome OpenMailDraft(
        string to,
        string subject,
        string body,
        string? attachmentPath)
    {
        try
        {
            var hasFile = !string.IsNullOrWhiteSpace(attachmentPath) && File.Exists(attachmentPath);
            if (hasFile)
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{attachmentPath}\"",
                    UseShellExecute = true
                });
            }

            var summary = TruncateForMailto(body);
            var mailtoBody = hasFile
                ? $"{summary}\n\nPlease attach: {Path.GetFileName(attachmentPath)}\n(The file is selected in the folder that just opened.)"
                : summary;

            Process.Start(new ProcessStartInfo
            {
                FileName = BuildMailtoUri(to, subject, mailtoBody),
                UseShellExecute = true
            });

            return new MailDraftOutcome(
                Success: true,
                Message: hasFile
                    ? "Opened your default mail client and selected the invoice in Explorer — attach it to the email."
                    : "Opened your default mail client.");
        }
        catch (Exception ex)
        {
            return new MailDraftOutcome(Success: false, Message: $"Could not open mail client: {ex.Message}");
        }
    }

    private static string BuildMailtoUri(string to, string subject, string body)
    {
        var sb = new StringBuilder("mailto:");
        if (!string.IsNullOrWhiteSpace(to))
            sb.Append(Uri.EscapeDataString(to.Trim()).Replace("%40", "@"));
        sb.Append('?');
        sb.Append("subject=").Append(Uri.EscapeDataString(subject ?? string.Empty));
        sb.Append("&body=").Append(Uri.EscapeDataString(body ?? string.Empty));
        return sb.ToString();
    }

    private static string TruncateForMailto(string text, int maxLen = 1200)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        text = text.Replace("\r\n", "\n").Trim();
        return text.Length <= maxLen ? text : text[..maxLen] + "…";
    }
}

public sealed record MailDraftOutcome(bool Success, string Message);
