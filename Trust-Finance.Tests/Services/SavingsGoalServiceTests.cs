using TrustFinance.App.Services;
using TrustFinance.Domain.Entities;
using TrustFinance.Tests.Fixtures;

namespace TrustFinance.Tests.Services;

public class SavingsGoalServiceTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 12, 3);
    private readonly SqliteDatabase _db = new();
    private readonly SavingsGoalService _service;

    public SavingsGoalServiceTests() => _service = new SavingsGoalService(_db, new FixedClock(Today));

    public void Dispose() => _db.Dispose();

    private async Task<SavingsGoal> CreateAsync(int userId, string name = "Notebook", decimal target = 6000m, DateOnly? date = null, decimal saved = 0m)
    {
        var result = await _service.CreateAsync(new SavingsGoal(name, target, date, saved, userId));
        result.Success.Should().BeTrue();
        return result.Value!;
    }

    [Fact]
    public async Task Plans_Should_Use_The_Real_Surplus()
    {
        var category = await _db.AddCategoryAsync(_db.Ada);
        await _db.AddTransactionAsync(_db.Ada, category.Id, 3000m, TransactionType.Income, new DateOnly(2026, 11, 5));
        await _db.AddTransactionAsync(_db.Ada, category.Id, 1000m, TransactionType.Expense, new DateOnly(2026, 11, 8));
        await CreateAsync(_db.Ada, target: 4000m, date: new DateOnly(2027, 1, 31));

        var (goals, surplus) = await _service.GetPlansAsync(_db.Ada);

        surplus.Should().Be(2000m);
        var plan = goals.Should().ContainSingle().Subject.Plan;
        plan.NeededPerMonth.Should().Be(2000m);
        plan.OnTrack.Should().BeTrue();
    }

    [Fact]
    public async Task Depositing_Should_Move_The_Saved_Amount_Both_Ways()
    {
        var goal = await CreateAsync(_db.Ada, saved: 100m);

        (await _service.DepositAsync(goal.Id, _db.Ada, 250m)).Success.Should().BeTrue();
        (await _service.DepositAsync(goal.Id, _db.Ada, -50m)).Success.Should().BeTrue();
        (await _service.DepositAsync(goal.Id, _db.Ada, -1000m)).Failed.Should().BeTrue();

        (await _service.GetAllAsync(_db.Ada)).Single().SavedAmount.Should().Be(300m);
    }

    [Fact]
    public async Task A_Stale_Edit_Should_Be_Refused()
    {
        var goal = await CreateAsync(_db.Ada);
        var opened = (await _service.GetAllAsync(_db.Ada)).Single();

        (await _service.UpdateAsync(goal.Id, _db.Ada, opened.Version, "Notebook novo", 7000m, null)).Success.Should().BeTrue();
        (await _service.UpdateAsync(goal.Id, _db.Ada, opened.Version, "Outro", 1m, null)).Failed.Should().BeTrue();

        (await _service.GetAllAsync(_db.Ada)).Single().Name.Should().Be("Notebook novo");
    }

    [Fact]
    public async Task Another_User_Cannot_Reach_A_Goal()
    {
        var goal = await CreateAsync(_db.Ada);

        (await _service.GetAllAsync(_db.Bob)).Should().BeEmpty();
        (await _service.DepositAsync(goal.Id, _db.Bob, 10m)).Failed.Should().BeTrue();
        (await _service.UpdateAsync(goal.Id, _db.Bob, goal.Version, "X Y", 1m, null)).Failed.Should().BeTrue();
        (await _service.DeleteAsync(goal.Id, _db.Bob)).Failed.Should().BeTrue();
        (await _service.GetAllAsync(_db.Ada)).Should().ContainSingle();
    }

    [Fact]
    public async Task Goals_With_A_Date_Come_First_Soonest_First()
    {
        await CreateAsync(_db.Ada, "Sem data");
        await CreateAsync(_db.Ada, "Julho", date: new DateOnly(2027, 7, 1));
        await CreateAsync(_db.Ada, "Março", date: new DateOnly(2027, 3, 1));

        (await _service.GetAllAsync(_db.Ada)).Select(g => g.Name).Should().Equal("Março", "Julho", "Sem data");
    }
}
