using Microsoft.EntityFrameworkCore;
using TrustFinance.Data;
using TrustFinance.Domain.Entities;
using TrustFinance.Domain.Notifications;
using TrustFinance.Domain.Planning;

namespace TrustFinance.App.Services;

/// <summary>A goal with what it takes to reach it, as the screens show it.</summary>
public sealed record GoalView(SavingsGoal Goal, GoalPlan Plan);

/// <summary>Savings goals, scoped to their owner, each with its plan against the real monthly surplus.</summary>
public class SavingsGoalService(IDbContextFactory<TrustFinanceDbContext> factory, TimeProvider clock)
{
    private DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

    public async Task<List<SavingsGoal>> GetAllAsync(int userId)
    {
        await using var db = await factory.CreateDbContextAsync();
        var goals = await db.SavingsGoals.AsNoTracking().Where(g => g.UserId == userId).ToListAsync();
        return goals.OrderBy(g => g.TargetDate ?? DateOnly.MaxValue).ThenBy(g => g.Name).ToList();
    }

    /// <summary>Every goal with its plan, and the average surplus the plans were measured against.</summary>
    public async Task<(List<GoalView> Goals, decimal MonthlySurplus)> GetPlansAsync(int userId)
    {
        var today = Today;
        var goals = await GetAllAsync(userId);

        await using var db = await factory.CreateDbContextAsync();
        var since = new DateOnly(today.Year, today.Month, 1).AddMonths(-3);
        var recent = await db.Transactions.AsNoTracking()
            .Where(t => t.UserId == userId && t.Date >= since)
            .ToListAsync();

        var surplus = Surplus.MonthlyAverage(recent, today);
        return (goals.Select(g => new GoalView(g, GoalPlan.For(g, today, surplus))).ToList(), surplus);
    }

    public async Task<Result<SavingsGoal>> CreateAsync(SavingsGoal goal)
    {
        if (goal.IsInvalid)
            return Result<SavingsGoal>.Fail(goal);

        await using var db = await factory.CreateDbContextAsync();
        db.SavingsGoals.Add(goal);
        await db.SaveChangesAsync();
        return Result<SavingsGoal>.Ok(goal);
    }

    public async Task<Result> UpdateAsync(int id, int userId, int expectedVersion, string name, decimal targetAmount, DateOnly? targetDate)
    {
        await using var db = await factory.CreateDbContextAsync();
        var goal = await db.SavingsGoals.FirstOrDefaultAsync(g => g.Id == id && g.UserId == userId);
        if (goal is null)
            return NotFound();
        if (goal.Version != expectedVersion)
            return Concurrency.Conflict();

        goal.Describe(name, targetAmount, targetDate);
        if (goal.IsInvalid)
            return Result.Fail(goal);

        return await SaveAsync(db);
    }

    /// <summary>Puts money aside for the goal (positive) or takes it back (negative).</summary>
    public async Task<Result> DepositAsync(int id, int userId, decimal amount)
    {
        await using var db = await factory.CreateDbContextAsync();
        var goal = await db.SavingsGoals.FirstOrDefaultAsync(g => g.Id == id && g.UserId == userId);
        if (goal is null)
            return NotFound();

        goal.Deposit(amount);
        if (goal.IsInvalid)
            return Result.Fail(goal);

        return await SaveAsync(db);
    }

    public async Task<Result> DeleteAsync(int id, int userId)
    {
        await using var db = await factory.CreateDbContextAsync();
        var goal = await db.SavingsGoals.FirstOrDefaultAsync(g => g.Id == id && g.UserId == userId);
        if (goal is null)
            return NotFound();

        db.SavingsGoals.Remove(goal);
        await db.SaveChangesAsync();
        return Result.Ok();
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

    private static Result NotFound() => Result.Fail(nameof(SavingsGoal), "Meta não encontrada");
}
