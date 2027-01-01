using TrustFinance.Domain.Entities;

namespace TrustFinance.Domain.Studies;

/// <summary>The three numbers the year is followed by.</summary>
public sealed record StudySummary(int InProgress, int CompletedThisYear, int Late)
{
    public static StudySummary From(IReadOnlyCollection<StudyItem> items, DateOnly today) => new(
        items.Count(i => !i.IsCompleted),
        items.Count(i => i.CompletedOn?.Year == today.Year),
        items.Count(i => i.IsLate(today)));
}
