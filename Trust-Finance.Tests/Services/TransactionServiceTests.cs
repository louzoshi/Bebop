using Microsoft.EntityFrameworkCore;
using TrustFinance.App;
using TrustFinance.App.Services;
using TrustFinance.Domain.Entities;
using TrustFinance.Tests.Fixtures;

namespace TrustFinance.Tests.Services;

public class TransactionServiceTests : IDisposable
{
    private readonly SqliteDatabase _db = new();
    private readonly TransactionService _service;

    private static readonly DateOnly Today = new(2026, 9, 20);

    public TransactionServiceTests() => _service = new TransactionService(_db);

    public void Dispose() => _db.Dispose();

    private Transaction Tx(int categoryId, int userId,
        decimal amount = 100m, TransactionType type = TransactionType.Expense, string description = "Compra")
        => new(description, amount, Today, type, categoryId, _db.AccountFor(userId), userId);

    [Fact]
    public async Task Create_Should_Add_Transaction_For_User()
    {
        var category = await _db.AddCategoryAsync(_db.Ada);

        var result = await _service.CreateAsync(Tx(category.Id, _db.Ada, 42.50m));

        result.Success.Should().BeTrue();
        result.Value!.Id.Should().BePositive();
        result.Value.Amount.Should().Be(42.50m);
        result.Value.UserId.Should().Be(_db.Ada);
    }

    [Fact]
    public async Task Create_Should_Reject_A_Category_Owned_By_Somebody_Else()
    {
        var bobs = await _db.AddCategoryAsync(_db.Bob);

        var result = await _service.CreateAsync(Tx(bobs.Id, _db.Ada));

        result.Failed.Should().BeTrue();
        result.Messages.Should().ContainSingle().Which.Should().Contain("Categoria não encontrada");
    }

    [Theory]
    [InlineData(0, "Amount")]
    [InlineData(-10, "Amount")]
    public async Task Create_Should_Reject_A_Non_Positive_Amount(decimal amount, string key)
    {
        var category = await _db.AddCategoryAsync(_db.Ada);

        var result = await _service.CreateAsync(Tx(category.Id, _db.Ada, amount));

        result.Failed.Should().BeTrue();
        result.Notifications.Should().Contain(n => n.Key == key);
    }

    [Fact]
    public async Task Create_Should_Reject_A_Description_That_Is_Too_Short()
    {
        var category = await _db.AddCategoryAsync(_db.Ada);

        var result = await _service.CreateAsync(Tx(category.Id, _db.Ada, description: "x"));

        result.Failed.Should().BeTrue();
        result.Notifications.Should().Contain(n => n.Key == "Description");
    }

    [Fact]
    public async Task Create_Should_Persist_The_Type()
    {
        var category = await _db.AddCategoryAsync(_db.Ada);

        await _service.CreateAsync(Tx(category.Id, _db.Ada, 5000m, TransactionType.Income));

        var stored = (await _service.GetAllAsync(_db.Ada)).Single();
        stored.Type.Should().Be(TransactionType.Income);
    }

    [Fact]
    public async Task Amount_Should_Keep_Its_Cents_Through_The_Database()
    {
        var category = await _db.AddCategoryAsync(_db.Ada);

        await _service.CreateAsync(Tx(category.Id, _db.Ada, 1234.56m));

        (await _service.GetAllAsync(_db.Ada)).Single().Amount.Should().Be(1234.56m);
    }

    [Fact]
    public async Task Update_Should_Change_The_Type()
    {
        var category = await _db.AddCategoryAsync(_db.Ada);
        var created = (await _service.CreateAsync(Tx(category.Id, _db.Ada))).Value!;

        var result = await _service.UpdateAsync(
            created.Id, Tx(category.Id, _db.Ada, 100m, TransactionType.Income), created.Version);

        result.Success.Should().BeTrue();
        (await _service.GetByIdAsync(created.Id, _db.Ada))!.Type.Should().Be(TransactionType.Income);
    }

