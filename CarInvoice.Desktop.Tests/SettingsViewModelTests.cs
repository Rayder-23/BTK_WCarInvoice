using CarInvoice.Core.Entities;
using CarInvoice.Desktop.ViewModels;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CarInvoice.Desktop.Tests;

public class SettingsViewModelTests
{
    [Fact]
    public async Task DeleteChassis_ThenUndo_PutsTheSameRowBack()
    {
        await using var env = new TestEnvironment();
        var vm = env.SettingsPage();
        await vm.LoadAsync();
        var item = vm.ChassisLookups.First();
        var id = item.Id;

        await vm.DeleteChassisCommand.ExecuteAsync(item);
        Assert.False(await env.Db.ChassisCodeLookups.AsNoTracking().AnyAsync(c => c.Id == id));
        Assert.True(vm.HasUndo);

        await vm.UndoCommand.ExecuteAsync(null);
        Assert.True(await env.Db.ChassisCodeLookups.AsNoTracking().AnyAsync(c => c.Id == id));
        Assert.Contains(vm.ChassisLookups, c => c.Id == id);
        Assert.False(vm.HasUndo);
    }

    [Fact]
    public async Task DeleteGlossary_ThenUndo_PutsTheSameRowBack()
    {
        await using var env = new TestEnvironment();
        var vm = env.SettingsPage();
        await vm.LoadAsync();
        var item = vm.Glossary.First();
        var (id, term) = (item.Id, item.JapaneseTerm);

        await vm.DeleteGlossaryCommand.ExecuteAsync(item);
        Assert.False(await env.Db.JapaneseTermGlossary.AsNoTracking().AnyAsync(g => g.Id == id));

        await vm.UndoCommand.ExecuteAsync(null);
        var back = await env.Db.JapaneseTermGlossary.AsNoTracking().SingleAsync(g => g.Id == id);
        Assert.Equal(term, back.JapaneseTerm);
    }

    [Fact]
    public async Task DeleteBank_ThenUndo_RelinksInvoicesThatUsedIt()
    {
        await using var env = new TestEnvironment();
        var bank = new BankProfile { ProfileName = "Undo bank", BankName = "Test Bank" };
        env.Db.BankProfiles.Add(bank);
        var customer = new Customer { FullName = "Bank Undo Buyer" };
        var vehicle = new Vehicle { ChassisCode = "ZRR80", ChassisNumber = "0099887" };
        env.Db.Invoices.Add(new Invoice { InvoiceNumber = "UNDO-1", Customer = customer, Vehicle = vehicle, BankProfile = bank });
        await env.Db.SaveChangesAsync();
        env.Db.ChangeTracker.Clear();

        var vm = env.SettingsPage();
        await vm.LoadAsync();
        await vm.DeleteBankProfileCommand.ExecuteAsync(vm.BankProfiles.Single(b => b.Id == bank.Id));
        Assert.Null((await env.Db.Invoices.AsNoTracking().SingleAsync(i => i.InvoiceNumber == "UNDO-1")).BankProfileId);

        await vm.UndoCommand.ExecuteAsync(null);
        Assert.Equal(bank.Id, (await env.Db.Invoices.AsNoTracking().SingleAsync(i => i.InvoiceNumber == "UNDO-1")).BankProfileId);
        Assert.Contains(vm.BankProfiles, b => b.Id == bank.Id);
    }

    [Fact]
    public async Task UndoOffer_Expires()
    {
        var saved = ViewModelBase.UndoWindow;
        ViewModelBase.UndoWindow = TimeSpan.FromMilliseconds(150);
        try
        {
            await using var env = new TestEnvironment();
            var vm = env.SettingsPage();
            await vm.LoadAsync();
            await vm.DeleteGlossaryCommand.ExecuteAsync(vm.Glossary.First());
            Assert.True(vm.HasUndo);
            await TestEnvironment.WaitUntilAsync(() => !vm.HasUndo, 3000);
            Assert.False(vm.UndoCommand.CanExecute(null));
        }
        finally
        {
            ViewModelBase.UndoWindow = saved;
        }
    }

    [Fact]
    public async Task DeleteNotConfirmed_ChangesNothing()
    {
        await using var env = new TestEnvironment();
        ViewModelBase.ConfirmOverride = _ => false;
        var vm = env.SettingsPage();
        await vm.LoadAsync();
        var count = vm.ChassisLookups.Count;
        await vm.DeleteChassisCommand.ExecuteAsync(vm.ChassisLookups.First());
        Assert.Equal(count, await env.Db.ChassisCodeLookups.AsNoTracking().CountAsync());
        Assert.False(vm.HasUndo);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("zrr", true)]
    [InlineData("toyota noah", true)]  // every word must match some field
    [InlineData("toyota prius", false)]
    [InlineData("diesel", false)]
    public void ChassisFilter_MatchesAllWords_CaseInsensitive(string? filter, bool expected)
    {
        var row = new ChassisCodeLookup
        {
            ChassisCode = "ZRR80", DefaultMake = "TOYOTA", DefaultModel = "NOAH", DefaultFuelType = "PETROL", Notes = "7 seats"
        };
        Assert.Equal(expected, SettingsViewModel.MatchesChassisFilter(row, filter));
    }

    [Theory]
    [InlineData("パール", true)]
    [InlineData("pearl", true)]
    [InlineData("color", true)]
    [InlineData("black", false)]
    public void GlossaryFilter_MatchesJapaneseEnglishOrCategory(string filter, bool expected)
    {
        var row = new JapaneseTermGlossary { JapaneseTerm = "パールホワイト", EnglishTranslation = "Pearl White", Category = "Color" };
        Assert.Equal(expected, SettingsViewModel.MatchesGlossaryFilter(row, filter));
    }
}
