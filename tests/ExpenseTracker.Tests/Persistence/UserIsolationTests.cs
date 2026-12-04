using ExpenseTracker.Core.Application.Interfaces;
using ExpenseTracker.Core.Domain.Entities;
using ExpenseTracker.Core.Domain.Enums;
using ExpenseTracker.Infrastructure.Persistence.Context;
using ExpenseTracker.Infrastructure.Persistence.Repositories;
using ExpenseTracker.Infrastructure.Persistence.Seed;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Tests.Persistence;

public class UserIsolationTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly TestUser _user = new();
    private readonly TestFactory _factory;

    public UserIsolationTests()
    {
        _connection.Open();
        // SQL Server functions used by column defaults.
        _connection.CreateFunction("SUSER_SNAME", () => "test");
        _connection.CreateFunction("SYSUTCDATETIME", () => DateTime.UtcNow);
        _factory = new TestFactory(_connection, _user);
        using var context = _factory.CreateDbContext();
        context.Database.EnsureCreated();
    }

    public void Dispose() => _connection.Dispose();

    private async Task<int> AddCategoryAsync(string userId, string name)
    {
        _user.UserId = userId;
        var repo = new Repository<Category>(_factory);
        var category = new Category { Name = name };
        await repo.AddAsync(category);
        return category.Id;
    }

    [Fact]
    public async Task IncomeSource_KeepsItsAccountAndAutomaticConfirmation()
    {
        _user.UserId = "user-a";
        var account = new Account { Name = "Banco", Currency = Currency.DOP };
        await new Repository<Account>(_factory).AddAsync(account);
        var repo = new IncomeSourceRepository(_factory);
        var source = new IncomeSource { Name = "Sueldo", StartDate = new DateOnly(2026, 1, 1) };
        source.Revisions.Add(new IncomeSourceRevision
        {
            EffectiveFrom = new DateOnly(2026, 1, 1), Amount = 100m, Frequency = Frequency.Biweekly, FirstPayDay = 5, SecondPayDay = 20
        });
        await repo.SaveAsync(source);

        source.DefaultAccountId = account.Id;
        source.AutoConfirm = true;
        await repo.SaveAsync(source);

        var saved = Assert.Single(await repo.GetAllWithRevisionsAsync());
        Assert.True(saved.AutoConfirm);
        Assert.Equal(account.Id, saved.DefaultAccountId);
        Assert.Equal(5, saved.Revisions.Single().FirstPayDay);
        Assert.Equal(20, saved.Revisions.Single().SecondPayDay);
    }

    [Fact]
    public async Task List_ReturnsOnlyCurrentUserRows()
    {
        await AddCategoryAsync("user-a", "Comida");
        await AddCategoryAsync("user-b", "Comida");
        await AddCategoryAsync("user-b", "Salud");

        var repo = new Repository<Category>(_factory);

        _user.UserId = "user-a";
        Assert.Single(await repo.ListAsync());

        _user.UserId = "user-b";
        Assert.Equal(2, (await repo.ListAsync()).Count);
    }

    [Fact]
    public async Task GetById_OfAnotherUser_ReturnsNull()
    {
        var idOfA = await AddCategoryAsync("user-a", "Comida");

        _user.UserId = "user-b";
        var repo = new Repository<Category>(_factory);

        Assert.Null(await repo.GetByIdAsync(idOfA));
    }

    [Fact]
    public async Task Update_AndDelete_OfAnotherUser_Throw()
    {
        var idOfA = await AddCategoryAsync("user-a", "Comida");

        _user.UserId = "user-b";
        var repo = new Repository<Category>(_factory);
        var foreign = new Category { Id = idOfA, Name = "Hackeado" };

        await Assert.ThrowsAsync<InvalidOperationException>(() => repo.UpdateAsync(foreign));
        await Assert.ThrowsAsync<InvalidOperationException>(() => repo.DeleteAsync(foreign));

        _user.UserId = "user-a";
        Assert.Equal("Comida", (await repo.GetByIdAsync(idOfA))!.Name);
    }

    [Fact]
    public async Task Add_AssignsUserIdAndAuditDates()
    {
        var id = await AddCategoryAsync("user-a", "Comida");

        var saved = await new Repository<Category>(_factory).GetByIdAsync(id);

        Assert.Equal("user-a", saved!.UserId);
        Assert.NotEqual(default, saved.CreatedAtUtc);
        Assert.Null(saved.UpdatedAtUtc);
    }

    [Fact]
    public async Task Update_KeepsOwnerAndSetsUpdatedDate()
    {
        var id = await AddCategoryAsync("user-a", "Comida");
        var repo = new Repository<Category>(_factory);

        var entity = (await repo.GetByIdAsync(id))!;
        entity.Name = "Supermercado";
        entity.UserId = "user-b"; // tampering must be ignored
        await repo.UpdateAsync(entity);

        var saved = (await repo.GetByIdAsync(id))!;
        Assert.Equal("Supermercado", saved.Name);
        Assert.Equal("user-a", saved.UserId);
        Assert.NotNull(saved.UpdatedAtUtc);
    }

    [Fact]
    public async Task AddPayment_ToAnotherUsersDebt_Throws()
    {
        _user.UserId = "user-a";
        var debtRepo = new DebtRepository(_factory);
        var debt = new Debt { Name = "Prestamo", OriginalAmount = 1000m };
        await debtRepo.AddAsync(debt);

        _user.UserId = "user-b";
        var payment = new DebtPayment { DebtId = debt.Id, Amount = 10m, Date = new DateOnly(2026, 1, 1) };

        await Assert.ThrowsAsync<InvalidOperationException>(() => debtRepo.AddPaymentAsync(payment));
    }

    [Fact]
    public async Task ExpenseRepository_FiltersByRange_AndTheTemplatesByActivity()
    {
        var categoryId = await AddCategoryAsync("user-a", "Comida");
        var repo = new ExpenseRepository(_factory);

        await repo.AddAsync(new Expense { Name = "Super", Amount = 100, AmountInBase = 100, CategoryId = categoryId, Date = new DateOnly(2026, 11, 5) });
        await repo.AddAsync(new Expense { Name = "Old", Amount = 100, AmountInBase = 100, CategoryId = categoryId, Date = new DateOnly(2026, 10, 5) });
        var templates = new RecurringExpenseRepository(_factory);
        await templates.AddAsync(new RecurringExpense
        {
            Name = "Netflix", Amount = 10, CategoryId = categoryId, Frequency = Frequency.Monthly, StartDate = new DateOnly(2026, 1, 15)
        });
        await templates.AddAsync(new RecurringExpense
        {
            Name = "Ended", Amount = 10, CategoryId = categoryId, Frequency = Frequency.Monthly,
            StartDate = new DateOnly(2026, 1, 1), EndDate = new DateOnly(2026, 6, 1)
        });
        await templates.AddAsync(new RecurringExpense
        {
            Name = "Paused", Amount = 10, CategoryId = categoryId, Frequency = Frequency.Monthly, StartDate = new DateOnly(2026, 1, 1), IsActive = false
        });

        var inRange = await repo.GetByRangeAsync(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));
        var active = await templates.GetActiveAsync(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));

        Assert.Equal("Super", Assert.Single(inRange).Name);
        Assert.Equal("Comida", inRange[0].Category!.Name);
        Assert.Equal("Netflix", Assert.Single(active).Name);
    }

    [Fact]
    public async Task Seeder_CreatesSettingsAndDefaultCategories_Once()
    {
        _user.UserId = string.Empty; // a just-registered user is not the current user
        var seeder = new UserDataSeeder(_factory, new ExpenseTracker.Tests.Fakes.FixedDateProvider(new DateOnly(2026, 12, 2)));

        await seeder.SeedDefaultsForUserAsync("new-user");
        await seeder.SeedDefaultsForUserAsync("new-user");

        _user.UserId = "new-user";
        await using var context = _factory.CreateDbContext();
        var categories = await context.Categories.ToListAsync();
        var settings = await context.UserSettings.SingleAsync();

        Assert.Equal(9, categories.Count);
        Assert.DoesNotContain(categories, c => c.Name == "Ahorro"); // savings is not an expense
        Assert.All(categories, c => Assert.False(string.IsNullOrWhiteSpace(c.Icon)));
        var wallet = await context.Accounts.SingleAsync();   // seeded once, even though the seeder ran twice
        Assert.Equal("Efectivo", wallet.Name);
        Assert.Equal(AccountType.Cash, wallet.AccountType);
        Assert.Equal(Currency.DOP, settings.BaseCurrency);
        Assert.Equal("es-DO", settings.CultureName);
    }

    private sealed class TestUser : ICurrentUserService
    {
        public string UserId { get; set; } = string.Empty;
    }

    private sealed class TestFactory : IDbContextFactory<AppDbContext>
    {
        private readonly DbContextOptions<AppDbContext> _options;
        private readonly ICurrentUserService _user;

        public TestFactory(SqliteConnection connection, ICurrentUserService user)
        {
            _user = user;
            _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        }

        public AppDbContext CreateDbContext() => new(_options, _user);
    }
}