    [Fact]
    public async Task Update_Should_Not_Reach_Another_Users_Transaction()
    {
        var category = await _db.AddCategoryAsync(_db.Ada);
        var bobs = await _db.AddCategoryAsync(_db.Bob);
        var created = (await _service.CreateAsync(Tx(category.Id, _db.Ada))).Value!;

        var result = await _service.UpdateAsync(created.Id, Tx(bobs.Id, _db.Bob, 999m), created.Version);

        result.Failed.Should().BeTrue();
        (await _service.GetByIdAsync(created.Id, _db.Ada))!.Amount.Should().Be(100m);
    }

    [Fact]
    public async Task Delete_Should_Not_Reach_Another_Users_Transaction()
    {
        var category = await _db.AddCategoryAsync(_db.Ada);
        var created = (await _service.CreateAsync(Tx(category.Id, _db.Ada))).Value!;

        (await _service.DeleteAsync(created.Id, _db.Bob)).Failed.Should().BeTrue();
        (await _service.GetByIdAsync(created.Id, _db.Ada)).Should().NotBeNull();
    }

    [Fact]
    public async Task GetAll_Should_List_Newest_First()
    {
        var category = await _db.AddCategoryAsync(_db.Ada);

        await _service.CreateAsync(new Transaction("Antiga", 10m, Today.AddDays(-5), TransactionType.Expense, category.Id, _db.AccountFor(_db.Ada), _db.Ada));
        await _service.CreateAsync(new Transaction("Nova", 20m, Today, TransactionType.Expense, category.Id, _db.AccountFor(_db.Ada), _db.Ada));

        var all = await _service.GetAllAsync(_db.Ada);

        all.Select(t => t.Description).Should().Equal("Nova", "Antiga");
    }

    [Fact]
    public async Task Get_Should_Keep_Both_Ends_Of_The_Period_And_Drop_The_Rest()
    {
        var category = await _db.AddCategoryAsync(_db.Ada);
        foreach (var day in new[] { 31, 1, 15, 30 })
        {
            var date = day == 31 ? new DateOnly(2026, 8, 31) : new DateOnly(2026, 9, day);
            await _service.CreateAsync(new Transaction($"Dia {day}", 10m, date, TransactionType.Expense, category.Id, _db.AccountFor(_db.Ada), _db.Ada));
        }
        await _service.CreateAsync(new Transaction("Outubro", 10m, new DateOnly(2026, 10, 1), TransactionType.Expense, category.Id, _db.AccountFor(_db.Ada), _db.Ada));

        var september = await _service.GetAsync(_db.Ada, Period.ThisMonth(Today));

        september.Select(t => t.Description).Should().Equal("Dia 30", "Dia 15", "Dia 1");
    }

    [Fact]
    public async Task Get_Should_Treat_An_Open_End_As_Unbounded()
    {
        var category = await _db.AddCategoryAsync(_db.Ada);
        await _service.CreateAsync(new Transaction("Antiga", 10m, new DateOnly(2020, 1, 1), TransactionType.Expense, category.Id, _db.AccountFor(_db.Ada), _db.Ada));
        await _service.CreateAsync(new Transaction("Nova", 10m, Today, TransactionType.Expense, category.Id, _db.AccountFor(_db.Ada), _db.Ada));

        (await _service.GetAsync(_db.Ada, new Period(new DateOnly(2026, 1, 1), null))).Should().ContainSingle(t => t.Description == "Nova");
        (await _service.GetAsync(_db.Ada, new Period(null, new DateOnly(2025, 12, 31)))).Should().ContainSingle(t => t.Description == "Antiga");
        (await _service.GetAsync(_db.Ada, Period.All)).Should().HaveCount(2);
    }

    [Fact]
    public async Task Get_Should_Not_Leak_Another_Users_Rows_Into_A_Period()
    {
        var bobs = await _db.AddCategoryAsync(_db.Bob);
        await _db.AddTransactionAsync(_db.Bob, bobs.Id, date: Today);

        (await _service.GetAsync(_db.Ada, Period.ThisMonth(Today))).Should().BeEmpty();
    }

