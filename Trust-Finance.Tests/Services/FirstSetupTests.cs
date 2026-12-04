using Microsoft.EntityFrameworkCore;
using TrustFinance.App.Services;
using TrustFinance.Domain.Entities;
using TrustFinance.Tests.Fixtures;

namespace TrustFinance.Tests.Services;

/// <summary>First setup: sign-up stays open only while nobody can sign in.</summary>
public class FirstSetupTests : IDisposable
{
    private readonly SqliteDatabase _db = new();
    private readonly FixedClock _clock = new(new DateOnly(2026, 12, 3));
    private readonly UserAccountService _service;

    public FirstSetupTests()
    {
        _service = new UserAccountService(_db, _clock);
        // The fixture's users start passwordless here, like the local demo account.
        using var db = _db.CreateDbContext();
        db.Users.ExecuteUpdate(u => u.SetProperty(x => x.PasswordHash, ""));
    }

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task Passwordless_accounts_are_not_real_users()
    {
        (await _service.HasRealUsersAsync()).Should().BeFalse();
        (await new RegistrationPolicy(AlwaysOpen: false).IsOpenAsync(_service)).Should().BeTrue();
    }

    [Fact]
    public async Task A_linked_external_login_makes_a_real_user()
    {
        await using (var db = _db.CreateDbContext())
        {
            db.ExternalLogins.Add(new ExternalLogin("Google", "g-1", "ada@example.com", true, _db.Ada, _clock.GetUtcNow()));
            await db.SaveChangesAsync();
        }

        (await _service.HasRealUsersAsync()).Should().BeTrue();
        (await new RegistrationPolicy(AlwaysOpen: false).IsOpenAsync(_service)).Should().BeFalse();
    }

    [Fact]
    public async Task The_first_account_closes_sign_up_by_itself()
    {
        var first = await _service.RegisterAsync("Spike", "spike@example.com", "senhasegura1", onlyIfFirst: true);
        var second = await _service.RegisterAsync("Vicious", "vicious@example.com", "senhasegura1", onlyIfFirst: true);

        first.Success.Should().BeTrue();
        second.Failed.Should().BeTrue();
        second.Messages.Should().Contain(UserAccountService.AlreadySetUpMessage);
        (await new RegistrationPolicy(AlwaysOpen: false).IsOpenAsync(_service)).Should().BeFalse();
        (await new RegistrationPolicy(AlwaysOpen: true).IsOpenAsync(_service)).Should().BeTrue();
    }
}

public class FirstSetupRaceTests : IDisposable
{
    private readonly FileDatabase _db = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task Of_two_tabs_signing_up_at_once_only_the_first_creates()
    {
        await using (var db = _db.CreateDbContext())
            await db.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.PasswordHash, ""));

        var clock = new FixedClock(new DateOnly(2026, 12, 3));
        var results = await Task.WhenAll(
            Task.Run(() => new UserAccountService(_db, clock).RegisterAsync("Spike", "spike@example.com", "senhasegura1", onlyIfFirst: true)),
            Task.Run(() => new UserAccountService(_db, clock).RegisterAsync("Faye", "faye@example.com", "senhasegura1", onlyIfFirst: true)));

        results.Count(r => r.Success).Should().Be(1);
        results.Single(r => r.Failed).Messages.Should().Contain(UserAccountService.AlreadySetUpMessage);
        await using var check = _db.CreateDbContext();
        (await check.Users.CountAsync(u => u.PasswordHash != "")).Should().Be(1);
    }

    [Fact]
    public async Task Sign_up_waits_for_a_concurrent_writer_and_then_sees_its_account()
    {
        await using (var db = _db.CreateDbContext())
            await db.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.PasswordHash, ""));

        // Another tab is mid-way through creating the first account: it holds the write lock.
        await using var other = _db.CreateDbContext();
        await using var lockHeld = await other.Database.BeginTransactionAsync();
        other.Users.Add(new User("Spike", "spike@example.com", "hash"));
        await other.SaveChangesAsync();

        var signUp = Task.Run(() => new UserAccountService(_db, new FixedClock(new DateOnly(2026, 12, 3)))
            .RegisterAsync("Faye", "faye@example.com", "senhasegura1", onlyIfFirst: true));

        // Without the lock-first check it would have read "nobody yet" and queued its insert.
        (await Task.WhenAny(signUp, Task.Delay(1500))).Should().NotBeSameAs(signUp, "the sign-up must wait for the write lock");

        await lockHeld.CommitAsync();
        var result = await signUp;

        result.Failed.Should().BeTrue();
        result.Messages.Should().Contain(UserAccountService.AlreadySetUpMessage);
    }
}
