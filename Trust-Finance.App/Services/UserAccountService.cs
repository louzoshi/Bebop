using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TrustFinance.Data;
using TrustFinance.Domain.Entities;
using TrustFinance.Domain.Notifications;
using TrustFinance.Domain.ValueObjects;

namespace TrustFinance.App.Services;

/// <summary>What happened on a sign-in attempt. Success carries the user; a lockout carries how long is left.</summary>
public enum SignInStatus
{
    Success,
    InvalidCredentials,
    LockedOut
}

public sealed record SignInOutcome(SignInStatus Status, User? User, TimeSpan LockoutRemaining)
{
    public static SignInOutcome Succeeded(User user) => new(SignInStatus.Success, user, TimeSpan.Zero);

    public static SignInOutcome Invalid { get; } = new(SignInStatus.InvalidCredentials, null, TimeSpan.Zero);

    public static SignInOutcome Locked(TimeSpan remaining) => new(SignInStatus.LockedOut, null, remaining);
}

public class UserAccountService(IDbContextFactory<TrustFinanceDbContext> factory, TimeProvider clock)
{
    private readonly PasswordHasher<User> _passwordHasher = new();

    public const int MinPasswordLength = 8;

    /// <summary>The message when someone else finished the first-setup sign-up first.</summary>
    public const string AlreadySetUpMessage = "Este Bebop já tem a conta do seu cowboy. Entre com ela.";