    [Fact]
    public async Task Deleting_A_Category_With_Transactions_Should_Be_Refused()
    {
        var category = await _db.AddCategoryAsync(_db.Ada);
        await _service.CreateAsync(Tx(category.Id, _db.Ada));

        var categories = new CategoryService(_db);
        var result = await categories.DeleteAsync(category.Id, _db.Ada);

        result.Failed.Should().BeTrue();
        result.Messages.Should().ContainSingle().Which.Should().Contain("mova os lançamentos");
        (await _service.GetAllAsync(_db.Ada)).Should().ContainSingle("history is never deleted with its category");
    }

    [Fact]
    public async Task The_Database_Should_Refuse_To_Cascade_A_Category_Into_Its_Transactions()
    {
        var category = await _db.AddCategoryAsync(_db.Ada);
        await _service.CreateAsync(Tx(category.Id, _db.Ada));

        await using var db = _db.CreateDbContext();
        db.Categories.Remove(await db.Categories.SingleAsync(c => c.Id == category.Id));

        await FluentActions.Awaiting(() => db.SaveChangesAsync()).Should().ThrowAsync<DbUpdateException>();
    }
}

public class LastCategoryTests : IDisposable
{
    private readonly SqliteDatabase _db = new();
    private readonly TransactionService _service;

    public LastCategoryTests() => _service = new TransactionService(_db);

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task Should_Be_Null_With_No_Entries()
    {
        (await _service.LastCategoryAsync(_db.Ada, TransactionType.Expense)).Should().BeNull();
    }

    [Fact]
    public async Task Should_Follow_The_Type_And_The_Most_Recent_Entry()
    {
        var food = await _db.AddCategoryAsync(_db.Ada, "Alimentação");
        var market = await _db.AddCategoryAsync(_db.Ada, "Mercado");
        var salary = await _db.AddCategoryAsync(_db.Ada, "Salário");

        await _db.AddTransactionAsync(_db.Ada, food.Id);
        await _db.AddTransactionAsync(_db.Ada, salary.Id, type: TransactionType.Income);
        await _db.AddTransactionAsync(_db.Ada, market.Id);

        (await _service.LastCategoryAsync(_db.Ada, TransactionType.Expense)).Should().Be(market.Id);
        (await _service.LastCategoryAsync(_db.Ada, TransactionType.Income)).Should().Be(salary.Id);
    }

    [Fact]
    public async Task A_Recent_Transfer_Should_Not_Change_The_Suggestion()
    {
        var market = await _db.AddCategoryAsync(_db.Ada, "Mercado");
        var moves = await _db.AddCategoryAsync(_db.Ada, "Transferências");
        var savings = new Account("Poupança", AccountKind.Savings, _db.Ada);
        await using (var db = _db.CreateDbContext())
        {
            db.Accounts.Add(savings);
            await db.SaveChangesAsync();
        }

        await _db.AddTransactionAsync(_db.Ada, market.Id);
        var (outgoing, incoming) = Transaction.Transfer("Guardar", 50m, new DateOnly(2026, 9, 11), moves.Id, _db.AdaAccount, savings.Id, _db.Ada);
        (await _service.CreateTransferAsync(outgoing, incoming)).Success.Should().BeTrue();

        (await _service.LastCategoryAsync(_db.Ada, TransactionType.Expense)).Should().Be(market.Id);
        (await _service.LastCategoryAsync(_db.Ada, TransactionType.Income)).Should().BeNull();
    }

    [Fact]
    public async Task Should_Not_See_Other_Users()
    {
        var bobs = await _db.AddCategoryAsync(_db.Bob);
        await _db.AddTransactionAsync(_db.Bob, bobs.Id);

        (await _service.LastCategoryAsync(_db.Ada, TransactionType.Expense)).Should().BeNull();
    }
}
