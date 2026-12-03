using CarInvoice.Core.Services;
using Xunit;

namespace CarInvoice.Core.Tests;

public class EcjUnitTests
{
    [Theory]
    [InlineData("M033522025023090921GP5-3211796", "3522025023090921", "GP5-3211796")]
    [InlineData("M033541025432801684GP7-1019375", "3541025432801684", "GP7-1019375")]
    [InlineData("M0336130339A3596384ZRR80-0092602", "36130339A3596384", "ZRR80-0092602")]
    [InlineData("M033831023003182675ZRR80-0132672", "3831023003182675", "ZRR80-0132672")]
    [InlineData("M033741803301198826GP7-091089", "3741803301198826", "GP7-091089")]
    public void Qr_ParsePayload_ExtractsArrangementAndChassis(string payload, string arr, string chassis)
    {
        var r = EcjQrIdentityReader.TryParsePayload(payload);
        Assert.True(r.Success);
        Assert.Equal(arr, r.ArrangementNo);
        Assert.Equal(chassis, r.ChassisNo);
    }

    [Theory]
    [InlineData("令和 8年 8月 7日", "07/08/2026")]
    [InlineData("平成 27年 3月", "03/2015")]
    [InlineData("令和 9年 3月 10日", "10/03/2027")]
    public void EraDates_ConvertToWestern(string jp, string expected)
        => Assert.Equal(expected, JapaneseEraConverter.Convert(jp));

