using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;

namespace TrustFinance.App.Services;

/// <summary>
/// The cookie is checked on every HTTP request, but a Blazor page stays open over one
/// long-lived connection. This re-checks the session stamp every minute while it is open,
/// so "sair de todos os dispositivos" also closes a window left open somewhere else.
/// </summary>
public sealed class SessionRevalidator(ILoggerFactory loggerFactory, IServiceScopeFactory scopes, AuthBypass bypass)
    : RevalidatingServerAuthenticationStateProvider(loggerFactory)
{
    protected override TimeSpan RevalidationInterval => TimeSpan.FromMinutes(1);

    protected override async Task<bool> ValidateAuthenticationStateAsync(AuthenticationState state, CancellationToken cancellationToken)
    {
        if (bypass.Enabled || state.User.Identity?.IsAuthenticated != true)
            return true;

        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<UserAccountService>().IsSessionCurrentAsync(state.User);
    }
}
