using TrustFinance.Domain.Notifications;

namespace TrustFinance.Domain.Entities;

/// <summary>
/// A Google or GitHub identity tied to a user, so "Continuar com Google" can sign them in.
///
/// Created from "Meu perfil", by someone already signed in, or — for GitHub only — by the
/// first sign-in of a username the owner listed in <c>Auth:GitHub:AllowedLogins</c>. Any
/// other identity nobody linked never opens an account, and never creates one. That is what
/// keeps a stranger's Google account — or a typo-squatted email — from walking in.
/// </summary>
public class ExternalLogin : Notifiable, IAuditable
{
    public const int MaxProviderLength = 20;
    public const int MaxKeyLength = 200;
    public const int MaxEmailLength = 254;

    private ExternalLogin() { }

    public ExternalLogin(string provider, string providerKey, string? email, bool emailVerified, int userId, DateTimeOffset linkedAt)
    {
        AddNotificationIf(string.IsNullOrWhiteSpace(provider) || provider.Length > MaxProviderLength, nameof(Provider), "Provedor inválido");
        AddNotificationIf(string.IsNullOrWhiteSpace(providerKey) || providerKey.Length > MaxKeyLength, nameof(ProviderKey), "Identidade do provedor inválida");
        AddNotificationIf(string.IsNullOrWhiteSpace(email) || !emailVerified, nameof(Email),
            "Este login não tem um e-mail verificado — verifique o e-mail no provedor e tente de novo");
        AddNotificationIf(email is { Length: > MaxEmailLength }, nameof(Email), "E-mail longo demais");
        AddNotificationIf(userId <= 0, nameof(UserId), "Vínculo sem dono");

        Provider = provider?.Trim() ?? string.Empty;
        ProviderKey = providerKey?.Trim() ?? string.Empty;
        Email = email?.Trim() ?? string.Empty;
        UserId = userId;
        LinkedAt = linkedAt;
    }

    public int Id { get; private set; }
    public string Provider { get; private set; } = string.Empty;
    public string ProviderKey { get; private set; } = string.Empty;
    public string Email { get; private set; } = string.Empty;
    public DateTimeOffset LinkedAt { get; private set; }

    public int UserId { get; private set; }
    public User User { get; private set; } = null!;
}
