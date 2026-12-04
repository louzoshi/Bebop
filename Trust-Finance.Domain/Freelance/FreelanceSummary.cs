using TrustFinance.Domain.Entities;

namespace TrustFinance.Domain.Freelance;

/// <summary>The three numbers a freelancer checks: what is owed, what is in the works, what came in this year.</summary>
public sealed record FreelanceSummary(decimal ToReceive, decimal InProgress, decimal ReceivedThisYear, int Late)
{
    public static FreelanceSummary From(IEnumerable<FreelanceJob> jobs, DateOnly today)
    {
        var list = jobs.ToList();
        return new FreelanceSummary(
            ToReceive: list.Where(j => j.Status == FreelanceStatus.Delivered).Sum(j => j.Amount),
            InProgress: list.Where(j => j.Status == FreelanceStatus.InProgress).Sum(j => j.Amount),
            ReceivedThisYear: list.Where(j => j.Status == FreelanceStatus.Paid && j.PaidOn?.Year == today.Year).Sum(j => j.Amount),
            Late: list.Count(j => j.IsLate(today)));
    }
}
