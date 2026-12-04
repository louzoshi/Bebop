using TrustFinance.Domain.Notifications;

namespace TrustFinance.Domain.Entities;

/// <summary>Where a freelance job stands. The order is the order work normally moves in.</summary>
public enum FreelanceStatus
{
    Proposal = 1,
    InProgress = 2,
    Delivered = 3,
    Paid = 4,
    Cancelled = 5
}

/// <summary>
/// A piece of freelance work: who it is for, what it is, what it pays and where it stands.
///
/// Getting paid is the moment it touches the ledger. <see cref="MarkPaid"/> records the
/// date and the income transaction it produced, so the money is counted once — as cash on
/// the dashboard — and the job only remembers which row that was.
/// </summary>
public class FreelanceJob : Notifiable, IVersioned, IAuditable
{
    public const int MaxClientLength = 80;
    public const int MaxTitleLength = 100;
    public const int MaxNotesLength = 500;

    private FreelanceJob() { }

    public FreelanceJob(string client, string title, decimal amount, DateOnly? dueDate, string? notes, int userId)
    {
        Describe(client, title, amount, dueDate, notes);
        AddNotificationIf(userId <= 0, nameof(UserId), "Trabalho sem dono");

        Status = FreelanceStatus.Proposal;
        UserId = userId;
    }

    public int Id { get; private set; }

    /// <summary>Stamped by the database on every write. See <see cref="IVersioned"/>.</summary>
    public int Version { get; private set; }

    public string Client { get; private set; } = string.Empty;
    public string Title { get; private set; } = string.Empty;
    public decimal Amount { get; private set; }
    public FreelanceStatus Status { get; private set; }
    public DateOnly? DueDate { get; private set; }
    public DateOnly? PaidOn { get; private set; }
    public string? Notes { get; private set; }

    /// <summary>The income row created when the job was paid, if it still exists.</summary>
    public int? TransactionId { get; private set; }
    public Transaction? Transaction { get; private set; }

    public int UserId { get; private set; }
    public User User { get; private set; } = null!;

    public bool IsOpen => Status is FreelanceStatus.Proposal or FreelanceStatus.InProgress or FreelanceStatus.Delivered;

    /// <summary>Overdue: past the due date and still not delivered.</summary>
    public bool IsLate(DateOnly today) =>
        DueDate is { } due && due < today && Status is FreelanceStatus.Proposal or FreelanceStatus.InProgress;

    public void Describe(string client, string title, decimal amount, DateOnly? dueDate, string? notes)
    {
        var c = (client ?? string.Empty).Trim();
        var t = (title ?? string.Empty).Trim();
        var n = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();

        AddNotificationIf(c.Length is < 2 or > MaxClientLength, nameof(Client),
            $"O cliente deve ter entre 2 e {MaxClientLength} caracteres");
        AddNotificationIf(t.Length is < 2 or > MaxTitleLength, nameof(Title),
            $"O projeto deve ter entre 2 e {MaxTitleLength} caracteres");
        AddNotificationIf(amount <= 0, nameof(Amount), "O valor precisa ser maior que zero");
        AddNotificationIf(n is { Length: > MaxNotesLength }, nameof(Notes),
            $"As anotações podem ter até {MaxNotesLength} caracteres");
        // A paid job's amount is what landed in the ledger; changing it here would make
        // the two disagree. Undo the payment first, then correct.
        AddNotificationIf(Status == FreelanceStatus.Paid && Amount != 0 && amount != Amount, nameof(Amount),
            "Este trabalho já foi pago — desfaça o pagamento para mudar o valor");

        if (IsInvalid)
            return;

        Client = c;
        Title = t;
        Amount = amount;
        DueDate = dueDate;
        Notes = n;
    }

    /// <summary>Moves between the unpaid states. Paying goes through <see cref="MarkPaid"/>.</summary>
    public void MoveTo(FreelanceStatus status)
    {
        AddNotificationIf(!Enum.IsDefined(status), nameof(Status), "Situação inválida");
        AddNotificationIf(status == FreelanceStatus.Paid, nameof(Status), "Use \"Marcar como pago\" para registrar o pagamento");
        AddNotificationIf(Status == FreelanceStatus.Paid, nameof(Status), "Este trabalho já foi pago — desfaça o pagamento primeiro");

        if (IsValid)
            Status = status;
    }

    /// <summary>
    /// Records the payment and the income row it became. The row is passed rather than its
    /// id so both are saved together: the id does not exist until the database assigns it.
    /// </summary>
    public void MarkPaid(DateOnly paidOn, Transaction income)
    {
        AddNotificationIf(Status == FreelanceStatus.Paid, nameof(Status), "Este trabalho já foi pago");
        AddNotificationIf(Status == FreelanceStatus.Cancelled, nameof(Status), "Um trabalho cancelado não pode ser pago");
        AddNotificationIf(paidOn == default, nameof(PaidOn), "Informe a data do pagamento");
        AddNotificationIf(income is null || income.Type != TransactionType.Income || income.Amount != Amount,
            nameof(Transaction), "O recebimento precisa ser uma receita com o valor do trabalho");

        if (IsInvalid)
            return;

        Status = FreelanceStatus.Paid;
        PaidOn = paidOn;
        Transaction = income;
    }

    /// <summary>Back to delivered; the caller removes the income row it pointed at.</summary>
    public void UndoPayment()
    {
        AddNotificationIf(Status != FreelanceStatus.Paid, nameof(Status), "Este trabalho não está pago");

        if (IsInvalid)
            return;

        Status = FreelanceStatus.Delivered;
        PaidOn = null;
        TransactionId = null;
        Transaction = null;
    }
}
