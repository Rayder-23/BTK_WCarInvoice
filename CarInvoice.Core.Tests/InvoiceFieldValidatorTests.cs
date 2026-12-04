using CarInvoice.Core.Services;
using Xunit;

namespace CarInvoice.Core.Tests;

public class InvoiceFieldValidatorTests
{
    [Theory]
    [InlineData("VR2E26")]
    [InlineData("ZRR80")]
    [InlineData("KSP130")]
    [InlineData("DBA-ZRR80")]
    [InlineData("zvw30")]
    public void ChassisCode_Valid(string code) => Assert.Null(InvoiceFieldValidator.ValidateChassisCode(code));

    [Theory]
    [InlineData("")]
    [InlineData("12345")]      // no letter
    [InlineData("ZRR 80")]     // space
    [InlineData("Z")]          // too short
    [InlineData("ZRR80--1")]
    [InlineData("ZRR80/1")]
    public void ChassisCode_Invalid(string code) => Assert.NotNull(InvoiceFieldValidator.ValidateChassisCode(code));

    [Theory]
    [InlineData("123481")]
    [InlineData("03223377")]
    [InlineData("JTDKB20U093123456")] // 17-character VIN
    [InlineData("0123-456")]
    public void ChassisNumber_Valid(string number) => Assert.Null(InvoiceFieldValidator.ValidateChassisNumber(number));

    [Theory]
    [InlineData("")]
    [InlineData("12")]                  // too short
    [InlineData("JTDKB20U0931234567")]  // 18 characters
    [InlineData("1234 56")]
    [InlineData("12#456")]
    public void ChassisNumber_Invalid(string number) => Assert.NotNull(InvoiceFieldValidator.ValidateChassisNumber(number));

    [Theory]
    [InlineData(1)]
    [InlineData(4500)]
    [InlineData(99_999_999)]
    public void Price_Valid(decimal price) => Assert.Null(InvoiceFieldValidator.ValidatePrice(price));

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(100_000_000)]
    public void Price_Invalid(decimal price) => Assert.NotNull(InvoiceFieldValidator.ValidatePrice(price));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("buyer@example.com")]
    [InlineData("  a.b-c@mail.example.co.jp ")]
    public void Email_ValidOrEmpty(string? email) => Assert.Null(InvoiceFieldValidator.ValidateEmail(email));

    [Theory]
    [InlineData("buyer")]
    [InlineData("buyer@")]
    [InlineData("buyer@example")]
    [InlineData("a@b.com, c@d.com")]
    [InlineData("Buyer <buyer@example.com>")]
    public void Email_Invalid(string email) => Assert.NotNull(InvoiceFieldValidator.ValidateEmail(email));
}
