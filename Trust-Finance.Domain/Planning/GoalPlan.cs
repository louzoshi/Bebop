using TrustFinance.Domain.Entities;

namespace TrustFinance.Domain.Planning;

/// <summary>
/// What it takes to reach a <see cref="SavingsGoal"/>: how much is left, how many months
/// there are to do it in, what that means per month — and whether the money the user
/// actually has left over each month is enough.
/// </summary>
public sealed record GoalPlan(
    decimal Remaining,
    decimal Percent,
    int? MonthsLeft,
    decimal? NeededPerMonth,
    decimal MonthlySurplus,
    DateOnly? EstimatedDate,
    bool IsReached,
    bool IsOverdue)
{
    /// <summary>
    /// Whether the average surplus covers the monthly need. Null when there is no date to
    /// measure against, or nothing left to do.
    /// </summary>
    public bool? OnTrack => IsReached ? true : NeededPerMonth is { } need ? MonthlySurplus >= need : null;

    public static GoalPlan For(SavingsGoal goal, DateOnly today, decimal monthlySurplus)
    {
        var remaining = Math.Max(goal.TargetAmount - goal.SavedAmount, 0m);
        var percent = goal.TargetAmount <= 0 ? 0m : Math.Min(goal.SavedAmount / goal.TargetAmount * 100m, 100m);
        var reached = remaining == 0;

        int? monthsLeft = null;
        decimal? needed = null;
        var overdue = false;

        if (goal.TargetDate is { } target && !reached)
        {
            overdue = target < today;
            monthsLeft = overdue ? 0 : MonthsToSaveIn(today, target);
            needed = overdue ? remaining : Math.Round(remaining / monthsLeft.Value, 2, MidpointRounding.AwayFromZero);
        }

        DateOnly? estimate = null;
        if (!reached && monthlySurplus > 0)
        {
            // The current month is the first of them: one month of surplus lands this month,
            // so n months of saving end n − 1 months from now.
            var months = (int)Math.Ceiling(remaining / monthlySurplus);
            estimate = today.AddMonths(Math.Min(months, 1200) - 1);
        }

        return new GoalPlan(remaining, percent, monthsLeft, needed, monthlySurplus, estimate, reached, overdue);
    }

    /// <summary>
    /// How many months of saving fit before <paramref name="target"/>, counting this one.
    /// The target's own month counts only if the date gets there — its day is on or after
    /// today's, or it is the month's last day (31/01 → 28/02 is a full month). So
    /// 03/12 → 31/01 is two (Dec, Jan) and 03/12 → 01/02 is also two: February's saving
    /// would come too late.
    /// </summary>
    public static int MonthsToSaveIn(DateOnly today, DateOnly target)
    {
        var lastDay = target.Day == DateTime.DaysInMonth(target.Year, target.Month);
        var months = MonthsBetween(today, target) + (target.Day >= today.Day || lastDay ? 1 : 0);
        return Math.Max(months, 1);
    }

    /// <summary>What all unfinished goals with a date ask for each month, together.</summary>
    public static decimal TotalNeededPerMonth(IEnumerable<GoalPlan> plans) =>
        plans.Where(p => !p.IsReached).Sum(p => p.NeededPerMonth ?? 0m);

    private static int MonthsBetween(DateOnly from, DateOnly to) =>
        (to.Year - from.Year) * 12 + to.Month - from.Month;
}

/// <summary>How much is left over in a typical month, from the ledger.</summary>
public static class Surplus
{
    /// <summary>
    /// Income minus expense, averaged over the last <paramref name="months"/> complete
    /// months. Transfers are neither. The current month is left out because it is not
    /// over: on the 3rd it would show almost no income and drag the average down.
    /// Months before the first transaction are not counted, so a ledger started last month
    /// is not averaged against two empty ones.
    /// </summary>
    public static decimal MonthlyAverage(IEnumerable<Transaction> transactions, DateOnly today, int months = 3)
    {
        var thisMonth = new DateOnly(today.Year, today.Month, 1);
        var from = thisMonth.AddMonths(-months);

        var rows = transactions.Where(t => !t.IsTransfer && t.Date >= from && t.Date < thisMonth).ToList();
        if (rows.Count == 0)
            return 0m;

        var first = rows.Min(t => t.Date);
        var firstMonth = new DateOnly(first.Year, first.Month, 1);
        var counted = (thisMonth.Year - firstMonth.Year) * 12 + thisMonth.Month - firstMonth.Month;

        var net = rows.Sum(t => t.SignedAmount);
        return Math.Round(net / Math.Max(counted, 1), 2, MidpointRounding.AwayFromZero);
    }
}
