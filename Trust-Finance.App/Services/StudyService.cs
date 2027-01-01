using Microsoft.EntityFrameworkCore;
using TrustFinance.Data;
using TrustFinance.Domain.Entities;
using TrustFinance.Domain.Notifications;

namespace TrustFinance.App.Services;

/// <summary>Courses, certifications, books and research, scoped to their owner.</summary>
public class StudyService(IDbContextFactory<TrustFinanceDbContext> factory)
{
    /// <summary>Open ones first, soonest deadline on top; then the finished, latest first.</summary>
    public async Task<List<StudyItem>> GetAllAsync(int userId)
    {
        await using var db = await factory.CreateDbContextAsync();
        var items = await db.StudyItems.AsNoTracking().Where(s => s.UserId == userId).ToListAsync();
        return items
            .OrderBy(s => s.IsCompleted)
            .ThenByDescending(s => s.CompletedOn)
            .ThenBy(s => s.DueDate ?? DateOnly.MaxValue)
            .ThenBy(s => s.Title)
            .ToList();
    }

    public async Task<Result<StudyItem>> CreateAsync(StudyItem item)
    {
        if (item.IsInvalid)
            return Result<StudyItem>.Fail(item);

        await using var db = await factory.CreateDbContextAsync();
        db.StudyItems.Add(item);
        await db.SaveChangesAsync();
        return Result<StudyItem>.Ok(item);
    }

    public Task<Result> UpdateAsync(int id, int userId, int expectedVersion, string title, StudyKind kind,
        string? institution, int total, StudyUnit unit, DateOnly? dueDate, string? link) =>
        ChangeAsync(id, userId, expectedVersion, s => s.Describe(title, kind, institution, total, unit, dueDate, link));

    /// <summary>Where it stands now; reaching the total finishes it on <paramref name="on"/>.</summary>
    public Task<Result> SetProgressAsync(int id, int userId, int expectedVersion, int done, DateOnly on) =>
        ChangeAsync(id, userId, expectedVersion, s => s.SetProgress(done, on));

    public async Task<Result> DeleteAsync(int id, int userId)
    {
        await using var db = await factory.CreateDbContextAsync();
        var item = await db.StudyItems.FirstOrDefaultAsync(s => s.Id == id && s.UserId == userId);
        if (item is null)
            return NotFound();

        db.StudyItems.Remove(item);
        return await SaveAsync(db);
    }

    private async Task<Result> ChangeAsync(int id, int userId, int expectedVersion, Action<StudyItem> change)
    {
        await using var db = await factory.CreateDbContextAsync();
        var item = await db.StudyItems.FirstOrDefaultAsync(s => s.Id == id && s.UserId == userId);
        if (item is null)
            return NotFound();
        if (item.Version != expectedVersion)
            return Concurrency.Conflict();

        change(item);
        return item.IsInvalid ? Result.Fail(item) : await SaveAsync(db);
    }

    private static async Task<Result> SaveAsync(TrustFinanceDbContext db)
    {
        try
        {
            await db.SaveChangesAsync();
            return Result.Ok();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Concurrency.Conflict();
        }
    }

    private static Result NotFound() => Result.Fail(nameof(StudyItem), "Estudo não encontrado");
}
