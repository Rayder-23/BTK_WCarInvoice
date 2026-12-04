using CarInvoice.Core.Entities;
using CarInvoice.Core.Seed;
using CarInvoice.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CarInvoice.Core.Tests;

public class SeedColorCasingTests
{
    [Fact]
    public void Seed_color_translations_are_uppercase()
    {
        var colors = SeedData.GlossaryTerms
            .Where(t => string.Equals(t.Category, "Color", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.NotEmpty(colors);
        Assert.Contains(colors, t => t.EnglishTranslation == "PEARL WHITE");
        Assert.Contains(colors, t => t.EnglishTranslation == "WHITE");
        Assert.Contains(colors, t => t.EnglishTranslation == "NAVY BLUE");
        Assert.Contains(colors, t => t.EnglishTranslation == "WINE RED");
        Assert.All(colors, t =>
        {
            Assert.False(string.IsNullOrWhiteSpace(t.EnglishTranslation));
            Assert.Equal(t.EnglishTranslation!.ToUpperInvariant(), t.EnglishTranslation);
        });
    }

    [Fact]
    public async Task Normalize_rewrites_title_case_seed_colors_and_leaves_custom_wording()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options);
        await db.Database.EnsureCreatedAsync();

        var pearl = await db.JapaneseTermGlossary.SingleAsync(g => g.JapaneseTerm == "パールホワイト");
        Assert.Equal("PEARL WHITE", pearl.EnglishTranslation);

        pearl.EnglishTranslation = "Pearl White";
        db.JapaneseTermGlossary.Add(new JapaneseTermGlossary
        {
            JapaneseTerm = "カスタム色",
            EnglishTranslation = "Nardo Grey",
            Category = "Color"
        });
        var history = await db.JapaneseTermGlossary.FirstAsync(g => g.Category == "Condition/History");
        var historyBefore = history.EnglishTranslation;
        await db.SaveChangesAsync();

        var changed = await DatabaseInitializer.NormalizeSeedColorCasingAsync(db);
        Assert.True(changed >= 1);

        await db.Entry(pearl).ReloadAsync();
        Assert.Equal("PEARL WHITE", pearl.EnglishTranslation);

        var custom = await db.JapaneseTermGlossary.SingleAsync(g => g.JapaneseTerm == "カスタム色");
        Assert.Equal("Nardo Grey", custom.EnglishTranslation);

        await db.Entry(history).ReloadAsync();
        Assert.Equal(historyBefore, history.EnglishTranslation);
    }
}
