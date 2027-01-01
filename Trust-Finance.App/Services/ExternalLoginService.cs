using System.Security.Claims;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TrustFinance.Data;
using TrustFinance.Domain.Entities;
using TrustFinance.Domain.Notifications;

namespace TrustFinance.App.Services;

/// <summary>
/// What came back from Google or GitHub, reduced to what the app decides on. <see cref="Key"/>
/// is the provider's stable id (GitHub's numeric user id, which survives a rename);
/// <see cref="Login"/> is the GitHub username, only used to check the sign-up allow list.
/// </summary>
public sealed record ExternalIdentity(string Provider, string Key, string? Email, bool EmailVerified, string? Name, string? Login = null)
{
    /// <summary>Set by the provider handlers once they have established the email is verified.</summary>
    public const string EmailVerifiedClaim = "urn:trustfinance:email_verified";

    /// <summary>The GitHub username, mapped from the "login" field of GitHub's user profile.</summary>
    public const string LoginClaim = "urn:github:login";

    public static ExternalIdentity? From(string provider, ClaimsPrincipal principal)
    {
        var key = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(key))
            return null;

        var verified = principal.FindFirstValue(EmailVerifiedClaim) is { } v
                       && (v.Equals("true", StringComparison.OrdinalIgnoreCase) || v == "1");

        return new ExternalIdentity(provider, key, principal.FindFirstValue(ClaimTypes.Email), verified,
            principal.FindFirstValue(ClaimTypes.Name), principal.FindFirstValue(LoginClaim));
    }
}

/// <summary>
/// The GitHub usernames whose first sign-in may open an account (<c>Auth:GitHub:AllowedLogins</c>,
/// comma separated, compared case-insensitively, a leading "@" ignored). Empty — the default — means no one: an
/// unlinked identity is refused, as it always was. Google never opens accounts.
/// </summary>
public sealed class ExternalSignUpPolicy
{
    public const string ConfigKey = "Auth:GitHub:AllowedLogins";

    private readonly HashSet<string> _githubLogins;

    public ExternalSignUpPolicy(IEnumerable<string>? githubLogins) =>
        _githubLogins = new HashSet<string>(
            (githubLogins ?? []).Select(Normalize).Where(l => l.Length > 0),
            StringComparer.OrdinalIgnoreCase);

    public static ExternalSignUpPolicy None { get; } = new([]);

    public static ExternalSignUpPolicy FromConfiguration(IConfiguration config) =>
        new((config[ConfigKey] ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries));

    public bool IsEmpty => _githubLogins.Count == 0;

    /// <summary>Whether this identity's first sign-in may create its own account.</summary>
    public bool AllowsSignUp(ExternalIdentity identity) =>
        identity.Provider == GitHubScheme
        && !string.IsNullOrWhiteSpace(identity.Login)
        && _githubLogins.Contains(Normalize(identity.Login));

    // "@spike" is how a profile shows the username; the list accepts it either way.
    private static string Normalize(string login) => login.Trim().TrimStart('@').Trim();

    // AspNet.Security.OAuth.GitHub's scheme name; kept literal so this class needs no handler types.
    private const string GitHubScheme = "GitHub";
}

/// <summary>How a sign-in or link attempt ended. The screens turn it into words.</summary>
public enum ExternalOutcome
{
    Ok,
    NotVerified,
    NotLinked,
    AlreadyLinkedHere,
    LinkedElsewhere,
    ProviderTaken,
    EmailInUse,
    Invalid
}

/// <summary>
/// Links external identities to accounts and resolves them at sign-in. An identity nobody
/// linked from "Meu perfil" is refused — unless it is a GitHub username on the owner's
/// allow list (<see cref="ExternalSignUpPolicy"/>), whose first sign-in opens a new,
/// passwordless account of its own. Never merged into an existing one.
/// </summary>
public class ExternalLoginService(IDbContextFactory<TrustFinanceDbContext> factory, TimeProvider clock, ExternalSignUpPolicy signUp)
{
    public static string Message(ExternalOutcome outcome, string provider) => outcome switch
    {
        ExternalOutcome.Ok => $"Conta do {provider} conectada. Da próxima vez, é só usar \"Continuar com {provider}\".",
        ExternalOutcome.NotVerified => $"O e-mail desta conta do {provider} não está verificado. Verifique-o no {provider} e tente de novo.",
        ExternalOutcome.NotLinked => $"Esta conta do {provider} não está conectada a nenhum usuário. Entre com e-mail e senha e conecte-a em Meu perfil.",
        ExternalOutcome.AlreadyLinkedHere => $"Esta conta do {provider} já está conectada.",
        ExternalOutcome.LinkedElsewhere => $"Esta conta do {provider} já está conectada a outro usuário.",
        ExternalOutcome.ProviderTaken => $"Você já tem uma conta do {provider} conectada. Desconecte-a antes de conectar outra.",
        ExternalOutcome.EmailInUse => $"Já existe um usuário com o e-mail desta conta do {provider}. Por segurança, ela não é juntada a ele sozinha: entre nesse usuário e conecte o {provider} em Meu perfil.",
        _ => $"Não foi possível usar a conta do {provider}. Tente de novo."
    };

    public async Task<List<ExternalLogin>> GetForUserAsync(int userId)
    {
        await using var db = await factory.CreateDbContextAsync();
        return await db.ExternalLogins.AsNoTracking().Where(l => l.UserId == userId).OrderBy(l => l.Provider).ToListAsync();
    }