    [Fact]
    public void Plate_RomanizesKurashiki()
    {
        var en = EcjPlateRomanizer.Romanize("倉敷 330 さ 9882");
        Assert.Contains("Kurashiki", en, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("9882", en);
        Assert.Contains("Sa", en, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Address_ReordersPrefectureLast()
    {
        var en = EcjAddressTranslator.ToEnglish("静岡県湖西市鷲津３２６３ [22520 0183]");
        Assert.Contains("Washizu", en, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Kosai", en, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Shizuoka", en, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[22520 0183]", en);
        // Street / number before prefecture
        Assert.True(en.IndexOf("Washizu", StringComparison.OrdinalIgnoreCase)
                    < en.IndexOf("Shizuoka", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void CompanySuffix_MovesToTrailingEnglish()
    {
        var en = EcjCodeTables.FormatCompanyName("株式会社はなまる");
        Assert.Contains("Co., Ltd.", en, StringComparison.OrdinalIgnoreCase);
        Assert.False(en.StartsWith("Co.", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("LEB-H1")]
    [InlineData("FB20")]
    [InlineData("3ZR")]
    [InlineData("2ZR-FAE")]
    public void Parser_GeneralizedEngineRegex_AcceptsCommonCodes(string engine)
    {
        var text = $"原動機の型式 {engine}\n車台番号 GP5-3211796";
        var cert = EcjCertificateParser.Parse(text);
        Assert.Contains(engine.Split('-')[0], cert.EngineModel, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Parser_GeneralizedChassis_NoGp7HardcodeRequired()
    {
        var text = "車台番号 ZRR80-0132672\n型式 [194] DBA-ZRR80W";
        var cert = EcjCertificateParser.Parse(text);
        Assert.Equal("ZRR80-0132672", cert.ChassisNo);
        Assert.Contains("ZRR80W", cert.Model, StringComparison.OrdinalIgnoreCase);
    }

    // ---- Fix 4: offline translation upgrades -------------------------------------------------

    [Theory]
    [InlineData("大阪府大阪市住之江区南港北1丁目14番16号", "1-14-16 Nankokita, Suminoe-ku, Osaka-shi, Osaka")]
    [InlineData("大阪府大阪市住之江区南港北1丁目14-16 [13668]", "1-14-16 Nankokita, Suminoe-ku, Osaka-shi, Osaka [13668]")]
    [InlineData("三重県松阪市大塚町381-1 [17079]", "381-1 Otsuka-cho, Matsusaka-shi, Mie [17079]")]
    [InlineData("愛媛県松山市中央1丁目16-5 [06051]", "1-16-5 Chuo, Matsuyama-shi, Ehime [06051]")]
    [InlineData("愛媛県東温市志津川1647 [38514 0140]", "1647 Shizukawa, Toon-shi, Ehime [38514 0140]")]
    [InlineData("岡山県倉敷市中島1570-10 [33501 0474]", "1570-10 Nakashima, Kurashiki-shi, Okayama [33501 0474]")]
    [InlineData("静岡県湖西市鷲津3263 [22520 0183]", "3263 Washizu, Kosai-shi, Shizuoka [22520 0183]")]
    public void Address_HierarchicalSmallToBig(string jp, string expected)
        => Assert.Equal(expected, EcjAddressTranslator.ToEnglish(jp));

    [Theory]
    [InlineData("なにわ 39A ゆ 9638", "Naniwa 39A Yu 9638")]
    [InlineData("浜松 502 み 9092", "Hamamatsu 502 Mi 9092")]
    [InlineData("三重 543 ほ 168", "Mie 543 Ho 168")]
    [InlineData("愛媛 300 む 8267", "Ehime 300 Mu 8267")]
    [InlineData("倉敷 330 さ 9882", "Kurashiki 330 Sa 9882")]
    public void Plate_RomanizesOfficeClassKanaSerial(string jp, string expected)
        => Assert.Equal(expected, EcjPlateRomanizer.Romanize(jp));

    [Theory]
    [InlineData("高柳 紀香", "Takayanagi Norika")]
    [InlineData("中本 幸太", "Nakamoto Kota")]
    [InlineData("中本幸太", "Nakamoto Kota")]
    public void PersonName_RomanizedPerToken_AlwaysNeedsReview(string jp, string expected)
    {
        var (en, review) = EcjNameRomanizer.Romanize(jp);
        Assert.Equal(expected, en);
        Assert.True(review);
    }

    [Theory]
    [InlineData("株式会社 はなまる", "Hanamaru Co., Ltd.")]
    [InlineData("山陽工業株式会社", "Sanyo Kogyo Co., Ltd.")]
    [InlineData("株式会社 ホンダカーズ三重", "Honda Cars Mie Co., Ltd.")]
    [InlineData("株式会社 ホンダカーズニ重", "Honda Cars Mie Co., Ltd.")]      // ニ read for 三
    [InlineData("トヨタカローラ愛媛株式会社", "Toyota Corolla Ehime Co., Ltd.")]
    [InlineData("ヨクカローラ愛媛株式会社", "Toyota Corolla Ehime Co., Ltd.")]   // dropped ト, タ read as ク
    [InlineData("有限会社 三重自動車", "Mie Jidosha Ltd.")]
    public void CompanyName_SuffixToEnglish_GlossaryTokens(string jp, string expected)
        => Assert.Equal(expected, EcjNameRomanizer.Romanize(jp).Romanized);

    // ---- Fix 2: strict per-field validation / OCR repair -------------------------------------

    [Theory]
    [InlineData("重県松阪車大塚町381一円 [17079]", "三重県松阪市大塚町381-1 [17079]")]
    [InlineData("大阪府大阪電住之江区南港北1丁目14－丁6 [13668]", "大阪府大阪市住之江区南港北1丁目14-16 [13668]")]
    [InlineData("愛媛県松山車車央1丁目16－5 [06051]", "愛媛県松山市中央1丁目16-5 [06051]")]
    [InlineData("岡山県倉敷車車島1570－10 [33501-0474]", "岡山県倉敷市中島1570-10 [33501 0474]")]
    public void Address_OcrConfusionsRepaired(string ocr, string expected)
    {
        var check = EcjFieldValidator.Validate("AddressOfOwner", ocr);
        Assert.True(check.Ok, check.Reason);
        Assert.Equal(expected, check.Value);
    }

    [Theory]
    [InlineData("NameOfOwner", "所有者の氏名又は名称")]
    [InlineData("NameOfOwner", "Name of Owner")]
    [InlineData("AddressOfOwner", "所有者の住所 Address of Owner")]
    [InlineData("MakerTrademark", "車名 Trademark of the maker")]
    [InlineData("Weight", "車両重量 Weight")]
    [InlineData("EngineModel", "原動機の型式")]
    [InlineData("FixedNumber", "78人")]
    public void Validator_RejectsLabelsAndGarbage(string field, string raw)
        => Assert.False(EcjFieldValidator.Validate(field, raw).Ok);

    [Theory]
    [InlineData("RegistrationNo", "倉敷 ３３０1さ－９８８2", "倉敷 330 さ 9882")]
    [InlineData("RegistrationNo", "三重：５4３ほ 168", "三重 543 ほ 168")]
    [InlineData("Model", "[133]IDBA-GP7", "[133] DBA-GP7")]
    [InlineData("Model", "1194IDBＡ-ZＲR80W", "[194] DBA-ZRR80W")]
    [InlineData("Weight", "1600kg", "1600 kg")]
    [InlineData("FixedNumber", "５人", "5人")]
    [InlineData("NameOfUser", "米米米", "***")]
    [InlineData("NameOfUser", "水水 水", "***")]
    [InlineData("AddressOfUser", "水水水", "***")]
    [InlineData("ArrangementNo", "36130339A3596384", "36130339A3596384")]
    public void Validator_NormalizesValidValues(string field, string raw, string expected)
    {
        var check = EcjFieldValidator.Validate(field, raw);
        Assert.True(check.Ok, check.Reason);
        Assert.Equal(expected, check.Value);
    }

    // ---- Guard: nothing Japanese reaches the text boxes / .docx -----------------------------

    [Fact]
    public async Task Translator_ClearsAndFlagsUntranslatableJapanese()
    {
        var translator = new EcjCertificateTranslator(new EcjGoldenPdfTests.PassthroughGlossary(), new NullEcjFreeTextTranslator());
        var cert = await translator.TranslateAsync(new CarInvoice.Core.DTOs.EcjCertificate
        {
            ChassisNo = "GP5-3211796",
            TypeOfBody = "謎の形状",
            ClassificationOfFuel = "ガソリン",
            NameOfOwner = "株式会社 はなまる",
        });
        Assert.Equal(string.Empty, cert.TypeOfBody);
        Assert.Contains("TypeOfBody", cert.NeedsReviewFields);
        Assert.Contains(cert.ReviewWarnings, w => w.Contains("謎の形状", StringComparison.Ordinal));
        Assert.Equal("Petrol", cert.ClassificationOfFuel);
        Assert.Equal("Hanamaru Co., Ltd.", cert.NameOfOwner);
        Assert.Empty(EcjGoldenPdfTests.FieldsWithJapanese(cert));
    }
}