    /// <summary>
    /// Whether anyone can actually sign in: a user with a password or a linked Google/GitHub
    /// login. The passwordless local demo account does not count — it cannot sign in.
    /// </summary>
    public async Task<bool> HasRealUsersAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        return await HasRealUsersAsync(db);
    }

    private static async Task<bool> HasRealUsersAsync(TrustFinanceDbContext db) =>
        await db.Users.AnyAsync(u => u.PasswordHash != "") || await db.ExternalLogins.AnyAsync();

    /// <summary>
    /// Creates an account. With <paramref name="onlyIfFirst"/> (first setup, sign-up closed
    /// otherwise) it succeeds only while nobody can sign in yet: the check and the insert run
    /// under one write lock (SQLite <c>BEGIN IMMEDIATE</c>), so of two tabs posting at once
    /// only the first creates; the second waits, then sees the account and is refused.
    /// </summary>
    public async Task<Result<User>> RegisterAsync(string name, string email, string password, bool onlyIfFirst = false)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinPasswordLength)
            return Result<User>.Fail(nameof(password), $"A senha deve ter no mínimo {MinPasswordLength} caracteres");

        // Built with an empty hash and filled below: hashing is an infrastructure
        // concern, so the domain never sees a plain password.
        var user = new User(name, email, string.Empty);
        if (user.IsInvalid)
            return Result<User>.Fail(user);

        // Hashed before taking the lock: it is the slow part, and the lock blocks every writer.
        user.SetPasswordHash(_passwordHasher.HashPassword(user, password));

        await using var db = await factory.CreateDbContextAsync();
        // Not deferred: Microsoft.Data.Sqlite issues BEGIN IMMEDIATE, taking the write lock now.
        await using var transaction = onlyIfFirst ? await db.Database.BeginTransactionAsync() : null;

        if (onlyIfFirst && await HasRealUsersAsync(db))
            return Result<User>.Fail(nameof(User.Email), AlreadySetUpMessage);

        if (await db.Users.AnyAsync(u => u.Email == user.Email))
            return Result<User>.Fail(nameof(User.Email), "Este e-mail já está cadastrado");

        db.Users.Add(user);
        await db.SaveChangesAsync();
        if (transaction is not null)
            await transaction.CommitAsync();
        return Result<User>.Ok(user);
    }

    /// <summary>
    /// The outcome of one sign-in attempt. Wrong email and wrong password are
    /// indistinguishable on purpose.
    ///
    /// Five consecutive failures lock the account for fifteen minutes, which is what turns
    /// an offline-speed password guess into a two-attempts-per-hour one. A locked account
    /// says so rather than repeating "invalid": the person who mistyped their own password
    /// needs to know why the right one stopped working, and the attacker who hit the ceiling
    /// already knows they did. The email-enumeration that follows from it is bounded by the
    /// per-address throttle in <see cref="SignInThrottle"/>, which does not care whether the
    /// account exists.
    /// </summary>
    public async Task<SignInOutcome> SignInAsync(string email, string password)
    {
        var address = new Email(email);
        if (address.IsInvalid)
            return SignInOutcome.Invalid;

        await using var db = await factory.CreateDbContextAsync();

        // Tracked, not AsNoTracking: a failed attempt is written back.
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == address.Value);
        if (user is null)
            return SignInOutcome.Invalid;

        var now = clock.GetUtcNow();
        if (user.IsLockedOut(now))
            return SignInOutcome.Locked(user.LockoutRemaining(now));

        // A user with no hash was not created by registration — it is the local account the
        // Auth:Bypass flag owns. There is no password that should let anyone in as it.
        if (user.IsPasswordless)
            return SignInOutcome.Invalid;

        var verification = _passwordHasher.VerifyHashedPassword(user, user.PasswordHash, password);

        if (verification == PasswordVerificationResult.Failed)
        {
            user.RegisterFailedSignIn(now);
            await db.SaveChangesAsync();

            return user.IsLockedOut(now)
                ? SignInOutcome.Locked(user.LockoutRemaining(now))
                : SignInOutcome.Invalid;
        }

        // The hasher asks for a rehash when its own parameters have moved on since the
        // password was set. Taking it here is free: the plain password is in hand exactly
        // once, right now.
        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
            user.SetPasswordHash(_passwordHasher.HashPassword(user, password));

        user.RegisterSuccessfulSignIn();
        await db.SaveChangesAsync();

        return SignInOutcome.Succeeded(user);
    }

    public async Task<User?> GetByIdAsync(int userId)
    {
        await using var db = await factory.CreateDbContextAsync();
        return await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId);
    }

    /// <summary>Renames the account and moves its email, both checked the way registration checks them.</summary>
    public async Task<Result<User>> UpdateProfileAsync(int userId, string name, string email)
    {
        await using var db = await factory.CreateDbContextAsync();

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId);
        if (user is null)
            return Result<User>.Fail(nameof(User), "Conta não encontrada");

        var address = new Email(email);
        if (address.IsValid && await db.Users.AnyAsync(u => u.Email == address.Value && u.Id != userId))
            return Result<User>.Fail(nameof(User.Email), "Este e-mail já está cadastrado");

        user.Rename(name);
        user.ChangeEmail(email);

        if (user.IsInvalid)
            return Result<User>.Fail(user);

        await db.SaveChangesAsync();
        return Result<User>.Ok(user);
    }

    /// <summary>
    /// Replaces the password, once the current one has been proved. Proving it matters even
    /// though the session is already authenticated: a cookie left open on a borrowed machine
    /// would otherwise be enough to take the account over for good.
    /// </summary>
    public async Task<Result> ChangePasswordAsync(int userId, string currentPassword, string newPassword)
    {
        if (string.IsNullOrEmpty(newPassword) || newPassword.Length < MinPasswordLength)
            return Result.Fail(nameof(newPassword), $"A nova senha deve ter no mínimo {MinPasswordLength} caracteres");

        await using var db = await factory.CreateDbContextAsync();

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId);
        if (user is null)
            return Result.Fail(nameof(User), "Conta não encontrada");

        // The bypass account has no password to replace, and giving it one would make it
        // reachable from the login form.
        if (user.IsPasswordless)
            return Result.Fail(nameof(currentPassword), "Esta conta não usa senha");

        if (_passwordHasher.VerifyHashedPassword(user, user.PasswordHash, currentPassword) == PasswordVerificationResult.Failed)
            return Result.Fail(nameof(currentPassword), "Senha atual incorreta");

        if (currentPassword == newPassword)
            return Result.Fail(nameof(newPassword), "A nova senha precisa ser diferente da atual");

        user.SetPasswordHash(_passwordHasher.HashPassword(user, newPassword));
        if (user.IsInvalid)
            return Result.Fail(user);

        // Someone who just proved the current password is not the attacker the lockout was
        // put there for.
        user.RegisterSuccessfulSignIn();

        await db.SaveChangesAsync();
        return Result.Ok();
    }

    /// <summary>The claim that ties a session to the user's current <see cref="User.SecurityStamp"/>.</summary>
    public const string StampClaim = "urn:trustfinance:stamp";

    public static ClaimsPrincipal CreatePrincipal(User user, string authenticationScheme)
    {
        var principal = CreatePrincipal(user.Id, user.Name, user.Email, authenticationScheme);
        ((ClaimsIdentity)principal.Identity!).AddClaim(new Claim(StampClaim, user.SecurityStamp));
        return principal;
    }

    /// <summary>Whether a session's stamp still matches its user — false once any session-ending event happened.</summary>
    public async Task<bool> IsSessionCurrentAsync(ClaimsPrincipal principal)
    {
        var stamp = principal.FindFirst(StampClaim)?.Value;
        if (string.IsNullOrEmpty(stamp) || !int.TryParse(principal.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id))
            return false;

        await using var db = await factory.CreateDbContextAsync();
        return await db.Users.AnyAsync(u => u.Id == id && u.SecurityStamp == stamp);
    }

    /// <summary>Ends every session of this user, everywhere. The caller's own included.</summary>
    public async Task<User?> EndAllSessionsAsync(int userId)
    {
        await using var db = await factory.CreateDbContextAsync();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId);
        if (user is null)
            return null;

        user.RotateSecurityStamp();
        await db.SaveChangesAsync();
        return user;
    }

    /// <summary>
    /// Sets a password without the current one — for the local admin command, run by
    /// someone who can already open the database file. Also lifts a lockout and, through
    /// the new hash, ends every open session.
    /// </summary>
    public async Task<Result> ResetPasswordAsync(string email, string newPassword)
    {
        if (string.IsNullOrEmpty(newPassword) || newPassword.Length < MinPasswordLength)
            return Result.Fail(nameof(newPassword), $"A senha deve ter no mínimo {MinPasswordLength} caracteres");

        var address = new Email(email);
        if (address.IsInvalid)
            return Result.Fail(nameof(User.Email), "E-mail inválido");

        await using var db = await factory.CreateDbContextAsync();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == address.Value);
        if (user is null)
            return Result.Fail(nameof(User.Email), "Nenhum usuário com esse e-mail");

        user.SetPasswordHash(_passwordHasher.HashPassword(user, newPassword));
        if (user.IsInvalid)
            return Result.Fail(user);

        user.RegisterSuccessfulSignIn();
        await db.SaveChangesAsync();
        return Result.Ok();
    }

    public async Task<List<User>> GetAllAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        return await db.Users.AsNoTracking().OrderBy(u => u.Id).ToListAsync();
    }

    /// <summary>
    /// The claims overload, for the bypass handler: it has an id and a name but no row
    /// to load, and constructing a throwaway User just to read three fields back off it
    /// would mean building an entity that does not represent anything.
    /// </summary>
    public static ClaimsPrincipal CreatePrincipal(int id, string name, string email, string authenticationScheme)
    {
        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, id.ToString()),
            new Claim(ClaimTypes.Name, name),
            new Claim(ClaimTypes.Email, email),
        ], authenticationScheme);
        return new ClaimsPrincipal(identity);
    }

}
