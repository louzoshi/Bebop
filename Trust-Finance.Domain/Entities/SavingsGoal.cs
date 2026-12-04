using TrustFinance.Domain.Notifications;

namespace TrustFinance.Domain.Entities;

/// <summary>
/// Something the user is saving towards: a name, an amount, optionally a date, and how
/// much is already put aside for it. The saved amount is kept by hand on purpose — money
/// earmarked for a trip is still sitting in the same account as everything else, and only
/// its owner knows how much of it is spoken for.
/// </summary>
public class SavingsGoal : Notifiable, IVersioned, IAuditable
{
    public const int MaxNameLength = 60;

    private SavingsGoal() { }

    public SavingsGoal(string name, decimal targetAmount, DateOnly? targetDate, decimal savedAmount, int userId)
    {
        Describe(name, targetAmount, targetDate);
        AddNotificationIf(savedAmount < 0, nameof(SavedAmount), "O valor guardado não pode ser negativo");
        AddNotificationIf(userId <= 0, nameof(UserId), "Meta sem dono");

        SavedAmount = savedAmount;
        UserId = userId;
    }

    public int Id { get; private set; }

    /// <summary>Stamped by the database on every write. See <see cref="IVersioned"/>.</summary>
    public int Version { get; private set; }

    public string Name { get; private set; } = string.Empty;
    public decimal TargetAmount { get; private set; }
    public DateOnly? TargetDate { get; private set; }
    public decimal SavedAmount { get; private set; }

    public int UserId { get; private set; }
    public User User { get; private set; } = null!;

    public void Describe(string name, decimal targetAmount, DateOnly? targetDate)
    {
        var n = (name ?? string.Empty).Trim();

        AddNotificationIf(n.Length is < 2 or > MaxNameLength, nameof(Name),
            $"O nome deve ter entre 2 e {MaxNameLength} caracteres");
        AddNotificationIf(targetAmount <= 0, nameof(TargetAmount), "O valor da meta precisa ser maior que zero");

        if (IsInvalid)
            return;

        Name = n;
        TargetAmount = targetAmount;
        TargetDate = targetDate;
    }

    /// <summary>Puts money aside (positive) or takes it back (negative). Never below zero.</summary>
    public void Deposit(decimal amount)
    {
        AddNotificationIf(amount == 0, nameof(SavedAmount), "Informe um valor");
        AddNotificationIf(SavedAmount + amount < 0, nameof(SavedAmount),
            "Não dá para retirar mais do que está guardado");

        if (IsValid)
            SavedAmount += amount;
    }
}
