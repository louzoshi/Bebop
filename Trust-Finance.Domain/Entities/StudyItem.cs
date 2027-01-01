using TrustFinance.Domain.Notifications;

namespace TrustFinance.Domain.Entities;

/// <summary>Stored as a number: append new kinds at the end.</summary>
public enum StudyKind
{
    Course = 0,
    Certification = 1,
    Book = 2,
    Research = 3
}

/// <summary>What progress is counted in. Stored as a number: append at the end.</summary>
public enum StudyUnit
{
    Percent = 0,
    Lessons = 1,
    Hours = 2,
    Pages = 3,
    Chapters = 4
}

/// <summary>
/// Something being studied — a course, a certification, a book, a thesis — with how big it
/// is, how much is done and, optionally, when it should be finished. Reaching the total
/// finishes it on that day; going back below the total reopens it.
/// </summary>
public class StudyItem : Notifiable, IVersioned, IAuditable
{
    public const int MaxTitleLength = 120;
    public const int MaxInstitutionLength = 80;
    public const int MaxLinkLength = 500;
    public const int MaxTotal = 100_000;

    private StudyItem() { }

    public StudyItem(string title, StudyKind kind, string? institution, int total, StudyUnit unit,
        DateOnly? dueDate, string? link, int userId)
    {
        AddNotificationIf(userId <= 0, nameof(UserId), "Estudo sem dono");
        UserId = userId;
        Describe(title, kind, institution, total, unit, dueDate, link);
    }

    public int Id { get; private set; }

    /// <summary>Stamped by the database on every write. See <see cref="IVersioned"/>.</summary>
    public int Version { get; private set; }

    public string Title { get; private set; } = string.Empty;
    public StudyKind Kind { get; private set; }
    public string? Institution { get; private set; }

    public int Total { get; private set; }
    public int Done { get; private set; }
    public StudyUnit Unit { get; private set; }

    public DateOnly? DueDate { get; private set; }
    public DateOnly? CompletedOn { get; private set; }

    /// <summary>The course page or the certificate. Only http(s): it is rendered as a link.</summary>
    public string? Link { get; private set; }

    public int UserId { get; private set; }
    public User User { get; private set; } = null!;

    public bool IsCompleted => CompletedOn is not null;
    public int Remaining => Total - Done;
    public decimal Percent => Total == 0 ? 0m : Done * 100m / Total;

    public bool IsLate(DateOnly today) => !IsCompleted && DueDate < today;

    /// <summary>
    /// How much per week reaches the total by the due date, rounded up; the week in progress
    /// counts. Null when there is no deadline, it has passed, or there is nothing left.
    /// </summary>
    public int? NeededPerWeek(DateOnly today)
    {
        if (IsCompleted || DueDate is not { } due || due < today)
            return null;

        var days = due.DayNumber - today.DayNumber + 1;
        var weeks = (days + 6) / 7;
        return (Remaining + weeks - 1) / weeks;
    }

    public void Describe(string title, StudyKind kind, string? institution, int total, StudyUnit unit,
        DateOnly? dueDate, string? link)
    {
        var t = (title ?? string.Empty).Trim();
        var i = string.IsNullOrWhiteSpace(institution) ? null : institution.Trim();
        var l = string.IsNullOrWhiteSpace(link) ? null : link.Trim();

        // A percentage is always out of 100, whatever the form had in the other field.
        if (unit == StudyUnit.Percent)
            total = 100;

        AddNotificationIf(t.Length is < 2 or > MaxTitleLength, nameof(Title),
            $"O nome deve ter entre 2 e {MaxTitleLength} caracteres");
        AddNotificationIf(!Enum.IsDefined(kind), nameof(Kind), "Tipo inválido");
        AddNotificationIf(!Enum.IsDefined(unit), nameof(Unit), "Unidade inválida");
        AddNotificationIf(i?.Length > MaxInstitutionLength, nameof(Institution),
            $"A instituição deve ter até {MaxInstitutionLength} caracteres");
        AddNotificationIf(total is < 1 or > MaxTotal, nameof(Total), $"O total deve ficar entre 1 e {MaxTotal:N0}");
        AddNotificationIf(l?.Length > MaxLinkLength || (l is not null && !IsWebLink(l)), nameof(Link),
            "O link precisa começar com http:// ou https://");

        // Changing the size of something finished, or below what is done, would leave the
        // progress and the completion date telling different stories.
        AddNotificationIf(Done > 0 && unit != Unit, nameof(Unit),
            "Zere o progresso antes de trocar a unidade");
        AddNotificationIf(unit == Unit && total < Done, nameof(Total),
            $"O total não pode ser menor que o que já foi feito ({Done})");
        AddNotificationIf(IsCompleted && unit == Unit && total != Total, nameof(Total),
            "Este estudo já foi concluído; reabra-o antes de mudar o total");

        if (IsInvalid)
            return;

        Title = t;
        Kind = kind;
        Institution = i;
        Total = total;
        Unit = unit;
        DueDate = dueDate;
        Link = l;
    }

    /// <summary>
    /// Records where things stand, as an absolute amount ("aula 12 de 40"). When that is the
    /// total, <paramref name="on"/> becomes the completion date.
    /// </summary>
    public void SetProgress(int done, DateOnly on)
    {
        AddNotificationIf(done < 0 || done > Total, nameof(Done), $"O progresso deve ficar entre 0 e {Total}");
        if (IsInvalid)
            return;

        Done = done;
        CompletedOn = done == Total ? CompletedOn ?? on : null;
    }

    private static bool IsWebLink(string link) =>
        Uri.TryCreate(link, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}
