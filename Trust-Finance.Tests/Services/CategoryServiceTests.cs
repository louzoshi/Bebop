using Microsoft.EntityFrameworkCore;
using TrustFinance.Data;
using TrustFinance.Domain.Entities;
using TrustFinance.App.Services;
using TrustFinance.Tests.Fixtures;

namespace TrustFinance.Tests.Services;

public class CategoryServiceTests : IDisposable
{
    private readonly SqliteDatabase _db = new();
    private readonly CategoryService _service;

    public CategoryServiceTests() => _service = new CategoryService(_db);

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task Create_Should_Derive_The_Slug_From_The_Name()
    {
        var result = await _service.CreateAsync("Alimentação ", _db.Ada);

        result.Success.Should().BeTrue();
        result.Value!.Name.Should().Be("Alimentação");
        result.Value.Slug.Should().Be("alimentacao");
        result.Value.UserId.Should().Be(_db.Ada);
    }

    [Fact]
    public async Task Create_Should_Reject_A_Name_That_Is_Too_Short()
    {
        var result = await _service.CreateAsync("A", _db.Ada);

        result.Failed.Should().BeTrue();
        result.Notifications.Should().ContainSingle(n => n.Key == "Name");
    }

    [Fact]
    public async Task Create_Should_Fail_When_The_Name_Collides_For_The_Same_User()
    {
        await _service.CreateAsync("Alimentação", _db.Ada);

        var result = await _service.CreateAsync("alimentacao", _db.Ada);

        result.Failed.Should().BeTrue();
        result.Messages.Should().ContainSingle().Which.Should().Contain("Já existe");
    }

    [Fact]
    public async Task Create_Should_Allow_The_Same_Name_For_Different_Users()
    {
        await _service.CreateAsync("Alimentação", _db.Ada);

        var result = await _service.CreateAsync("Alimentação", _db.Bob);

        result.Success.Should().BeTrue();
    }

    [Fact]
    public async Task GetAll_Should_Return_Only_The_Callers_Categories()
    {
        await _service.CreateAsync("Mercado", _db.Ada);
        await _service.CreateAsync("Lazer", _db.Bob);

        var categories = await _service.GetAllAsync(_db.Ada);

        categories.Should().ContainSingle().Which.Name.Should().Be("Mercado");
    }

    [Fact]
    public async Task GetById_Should_Not_Reach_Another_Users_Category()
    {
        var created = (await _service.CreateAsync("Mercado", _db.Ada)).Value!;

        (await _service.GetByIdAsync(created.Id, _db.Bob)).Should().BeNull();
    }

    [Fact]
    public async Task Update_Should_Not_Reach_Another_Users_Category()
    {
        var created = (await _service.CreateAsync("Mercado", _db.Ada)).Value!;

        var result = await _service.UpdateAsync(created.Id, "Outro", _db.Bob);

        result.Failed.Should().BeTrue();
        result.Messages.Should().ContainSingle().Which.Should().Contain("não encontrada");
    }

    [Fact]
    public async Task Delete_Should_Not_Reach_Another_Users_Category()
    {
        var created = (await _service.CreateAsync("Mercado", _db.Ada)).Value!;

        (await _service.DeleteAsync(created.Id, _db.Bob)).Failed.Should().BeTrue();
        (await _service.GetByIdAsync(created.Id, _db.Ada)).Should().NotBeNull();
    }

    [Fact]
    public async Task Update_Should_Allow_Keeping_The_Same_Name()
    {
        var created = (await _service.CreateAsync("Mercado", _db.Ada)).Value!;

        (await _service.UpdateAsync(created.Id, "Mercado", _db.Ada)).Success.Should().BeTrue();
    }

    [Fact]
    public async Task Update_Should_Fail_When_Renaming_Onto_Another_Category()
    {
        await _service.CreateAsync("Mercado", _db.Ada);
        var lazer = (await _service.CreateAsync("Lazer", _db.Ada)).Value!;

        var result = await _service.UpdateAsync(lazer.Id, "Mercado", _db.Ada);

        result.Failed.Should().BeTrue();
        result.Messages.Should().ContainSingle().Which.Should().Contain("Já existe");
    }
}

