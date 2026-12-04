using Microsoft.EntityFrameworkCore;
using TrustFinance.Data;
using TrustFinance.Domain.Entities;
using TrustFinance.Domain.Notifications;

namespace TrustFinance.App.Services;

/// <summary>
/// Freelance jobs, scoped to their owner. Getting paid is the one write that reaches the
/// ledger: it posts an income in the "Freelas" category, saved together with the job.
/// </summary>
public class FreelanceService(
    IDbContextFactory<TrustFinanceDbContext> factory,
    CategoryService categories,
    AccountService accounts)
{
    public const string CategorySlug = "freelas";

    public async Task<List<FreelanceJob>> GetAllAsync(int userId)
    {
        await using var db = await factory.CreateDbContextAsync();
        var jobs = await db.FreelanceJobs
            .AsNoTracking()
            .Where(j => j.UserId == userId)
            .ToListAsync();

        // Open work by deadline (none last), then the rest newest first.
        return jobs
            .OrderBy(j => j.IsOpen ? 0 : 1)
            .ThenBy(j => j.IsOpen ? j.DueDate ?? DateOnly.MaxValue : DateOnly.MaxValue)
            .ThenByDescending(j => j.PaidOn ?? DateOnly.MinValue)
            .ThenByDescending(j => j.Id)
            .ToList();
    }

    /// <summary>The user's paid jobs, by the income row each one posted.</summary>
    public async Task<Dictionary<int, FreelanceJob>> GetByIncomeAsync(int userId)
    {
        await using var db = await factory.CreateDbContextAsync();
        var jobs = await db.FreelanceJobs.AsNoTracking()
            .Where(j => j.UserId == userId && j.TransactionId != null)
            .ToListAsync();
        return jobs.ToDictionary(j => j.TransactionId!.Value);
    }

    public async Task<FreelanceJob?> GetByIdAsync(int id, int userId)
    {
        await using var db = await factory.CreateDbContextAsync();
        return await db.FreelanceJobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == id && j.UserId == userId);
    }

    public async Task<Result<FreelanceJob>> CreateAsync(FreelanceJob job)
    {
        if (job.IsInvalid)
            return Result<FreelanceJob>.Fail(job);

        await using var db = await factory.CreateDbContextAsync();
        db.FreelanceJobs.Add(job);
        await db.SaveChangesAsync();
        return Result<FreelanceJob>.Ok(job);
    }

    public async Task<Result> UpdateAsync(
        int id, int userId, int expectedVersion, string client, string title, decimal amount, DateOnly? dueDate, string? notes)
    {
        await using var db = await factory.CreateDbContextAsync();
        var job = await db.FreelanceJobs.FirstOrDefaultAsync(j => j.Id == id && j.UserId == userId);
        if (job is null)
            return NotFound();
        if (job.Version != expectedVersion)
            return Concurrency.Conflict();

        job.Describe(client, title, amount, dueDate, notes);
        if (job.IsInvalid)
            return Result.Fail(job);

        return await SaveAsync(db);
    }

    public async Task<Result> MoveAsync(int id, int userId, FreelanceStatus status)
    {
        await using var db = await factory.CreateDbContextAsync();
        var job = await db.FreelanceJobs.FirstOrDefaultAsync(j => j.Id == id && j.UserId == userId);
        if (job is null)
            return NotFound();

        job.MoveTo(status);
        if (job.IsInvalid)
            return Result.Fail(job);

        return await SaveAsync(db);
    }

    /// <summary>
    /// Marks the job paid and posts its income — "Freela: {project} ({client})" on the
    /// user's main account, in the Freelas category — in one save: both or neither.
    /// </summary>
    public async Task<Result> MarkPaidAsync(int id, int userId, DateOnly paidOn)
    {
        var categoryId = await FreelanceCategoryAsync(userId);
        var accountList = await accounts.GetAllAsync(userId);
        var accountId = accountList.FirstOrDefault(a => !a.IsCreditCard)?.Id ?? accountList[0].Id;

        await using var db = await factory.CreateDbContextAsync();
        var job = await db.FreelanceJobs.FirstOrDefaultAsync(j => j.Id == id && j.UserId == userId);
        if (job is null)
            return NotFound();

        var description = $"Freela: {job.Title} ({job.Client})";
        if (description.Length > Transaction.MaxDescriptionLength)
            description = description[..(Transaction.MaxDescriptionLength - 1)] + "…";

        var income = new Transaction(description, job.Amount, paidOn, TransactionType.Income, categoryId, accountId, userId);
        if (income.IsInvalid)
            return Result.Fail(income);

        job.MarkPaid(paidOn, income);
        if (job.IsInvalid)
            return Result.Fail(job);

        db.Transactions.Add(income);
        return await SaveAsync(db);
    }

    /// <summary>Back to delivered, and the income it posted is removed with it.</summary>
    public async Task<Result> UndoPaymentAsync(int id, int userId)
    {
        await using var db = await factory.CreateDbContextAsync();
        var job = await db.FreelanceJobs.FirstOrDefaultAsync(j => j.Id == id && j.UserId == userId);
        if (job is null)
            return NotFound();

        var incomeId = job.TransactionId;
        job.UndoPayment();
        if (job.IsInvalid)
            return Result.Fail(job);

        if (incomeId is { } tid
            && await db.Transactions.FirstOrDefaultAsync(t => t.Id == tid && t.UserId == userId) is { } income)
            db.Transactions.Remove(income);

        return await SaveAsync(db);
    }

    /// <summary>Removes the job. A paid job's income stays in the ledger: that money did come in.</summary>
    public async Task<Result> DeleteAsync(int id, int userId)
    {
        await using var db = await factory.CreateDbContextAsync();
        var job = await db.FreelanceJobs.FirstOrDefaultAsync(j => j.Id == id && j.UserId == userId);
        if (job is null)
            return NotFound();

        db.FreelanceJobs.Remove(job);
        await db.SaveChangesAsync();
        return Result.Ok();
    }

    /// <summary>The user's Freelas category, created if they deleted or never had it.</summary>
    private async Task<int> FreelanceCategoryAsync(int userId)
    {
        await categories.EnsureDefaultsAsync(userId);
        var all = await categories.GetAllAsync(userId);
        if (all.FirstOrDefault(c => c.Slug == CategorySlug) is { } existing)
            return existing.Id;

        var created = await categories.CreateAsync("Freelas", userId);
        return created.Value?.Id ?? (await categories.GetAllAsync(userId)).First(c => c.Slug == CategorySlug).Id;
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

    private static Result NotFound() => Result.Fail(nameof(FreelanceJob), "Trabalho não encontrado");
}
