namespace CarInvoice.Core.Services;

/// <summary>
/// Turns exceptions into one short, actionable sentence for the status bar / dialogs.
/// The full exception (stack trace included) still goes to the crash log.
/// </summary>
public static class ErrorText
{
    private const int ErrorSharingViolation = 32;
    private const int ErrorLockViolation = 33;
    private const int ErrorHandleDiskFull = 39;
    private const int ErrorDiskFull = 112;

    public static string Describe(Exception ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        var e = Unwrap(ex);

        if (e is OperationCanceledException)
            return "The operation was cancelled.";

        if (IsSharingViolation(e))
            return e.Message.TrimEnd() + " Close that file in Word/Excel (or whichever program has it open) and try again.";

        if (e is IOException && IsDiskFull(e))
            return "The disk is full. Free some space and try again.";

        if (e is UnauthorizedAccessException)
            return e.Message.TrimEnd() + " Choose a folder you can write to, or check that the file is not read-only.";

        if (e is DirectoryNotFoundException)
            return e.Message.TrimEnd() + " The folder no longer exists — pick another one in Settings.";

        if (e is PathTooLongException)
            return "The file path is too long. Choose a shorter folder or file name.";

        // SQLite constraint / lock errors surface as DbUpdateException -> SqliteException; match on text
        // so this stays free of EF/SQLite references.
        for (Exception? cur = ex; cur is not null; cur = cur.InnerException)
        {
            var m = cur.Message;
            if (m.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase))
                return "That entry already exists (duplicate key).";
            if (m.Contains("FOREIGN KEY constraint failed", StringComparison.OrdinalIgnoreCase))
                return "That row is still used by other records (for example invoices), so it cannot be changed or deleted.";
            if (m.Contains("database is locked", StringComparison.OrdinalIgnoreCase))
                return "The database is locked by another program or a second CarInvoice window. Close it and try again.";
            if (m.Contains("database disk image is malformed", StringComparison.OrdinalIgnoreCase))
                return "The database file looks damaged. Restore the latest copy from App Data > Backups.";
        }

        return string.IsNullOrWhiteSpace(e.Message) ? e.GetType().Name : e.Message.Trim();
    }

    /// <summary>True for "file is being used by another process" style IO errors.</summary>
    public static bool IsSharingViolation(Exception ex)
    {
        for (Exception? cur = ex; cur is not null; cur = cur.InnerException)
        {
            if (cur is IOException io && (io.HResult & 0xFFFF) is ErrorSharingViolation or ErrorLockViolation)
                return true;
        }
        return false;
    }

    private static bool IsDiskFull(Exception e)
        => (e.HResult & 0xFFFF) is ErrorHandleDiskFull or ErrorDiskFull;

    private static Exception Unwrap(Exception ex)
    {
        var e = ex;
        while (true)
        {
            if (e is AggregateException agg && agg.InnerExceptions.Count == 1)
                e = agg.InnerExceptions[0];
            else if (e is System.Reflection.TargetInvocationException { InnerException: not null } tie)
                e = tie.InnerException!;
            else
                return e;
        }
    }
}
