namespace TrustFinance.App.Services;

/// <summary>
/// Whether "Criar conta" exists. Closed by default: this is one person's finances on one
/// laptop, and an open sign-up form is a door for anyone who reaches the port. Two ways in:
/// <list type="bullet">
/// <item>First setup — while nobody can sign in yet (no user with a password or a linked
/// login; the passwordless demo account does not count), so a fresh install is never a dead
/// end. It closes by itself the moment the first real account exists.</item>
/// <item>Auth:AllowRegistration=true keeps it open for good, for a demo or a shared install.</item>
/// </list>
/// After that, users come from the local admin command (<c>bebop-admin criar</c>).
/// </summary>
public sealed record RegistrationPolicy(bool AlwaysOpen)
{
    public const string Path = "/registrar";

    /// <summary>Open right now: configured so, or still in first setup.</summary>
    public async Task<bool> IsOpenAsync(UserAccountService accounts) =>
        AlwaysOpen || !await accounts.HasRealUsersAsync();

    /// <summary>Only the first account may be created this way (the check repeats under a lock).</summary>
    public bool OnlyFirstAccount => !AlwaysOpen;
}
