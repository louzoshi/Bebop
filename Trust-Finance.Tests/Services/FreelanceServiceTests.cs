using TrustFinance.App.Services;
using TrustFinance.Domain.Entities;
using TrustFinance.Tests.Fixtures;

namespace TrustFinance.Tests.Services;

public class FreelanceServiceTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 12, 3);
    private readonly SqliteDatabase _db = new();
    private readonly FreelanceService _service;
    private readonly TransactionService _transactions;
    private readonly CategoryService _categories;

    public FreelanceServiceTests()
    {
        var clock = new FixedClock(Today);
        _categories = new CategoryService(_db);
        _transactions = new TransactionService(_db);
        _service = new FreelanceService(_db, _categories, new AccountService(_db, clock));
    }

    public void Dispose() => _db.Dispose();

    private async Task<FreelanceJob> CreateAsync(int userId, decimal amount = 2500m)
    {
        var result = await _service.CreateAsync(new FreelanceJob("Padaria do Zé", "Site institucional", amount, Today.AddDays(10), null, userId));
        result.Success.Should().BeTrue();
        return result.Value!;
    }

    [Fact]
    public async Task Paying_Should_Post_An_Income_In_The_Freelas_Category()
    {
        var job = await CreateAsync(_db.Ada);

        (await _service.MarkPaidAsync(job.Id, _db.Ada, Today)).Success.Should().BeTrue();

        var income = (await _transactions.GetAllAsync(_db.Ada)).Should().ContainSingle().Subject;
        income.Type.Should().Be(TransactionType.Income);
        income.Amount.Should().Be(2500m);
        income.Date.Should().Be(Today);
        income.Description.Should().Be("Freela: Site institucional (Padaria do Zé)");
        income.AccountId.Should().Be(_db.AdaAccount);
        (await _categories.GetByIdAsync(income.CategoryId, _db.Ada))!.Slug.Should().Be("freelas");

        var paid = (await _service.GetByIdAsync(job.Id, _db.Ada))!;
        paid.Status.Should().Be(FreelanceStatus.Paid);
        paid.TransactionId.Should().Be(income.Id);
    }

    [Fact]
    public async Task Paying_Twice_Should_Post_Once()
    {
        var job = await CreateAsync(_db.Ada);
        await _service.MarkPaidAsync(job.Id, _db.Ada, Today);

        (await _service.MarkPaidAsync(job.Id, _db.Ada, Today)).Failed.Should().BeTrue();
        (await _transactions.GetAllAsync(_db.Ada)).Should().ContainSingle();
    }

    [Fact]
    public async Task Undoing_A_Payment_Should_Remove_Its_Income()
    {
        var job = await CreateAsync(_db.Ada);
        await _service.MarkPaidAsync(job.Id, _db.Ada, Today);

        (await _service.UndoPaymentAsync(job.Id, _db.Ada)).Success.Should().BeTrue();

        (await _transactions.GetAllAsync(_db.Ada)).Should().BeEmpty();
        var back = (await _service.GetByIdAsync(job.Id, _db.Ada))!;
        back.Status.Should().Be(FreelanceStatus.Delivered);
        back.TransactionId.Should().BeNull();
    }

    [Fact]
    public async Task Deleting_A_Paid_Job_Should_Keep_The_Income()
    {
        var job = await CreateAsync(_db.Ada);
        await _service.MarkPaidAsync(job.Id, _db.Ada, Today);

        (await _service.DeleteAsync(job.Id, _db.Ada)).Success.Should().BeTrue();

        (await _service.GetAllAsync(_db.Ada)).Should().BeEmpty();
        (await _transactions.GetAllAsync(_db.Ada)).Should().ContainSingle("the money did come in");
    }

    [Fact]
    public async Task Deleting_The_Income_By_Hand_Should_Leave_The_Job_Paid()
    {
        var job = await CreateAsync(_db.Ada);
        await _service.MarkPaidAsync(job.Id, _db.Ada, Today);
        var income = (await _transactions.GetAllAsync(_db.Ada)).Single();

        (await _transactions.DeleteAsync(income.Id, _db.Ada)).Success.Should().BeTrue();

        var still = (await _service.GetByIdAsync(job.Id, _db.Ada))!;
        still.Status.Should().Be(FreelanceStatus.Paid);
        still.TransactionId.Should().BeNull();
    }

    [Fact]
    public async Task Paying_Should_Recreate_A_Deleted_Freelas_Category()
    {
        await _categories.EnsureDefaultsAsync(_db.Ada);
        var freelas = (await _categories.GetAllAsync(_db.Ada)).Single(c => c.Slug == "freelas");
        await _categories.DeleteAsync(freelas.Id, _db.Ada);
        var job = await CreateAsync(_db.Ada);

        (await _service.MarkPaidAsync(job.Id, _db.Ada, Today)).Success.Should().BeTrue();

        (await _categories.GetAllAsync(_db.Ada)).Should().Contain(c => c.Slug == "freelas");
    }

    [Fact]
    public async Task Another_User_Cannot_Reach_A_Job()
    {
        var job = await CreateAsync(_db.Ada);

        (await _service.GetAllAsync(_db.Bob)).Should().BeEmpty();
        (await _service.MarkPaidAsync(job.Id, _db.Bob, Today)).Failed.Should().BeTrue();
        (await _service.MoveAsync(job.Id, _db.Bob, FreelanceStatus.InProgress)).Failed.Should().BeTrue();
        (await _service.UpdateAsync(job.Id, _db.Bob, job.Version, "X Y", "Z W", 1m, null, null)).Failed.Should().BeTrue();
        (await _service.DeleteAsync(job.Id, _db.Bob)).Failed.Should().BeTrue();
        (await _transactions.GetAllAsync(_db.Bob)).Should().BeEmpty();
    }

    [Fact]
    public async Task A_Stale_Edit_Should_Be_Refused()
    {
        var job = await CreateAsync(_db.Ada);
        var opened = (await _service.GetByIdAsync(job.Id, _db.Ada))!;

        (await _service.UpdateAsync(job.Id, _db.Ada, opened.Version, "Padaria do Zé", "Site novo", 2600m, null, null)).Success.Should().BeTrue();
        (await _service.UpdateAsync(job.Id, _db.Ada, opened.Version, "Padaria do Zé", "Outro", 2700m, null, null)).Failed.Should().BeTrue();

        (await _service.GetByIdAsync(job.Id, _db.Ada))!.Title.Should().Be("Site novo");
    }

    [Fact]
    public async Task Open_Jobs_Should_Be_Listed_First_By_Deadline()
    {
        var later = await _service.CreateAsync(new FreelanceJob("Cliente A", "Depois", 100m, Today.AddDays(20), null, _db.Ada));
        var sooner = await _service.CreateAsync(new FreelanceJob("Cliente B", "Antes", 100m, Today.AddDays(2), null, _db.Ada));
        var done = await _service.CreateAsync(new FreelanceJob("Cliente C", "Pago", 100m, Today.AddDays(1), null, _db.Ada));
        await _service.MarkPaidAsync(done.Value!.Id, _db.Ada, Today);

        (await _service.GetAllAsync(_db.Ada)).Select(j => j.Title).Should().Equal("Antes", "Depois", "Pago");
    }
}
