using CarInvoice.Core.Services;
using Xunit;

namespace CarInvoice.Core.Tests;

public class JapaneseEraConverterTests
{
    [Theory]
    [InlineData("令和 8年 8月 7日", "07/08/2026")]
    [InlineData("令和8年8月7日", "07/08/2026")]
    [InlineData("平成 27年 3月", "03/2015")]
    [InlineData("平成27年3月", "03/2015")]
    [InlineData("令和 9年 3月 10日", "10/03/2027")]
    [InlineData("07/08/2026", "07/08/2026")]
    [InlineData("03/2015", "03/2015")]
    public void Convert_EraAndWestern_FormatsMatchEnglishSamples(string input, string expected)
        => Assert.Equal(expected, JapaneseEraConverter.Convert(input));
}
