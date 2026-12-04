using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TrustFinance.Data;
using TrustFinance.Domain.Entities;
using TrustFinance.Domain.Notifications;
using TrustFinance.Domain.ValueObjects;

namespace TrustFinance.App.Services;

/// <summary>
/// Every method is scoped to the calling user. A category belongs to whoever created it,
/// so a caller can only ever see and change their own — an id belonging to somebody else
/// is indistinguishable from an id that does not exist.
/// </summary>
public class CategoryService(IDbContextFactory<TrustFinanceDbContext> factory, ILogger<CategoryService>? logger = null)
{
    public async Task<List<Category>> GetAllAsync(int userId)
    {
        await using var db = await factory.CreateDbContextAsync();
        return await db.Categories
            .AsNoTracking()
            .Where(c => c.UserId == userId)
            .OrderBy(c => c.Name)
            .ToListAsync();
    }

    /// <summary>The categories a new user starts with, so the first entry needs no setup.</summary>
    public static readonly IReadOnlyList<string> Defaults =
    [
        "Salário", "Freelas", "Mercado", "Alimentação", "Transporte", "Moradia",
        "Contas", "Lazer", "Saúde", "Educação", "Assinaturas", "Outros"
    ];

    /// <summary>
    /// Gives a user with no categories the <see cref="Defaults"/>. A user who already has
    /// any — even after deleting some of these — is left alone, so this never re-creates
    /// a category somebody removed on purpose.
    /// </summary>
    public async Task EnsureDefaultsAsync(int userId)
    {
        await using var db = await factory.CreateDbContextAsync();

        if (await db.Categories.AnyAsync(c => c.UserId == userId))
            return;

        db.Categories.AddRange(Defaults.Select(name => new Category(name, userId)));
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqliteException { SqliteErrorCode: 19 })
        {
            // 19 is SQLITE_CONSTRAINT: the unique slug index, and nothing else is expected
            // here. Anything that is not a constraint is a real failure and propagates.
            // Two screens opened at once on a new account both found it empty and both
            // seeded; the unique slug index let the first through and refused the second,
            // whose save is one transaction and left nothing behind. The user has their
            // defaults either way.
            logger?.LogDebug("Default categories for user {UserId} were seeded by a concurrent request", userId);
        }
        catch (DbUpdateException ex)
        {
            logger?.LogError(ex, "Seeding the default categories for user {UserId} failed", userId);
            throw;
        }
    }

    public async Task<Category?> GetByIdAsync(int id, int userId)
    {
        await using var db = await factory.CreateDbContextAsync();
        return await db.Categories
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == id && c.UserId == userId);
    }

    public async Task<Result<Category>> CreateAsync(string name, int userId)
    {
        var category = new Category(name, userId);
        if (category.IsInvalid)
            return Result<Category>.Fail(category);

        await using var db = await factory.CreateDbContextAsync();

        if (await SlugIsTakenAsync(db, category.Slug, userId))
            return Result<Category>.Fail(nameof(Category.Name), "Já existe uma categoria com esse nome");

        db.Categories.Add(category);
        await db.SaveChangesAsync();
        return Result<Category>.Ok(category);
    }

    public async Task<Result> UpdateAsync(int id, string name, int userId)
    {
        await using var db = await factory.CreateDbContextAsync();

        var category = await db.Categories.FirstOrDefaultAsync(c => c.Id == id && c.UserId == userId);
        if (category is null)
            return Result.Fail(nameof(Category), "Categoria não encontrada");

        category.Rename(name);
        if (category.IsInvalid)
            return Result.Fail(category);

        // Slug is backed by a unique index; without this check the update surfaces as an
        // unhandled DbUpdateException instead of a message the form can show.
        if (await SlugIsTakenAsync(db, category.Slug, userId, exceptId: id))
            return Result.Fail(nameof(Category.Name), "Já existe uma categoria com esse nome");

        await db.SaveChangesAsync();
        return Result.Ok();
    }

    public async Task<Result> DeleteAsync(int id, int userId)
    {
        await using var db = await factory.CreateDbContextAsync();

        var category = await db.Categories.FirstOrDefaultAsync(c => c.Id == id && c.UserId == userId);
        if (category is null)
            return Result.Fail(nameof(Category), "Categoria não encontrada");

        // The database refuses too (Restrict), but a message beats an exception — and
        // deleting a category used to take its whole history with it.
        if (await db.Transactions.AnyAsync(t => t.CategoryId == id && t.UserId == userId))
            return Result.Fail(nameof(Category),
                "Esta categoria tem lançamentos — mova os lançamentos para outra categoria antes de excluir");
        if (await db.RecurringTransactions.AnyAsync(r => r.CategoryId == id && r.UserId == userId))
            return Result.Fail(nameof(Category),
                "Esta categoria é usada por recorrências — mude a categoria delas antes de excluir");

        db.Categories.Remove(category);
        await db.SaveChangesAsync();
        return Result.Ok();
    }

    private static Task<bool> SlugIsTakenAsync(TrustFinanceDbContext db, string slug, int userId, int? exceptId = null)
        => db.Categories
            .AsNoTracking()
            .AnyAsync(c => c.Slug == slug
                        && c.UserId == userId
                        && (exceptId == null || c.Id != exceptId));
}