public class CategoryDefaultsTests : IDisposable
{
    private readonly SqliteDatabase _db = new();
    private readonly CategoryService _service;

    public CategoryDefaultsTests() => _service = new CategoryService(_db);

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task EnsureDefaults_Should_Seed_A_User_With_None()
    {
        await _service.EnsureDefaultsAsync(_db.Ada);

        var names = (await _service.GetAllAsync(_db.Ada)).Select(c => c.Name);
        names.Should().BeEquivalentTo(CategoryService.Defaults);
    }

    [Fact]
    public async Task EnsureDefaults_Should_Leave_A_User_With_Categories_Alone()
    {
        await _service.CreateAsync("Viagem", _db.Ada);

        await _service.EnsureDefaultsAsync(_db.Ada);
        await _service.EnsureDefaultsAsync(_db.Ada);

        (await _service.GetAllAsync(_db.Ada)).Select(c => c.Name).Should().Equal("Viagem");
    }

    [Fact]
    public async Task EnsureDefaults_Should_Not_Touch_Other_Users()
    {
        await _service.EnsureDefaultsAsync(_db.Ada);

        (await _service.GetAllAsync(_db.Bob)).Should().BeEmpty();
    }
}

/// <summary>
/// A real file, so two contexts can hold their own connections and genuinely race —
/// the shared in-memory connection of <see cref="SqliteDatabase"/> cannot be used from
/// two threads at once.
/// </summary>
public sealed class FileDatabase : IDbContextFactory<TrustFinanceDbContext>, IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"tf-test-{Guid.NewGuid():N}.db");
    private readonly DbContextOptions<TrustFinanceDbContext> _options;

    public int UserId { get; }

    public FileDatabase()
    {
        _options = new DbContextOptionsBuilder<TrustFinanceDbContext>()
            .UseSqlite($"Data Source={_path};Pooling=False")
            .Options;

        using var db = CreateDbContext();
        db.Database.Migrate();
        var user = new User("Ada", "ada@example.com", "hash");
        db.Users.Add(user);
        db.SaveChanges();
        UserId = user.Id;
    }

    public TrustFinanceDbContext CreateDbContext() => new(_options);

    public void Dispose()
    {
        foreach (var file in new[] { _path, _path + "-wal", _path + "-shm" })
            if (File.Exists(file)) File.Delete(file);
    }
}

public class CategoryDefaultsRaceTests : IDisposable
{
    private readonly FileDatabase _db = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task EnsureDefaults_Should_Survive_Two_Screens_Opening_At_Once()
    {
        // The dashboard and the ledger both seed on first open; on a new account they can
        // run together. Neither may throw, and the user ends up with one set.
        for (var round = 0; round < 5; round++)
        {
            await using (var db = _db.CreateDbContext())
                await db.Categories.Where(c => c.UserId == _db.UserId).ExecuteDeleteAsync();

            var a = new CategoryService(_db);
            var b = new CategoryService(_db);

            await FluentActions.Awaiting(() => Task.WhenAll(
                    Task.Run(() => a.EnsureDefaultsAsync(_db.UserId)),
                    Task.Run(() => b.EnsureDefaultsAsync(_db.UserId))))
                .Should().NotThrowAsync();

            (await a.GetAllAsync(_db.UserId)).Should().HaveCount(CategoryService.Defaults.Count);
        }
    }
}

public class AccountDefaultRaceTests : IDisposable
{
    private readonly FileDatabase _db = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task The_First_Account_Should_Survive_Two_Screens_Opening_At_Once()
    {
        for (var round = 0; round < 5; round++)
        {
            await using (var db = _db.CreateDbContext())
                await db.Accounts.Where(a => a.UserId == _db.UserId).ExecuteDeleteAsync();

            var clock = TimeProvider.System;
            var a = new AccountService(_db, clock);
            var b = new AccountService(_db, clock);

            var results = await Task.WhenAll(
                Task.Run(() => a.GetAllAsync(_db.UserId)),
                Task.Run(() => b.GetAllAsync(_db.UserId)));

            results.Should().AllSatisfy(r => r.Should().ContainSingle().Which.Name.Should().Be(AccountService.DefaultName));
            results[0][0].Id.Should().Be(results[1][0].Id, "both screens must use the same account");
        }
    }
}
