using CarInvoice.Core.Services;
using Xunit;

namespace CarInvoice.Core.Tests;

public class ErrorTextTests
{
    [Fact]
    public void RealLockedFile_GetsCloseItInWordHint()
    {
        var path = Path.Combine(Path.GetTempPath(), $"locked-{Guid.NewGuid():N}.docx");
        File.WriteAllText(path, "x");
        try
        {
            using var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var ex = Assert.ThrowsAny<IOException>(() => File.WriteAllText(path, "y"));

            Assert.True(ErrorText.IsSharingViolation(ex));
            var text = ErrorText.Describe(ex);
            Assert.Contains(Path.GetFileName(path), text);   // keeps the original path info
            Assert.Contains("Close that file", text);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void SharingViolation_IsFoundThroughWrappers()
    {
        var io = new IOException("busy", unchecked((int)0x80070020));
        var wrapped = new InvalidOperationException("outer", new AggregateException(io));
        Assert.True(ErrorText.IsSharingViolation(wrapped));
    }

    [Fact]
    public void UniqueConstraint_InInnerException_IsExplained()
    {
        var ex = new Exception("An error occurred while saving the entity changes.",
            new Exception("SQLite Error 19: 'UNIQUE constraint failed: ChassisCodeLookups.ChassisCode'."));
        Assert.Equal("That entry already exists (duplicate key).", ErrorText.Describe(ex));
    }

    [Fact]
    public void LockedDatabase_AndForeignKey_AreExplained()
    {
        Assert.Contains("locked", ErrorText.Describe(new Exception("SQLite Error 5: 'database is locked'.")));
        Assert.Contains("still used", ErrorText.Describe(new Exception("SQLite Error 19: 'FOREIGN KEY constraint failed'.")));
    }

    [Fact]
    public void Cancellation_AndAggregate_AreUnwrapped()
    {
        Assert.Equal("The operation was cancelled.", ErrorText.Describe(new TaskCanceledException()));
        Assert.Equal("plain", ErrorText.Describe(new AggregateException(new InvalidOperationException("plain"))));
    }

    [Fact]
    public void UnknownErrors_KeepTheirOwnMessage()
        => Assert.Equal("something specific", ErrorText.Describe(new InvalidOperationException("  something specific ")));

    [Fact]
    public void AccessDenied_SuggestsAFixableAction()
        => Assert.Contains("read-only", ErrorText.Describe(new UnauthorizedAccessException("Access to the path 'C:\\x' is denied.")));
}
