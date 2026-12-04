using System.Security.Claims;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TrustFinance.Data;
using TrustFinance.Domain.Entities;
using TrustFinance.Domain.Notifications;

namespace TrustFinance.App.Services;

/// <summary>What came back from Google or GitHub, reduced to what the app decides on.</summary>
public sealed record ExternalIdentity(string Provider, string Key, string? Email, bool EmailVerified, string? Name)
{
    /// <summary>Set by the provider handlers once they have established the email is verified.</summary>
    public const string EmailVerifiedClaim = "urn:trustfinance:email_verified";

    public static ExternalIdentity? From(string provider, ClaimsPrincipal principal)
    {
        var key = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(key))
            return null;

        var verified = principal.FindFirstValue(EmailVerifiedClaim) is { } v
                       && (v.Equals("true", StringComparison.OrdinalIgnoreCase) || v == "1");

        return new ExternalIdentity(provider, key, principal.FindFirstValue(ClaimTypes.Email), verified,
            principal.FindFirstValue(ClaimTypes.Name));
    }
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
    Invalid
}

/// <summary>
/// Links external identities to accounts and resolves them at sign-in. Never creates a
/// user: an identity that nobody linked from "Meu perfil" is refused.
/// </summary>
public class ExternalLoginService(IDbContextFactory<TrustFinanceDbContext> factory, TimeProvider clock)
{
    public static string Message(ExternalOutcome outcome, string provider) => outcome switch
    {
        ExternalOutcome.Ok => $"Conta do {provider} conectada. Da próxima vez, é só usar \"Continuar com {provider}\".",
        ExternalOutcome.NotVerified => $"O e-mail desta conta do {provider} não está verificado. Verifique-o no {provider} e tente de novo.",
        ExternalOutcome.NotLinked => $"Esta conta do {provider} não está conectada a nenhum usuário. Entre com e-mail e senha e conecte-a em Meu perfil.",
        ExternalOutcome.AlreadyLinkedHere => $"Esta conta do {provider} já está conectada.",
        ExternalOutcome.LinkedElsewhere => $"Esta conta do {provider} já está conectada a outro usuário.",
        ExternalOutcome.ProviderTaken => $"Você já tem uma conta do {provider} conectada. Desconecte-a antes de conectar outra.",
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
        var link = await db.ExternalLogins.AsNoTracking()
            .Include(l => l.User)
            .FirstOrDefaultAsync(l => l.Provider == identity.Provider && l.ProviderKey == identity.Key);

        return link is null ? (ExternalOutcome.NotLinked, null) : (ExternalOutcome.Ok, link.User);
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

    public async Task<Result> UnlinkAsync(int userId, string provider)
    {
        await using var db = await factory.CreateDbContextAsync();
        var link = await db.ExternalLogins.FirstOrDefaultAsync(l => l.UserId == userId && l.Provider == provider);
        if (link is null)
            return Result.Fail(nameof(ExternalLogin), "Nada conectado para desconectar");

        db.ExternalLogins.Remove(link);

        // Whoever signed in through that provider elsewhere is signed out with it.
        var user = await db.Users.FirstAsync(u => u.Id == userId);
        user.RotateSecurityStamp();

        await db.SaveChangesAsync();
        return Result.Ok();
    }
}
