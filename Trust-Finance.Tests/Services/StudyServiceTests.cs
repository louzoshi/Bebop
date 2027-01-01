using TrustFinance.App.Services;
using TrustFinance.Domain.Entities;
using TrustFinance.Domain.Studies;
using TrustFinance.Tests.Fixtures;

namespace TrustFinance.Tests.Services;

public class StudyServiceTests : IDisposable
{
    private static readonly DateOnly Today = new(2027, 1, 1);
    private readonly SqliteDatabase _db = new();
    private readonly StudyService _service;

    public StudyServiceTests() => _service = new StudyService(_db);

    public void Dispose() => _db.Dispose();

    private static StudyItem Item(int userId = 1, string title = "Curso de SQL", int total = 40,
        StudyUnit unit = StudyUnit.Lessons, DateOnly? due = null, string? link = null) =>
        new(title, StudyKind.Course, null, total, unit, due, link, userId);

    private async Task<StudyItem> CreateAsync(string title = "Curso de SQL", DateOnly? due = null)
    {
        (await _service.CreateAsync(Item(_db.Ada, title, due: due))).Success.Should().BeTrue();
        return await FindAsync(title);
    }

    private async Task<StudyItem> FindAsync(string title) =>
        (await _service.GetAllAsync(_db.Ada)).Single(s => s.Title == title);

    [Theory]
    [InlineData(1, 40)]   // today only
    [InlineData(7, 40)]   // one full week
    [InlineData(8, 20)]   // the 8th day opens a second week
    [InlineData(21, 14)]  // 40 / 3, rounded up
    public void The_Weekly_Pace_Should_Finish_On_Time(int days, int expected) =>
        Item(due: Today.AddDays(days - 1)).NeededPerWeek(Today).Should().Be(expected);

    [Fact]
    public void There_Is_No_Pace_Without_A_Deadline_Ahead()
    {
        Item().NeededPerWeek(Today).Should().BeNull();

        var late = Item(due: Today.AddDays(-1));
        late.NeededPerWeek(Today).Should().BeNull();
        late.IsLate(Today).Should().BeTrue();
        Item(due: Today).IsLate(Today).Should().BeFalse();
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///etc/passwd")]
    [InlineData("alura.com.br")]
    public void Only_Web_Links_Are_Accepted(string link) => Item(link: link).IsInvalid.Should().BeTrue();

    [Fact]
    public void A_Percentage_Is_Always_Out_Of_A_Hundred() =>
        Item(total: 0, unit: StudyUnit.Percent).Total.Should().Be(100);

    [Fact]
    public async Task Reaching_The_Total_Should_Finish_It_And_Going_Back_Should_Reopen_It()
    {
        var item = await CreateAsync();

        (await _service.SetProgressAsync(item.Id, _db.Ada, item.Version, 40, Today)).Success.Should().BeTrue();
        item = await FindAsync(item.Title);
        item.CompletedOn.Should().Be(Today);

        (await _service.SetProgressAsync(item.Id, _db.Ada, item.Version, 39, Today)).Success.Should().BeTrue();
        (await FindAsync(item.Title)).IsCompleted.Should().BeFalse();
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(41)]
    public async Task Progress_Outside_The_Total_Should_Be_Refused(int done)
    {
        var item = await CreateAsync();
        (await _service.SetProgressAsync(item.Id, _db.Ada, item.Version, done, Today)).Failed.Should().BeTrue();
        (await FindAsync(item.Title)).Done.Should().Be(0);
    }

    [Theory]
    [InlineData(9, StudyUnit.Lessons)]
    [InlineData(40, StudyUnit.Hours)]
    public async Task An_Edit_Should_Not_Contradict_The_Progress(int total, StudyUnit unit)
    {
        var item = await CreateAsync();
        await _service.SetProgressAsync(item.Id, _db.Ada, item.Version, 10, Today);
        item = await FindAsync(item.Title);

        (await _service.UpdateAsync(item.Id, _db.Ada, item.Version, item.Title, item.Kind, null, total, unit, null, null))
            .Failed.Should().BeTrue();
    }

    [Fact]
    public async Task A_Stale_Change_Should_Be_Refused()
    {
        var item = await CreateAsync();
        (await _service.SetProgressAsync(item.Id, _db.Ada, item.Version, 5, Today)).Success.Should().BeTrue();
        (await _service.SetProgressAsync(item.Id, _db.Ada, item.Version, 3, Today)).Failed.Should().BeTrue();
        (await FindAsync(item.Title)).Done.Should().Be(5);
    }

    [Fact]
    public async Task Another_User_Cannot_Reach_A_Study()
    {
        var item = await CreateAsync();

        (await _service.GetAllAsync(_db.Bob)).Should().BeEmpty();
        (await _service.SetProgressAsync(item.Id, _db.Bob, item.Version, 1, Today)).Failed.Should().BeTrue();
        (await _service.UpdateAsync(item.Id, _db.Bob, item.Version, "Outro", item.Kind, null, 40, item.Unit, null, null)).Failed.Should().BeTrue();
        (await _service.DeleteAsync(item.Id, _db.Bob)).Failed.Should().BeTrue();
        (await FindAsync(item.Title)).Done.Should().Be(0);
    }

    [Fact]
    public async Task Open_Ones_Come_First_And_The_Summary_Counts_This_Year()
    {
        var old = await CreateAsync("Ano passado");
        await _service.SetProgressAsync(old.Id, _db.Ada, old.Version, 40, new DateOnly(2026, 12, 31));
        var recent = await CreateAsync("Este ano");
        await _service.SetProgressAsync(recent.Id, _db.Ada, recent.Version, 40, Today);
        await CreateAsync("Sem prazo");
        await CreateAsync("Atrasado", Today.AddDays(-1));

        var items = await _service.GetAllAsync(_db.Ada);

        items.Select(i => i.Title).Should().Equal("Atrasado", "Sem prazo", "Este ano", "Ano passado");
        StudySummary.From(items, Today).Should().Be(new StudySummary(InProgress: 2, CompletedThisYear: 1, Late: 1));
    }
}
