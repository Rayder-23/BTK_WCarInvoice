using CarInvoice.Core.DTOs;
using CarInvoice.Core.Interfaces;
using CarInvoice.Core.Services;
using Xunit;

namespace CarInvoice.Core.Tests;

public class EcjCertificatePipelineTests
{
    private static readonly string EnglishPdf =
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "GP7-091089-English.pdf");

    [Fact]
    public void Parse_EnglishPdfText_ExtractsCoreFields()
    {
        Assert.True(File.Exists(EnglishPdf), $"Missing fixture: {EnglishPdf}");
        var text = EcjPdfImageExtractor.ExtractText(EnglishPdf);
        Assert.False(string.IsNullOrWhiteSpace(text));

        var cert = EcjCertificateParser.Parse(text);
        Assert.Equal("01341", cert.CertificateNo);
        Assert.Equal("3741803301198826", cert.ArrangementNo);
        Assert.Contains("GP7-091089", cert.ChassisNo, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Subaru", cert.MakerTrademark, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("FB20", cert.EngineModel, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Petrol", cert.ClassificationOfFuel, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Translate_JapaneseSyntheticGp7_MatchesEnglishSample()
    {
        const string jp = """
            輸出予定届出証明書
            番号 01341
            整理番号 3741803301198826
            自動車登録番号 倉敷 330 さ 9882
            登録年月日 令和 8年 8月 7日
            初度登録年月 平成 27年 3月
            車台番号 GP7-091089
            車名 スバル
            型式 [133] DBA-GP7
            原動機の型式 FB20
            所有者の氏名又は名称 山陽工業株式会社
            所有者の住所 岡山県倉敷市中島１５７０－１０
            使用者の氏名又は名称 ***
            使用者の住所 ***
            使用の本拠の位置 ***
            自動車の種別 普通
            用途 乗用
            自家用・事業用の別 自家用
            車体の形状 ステーションワゴン [003]
            乗車定員 5人
            最大積載量 － kg
            車両重量 1350kg
            車両総重量 1625kg
            総排気量又は定格出力 1.99 L
            燃料の種別 ガソリン
            型式指定番号 16967
            類別区分番号 1167
            長さ 442cm
            幅 174cm
            高さ 146cm
            FF 820 kg
            FR － kg
            RF － kg
            RR 530 kg
            輸出予定日 令和 9年 3月 10日
            申請年月日 令和 8年 9月 11日
            """;

        var translator = new EcjCertificateTranslator(new StubGlossary(), new NullEcjFreeTextTranslator());
        var parsed = EcjCertificateParser.Parse(jp);
        var en = await translator.TranslateAsync(parsed);

        Assert.Equal("01341", en.CertificateNo);
        Assert.Equal("3741803301198826", en.ArrangementNo);
        Assert.Equal("GP7-091089", en.ChassisNo);
        Assert.Equal("07/08/2026", en.DateOfRegistration);
        Assert.Equal("03/2015", en.FirstRegDate);
        Assert.Equal("10/03/2027", en.ExportScheduledDay);
        Assert.Equal("11/09/2026", en.IssueDate);
        Assert.Contains("Kurashiki", en.RegistrationNo, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Sa", en.RegistrationNo, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("9882", en.RegistrationNo);
        Assert.Equal("Subaru", en.MakerTrademark);
        Assert.Contains("DBA-GP7", en.Model, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("FB20", en.EngineModel);
        Assert.Equal("Sanyo Kogyo Co., Ltd.", en.NameOfOwner);
        Assert.Contains("Okayama", en.AddressOfOwner, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Kurashiki", en.AddressOfOwner, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("***", en.NameOfUser);
        Assert.Equal("Regular", en.ClassificationOfVehicle);
        Assert.Equal("Passenger", en.Use);
        Assert.Equal("Private", en.Purpose);
        Assert.Contains("Station Wagon", en.TypeOfBody, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[003]", en.TypeOfBody);
        Assert.Equal("5 persons", en.FixedNumber);
        Assert.Equal("- kg", en.MaximCarry);
        Assert.Equal("1,350 kg", en.Weight);
        Assert.Equal("1,625 kg", en.GrossWeight);
        Assert.Equal("1.99 L", en.EngineCapacity);
        Assert.Equal("Petrol", en.ClassificationOfFuel);
        Assert.Equal("16967", en.SpecificationNo);
        Assert.Equal("1167", en.ClassificationNo);
        Assert.Equal("442 cm", en.Length);
        Assert.Equal("174 cm", en.Width);
        Assert.Equal("146 cm", en.Height);
        Assert.Equal("820 kg", en.FfWeight);
        Assert.Equal("530 kg", en.RrWeight);
        Assert.False(string.IsNullOrWhiteSpace(en.Note));
    }

    [Fact]
    public async Task Generate_MiniWordTemplate_WritesDocx()
    {
        var gen = new EcjCertificateGeneratorService();
        var dir = Path.Combine(Path.GetTempPath(), "CarInvoiceEcjTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var template = gen.EnsureDefaultTemplate(dir);
            Assert.True(File.Exists(template));

            var cert = new EcjCertificate
            {
                CertificateNo = "01341",
                ArrangementNo = "3741803301198826",
                ChassisNo = "GP7-091089",
                MakerTrademark = "Subaru",
                Model = "[133] DBA-GP7",
                EngineModel = "FB20",
                ClassificationOfFuel = "Petrol",
                ExportScheduledDay = "10/03/2027",
                Note = EcjCodeTables.DefaultNote,
                IssueDate = "11/09/2026",
                AuthorityLine = EcjCodeTables.DefaultAuthorityLine,
            };

            var outPath = await gen.GenerateAsync(cert, template, dir);
            Assert.True(File.Exists(outPath));
            Assert.EndsWith(".docx", outPath, StringComparison.OrdinalIgnoreCase);

            using var zip = System.IO.Compression.ZipFile.OpenRead(outPath);
            using var stream = zip.GetEntry("word/document.xml")!.Open();
            using var reader = new StreamReader(stream);
            var xml = reader.ReadToEnd();
            Assert.Contains("<w:tbl", xml, StringComparison.Ordinal);
            Assert.Contains("GP7-091089", xml, StringComparison.Ordinal);
            Assert.DoesNotContain("{{ChassisNo}}", xml, StringComparison.Ordinal);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* ignore */ }
        }
    }

    private sealed class StubGlossary : IJapaneseTranslationService
    {
        private readonly Dictionary<string, string> _map = new(StringComparer.Ordinal)
        {
            ["スバル"] = "Subaru",
            ["山陽工業株式会社"] = "Sanyo Kogyo Co., Ltd.",
            ["岡山県"] = "Okayama Prefecture",
            ["倉敷市"] = "Kurashiki-shi",
            ["普通"] = "Regular",
            ["乗用"] = "Passenger",
            ["自家用"] = "Private",
            ["ステーションワゴン"] = "Station Wagon",
            ["ガソリン"] = "Petrol",
            ["株式会社"] = "Co., Ltd.",
        };

        public Task ReloadAsync(CancellationToken ct = default) => Task.CompletedTask;

        public Task<string> TranslateAsync(string text, bool keepOriginalInParentheses = true, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(text)) return Task.FromResult(text);
            if (_map.TryGetValue(text.Trim(), out var exact))
                return Task.FromResult(exact);

            var working = text;
            foreach (var (jp, en) in _map.OrderByDescending(kv => kv.Key.Length))
                working = working.Replace(jp, en, StringComparison.Ordinal);
            return Task.FromResult(working);
        }

        public Task AddOrUpdateTermAsync(string japanese, string english, string category, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