    /// <summary>The user this identity signs in as, if it was linked and its email is verified.</summary>
    public async Task<(ExternalOutcome Outcome, User? User)> SignInAsync(ExternalIdentity identity)
    {
        // Re-checked at every sign-in, not only when linking: an address that lost its
        // verification at the provider stops working here too.
        if (!identity.EmailVerified || string.IsNullOrWhiteSpace(identity.Email))
            return (ExternalOutcome.NotVerified, null);

        await using var db = await factory.CreateDbContextAsync();
        var link = await FindLinkAsync(db, identity);
        if (link is not null)
            return (ExternalOutcome.Ok, link.User);

        if (!signUp.AllowsSignUp(identity))
            return (ExternalOutcome.NotLinked, null);

        return await SignUpAsync(db, identity);
    }

    private static Task<ExternalLogin?> FindLinkAsync(TrustFinanceDbContext db, ExternalIdentity identity) =>
        db.ExternalLogins.AsNoTracking()
            .Include(l => l.User)
            .FirstOrDefaultAsync(l => l.Provider == identity.Provider && l.ProviderKey == identity.Key);

    /// <summary>
    /// First sign-in of an allowed GitHub username: a new account, linked by GitHub's numeric
    /// id. An account that already uses the email is refused rather than joined — whoever
    /// controls a GitHub account with someone's address must not inherit their data. The
    /// checks and both inserts run under one write lock (SQLite <c>BEGIN IMMEDIATE</c>), so two
    /// tabs finishing at once end with one account, not two.
    /// </summary>
    private async Task<(ExternalOutcome Outcome, User? User)> SignUpAsync(TrustFinanceDbContext db, ExternalIdentity identity)
    {
        var user = User.FromExternalSignUp(identity.Login!, identity.Email!);
        if (user.IsInvalid)
            return (ExternalOutcome.Invalid, null);

        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            // The other tab may have won while this one waited for the lock.
            if (await FindLinkAsync(db, identity) is { } raced)
                return (ExternalOutcome.Ok, raced.User);

            if (await db.Users.AnyAsync(u => u.Email == user.Email))
                return (ExternalOutcome.EmailInUse, null);

            db.Users.Add(user);
            await db.SaveChangesAsync();

            var link = new ExternalLogin(identity.Provider, identity.Key, identity.Email, identity.EmailVerified, user.Id, clock.GetUtcNow());
            if (link.IsInvalid)
                return (ExternalOutcome.Invalid, null);

            db.ExternalLogins.Add(link);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        return (ExternalOutcome.Ok, user);
    }

    public async Task<ExternalOutcome> LinkAsync(int userId, ExternalIdentity identity)
    {
        if (!identity.EmailVerified || string.IsNullOrWhiteSpace(identity.Email))
            return ExternalOutcome.NotVerified;

        var link = new ExternalLogin(identity.Provider, identity.Key, identity.Email, identity.EmailVerified, userId, clock.GetUtcNow());
        if (link.IsInvalid)
            return ExternalOutcome.Invalid;

        await using var db = await factory.CreateDbContextAsync();

        var existing = await db.ExternalLogins.AsNoTracking()
            .FirstOrDefaultAsync(l => l.Provider == identity.Provider && l.ProviderKey == identity.Key);
        if (existing is not null)
            return existing.UserId == userId ? ExternalOutcome.AlreadyLinkedHere : ExternalOutcome.LinkedElsewhere;

        if (await db.ExternalLogins.AnyAsync(l => l.UserId == userId && l.Provider == identity.Provider))
            return ExternalOutcome.ProviderTaken;

        db.ExternalLogins.Add(link);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqliteException { SqliteErrorCode: 19 })
        {
            // Lost a race with another tab linking the same identity.
            return ExternalOutcome.LinkedElsewhere;
        }
        return ExternalOutcome.Ok;
    }

    /// <summary>Why a passwordless account cannot drop its only way in.</summary>
    public static string LastWayInMessage(string provider, string email) =>
        $"Esta conta entra só pelo {provider}. Para desconectar, defina antes uma senha no terminal: bebop-admin senha {email}";

    /// <summary>
    /// Whether this link is the account's only way in: no password and no other provider.
    /// Disconnecting it would lock the owner out of their own data.
    /// </summary>
    public static bool IsLastWayIn(User user, int linkCount) => user.IsPasswordless && linkCount <= 1;

    public async Task<Result> UnlinkAsync(int userId, string provider)
    {
        await using var db = await factory.CreateDbContextAsync();
        var link = await db.ExternalLogins.FirstOrDefaultAsync(l => l.UserId == userId && l.Provider == provider);
        if (link is null)
            return Result.Fail(nameof(ExternalLogin), "Nada conectado para desconectar");

        var user = await db.Users.FirstAsync(u => u.Id == userId);
        if (IsLastWayIn(user, await db.ExternalLogins.CountAsync(l => l.UserId == userId)))
            return Result.Fail(nameof(ExternalLogin), LastWayInMessage(provider, user.Email));

        db.ExternalLogins.Remove(link);

        // Whoever signed in through that provider elsewhere is signed out with it.
        user.RotateSecurityStamp();

        await db.SaveChangesAsync();
        return Result.Ok();
    }
}
