using System.Security.Claims;
using ChatCraft.Application.Panel;
using Microsoft.AspNetCore.Components.Authorization;

namespace ChatCraft.Web.Panel;

public static class PanelServiceCollectionExtensions
{
    public static IServiceCollection AddChatCraftPanel(this IServiceCollection services)
    {
        services.AddSingleton<OperatorSessionRegistry>();
        services.AddScoped<IOperatorSession, BlazorOperatorSession>();
        return services.AddPanelApplication();
    }
}

internal sealed class BlazorOperatorSession : IOperatorSession, IDisposable
{
    private readonly AuthenticationStateProvider authentication;
    private readonly OperatorSessionRegistry sessions;
    private volatile Task<AuthenticationState>? changedState;

    public BlazorOperatorSession(AuthenticationStateProvider authentication, OperatorSessionRegistry sessions)
    {
        this.authentication = authentication;
        this.sessions = sessions;
        authentication.AuthenticationStateChanged += OnAuthenticationStateChanged;
    }

    private void OnAuthenticationStateChanged(Task<AuthenticationState> state) => changedState = state;

    public async Task<bool> IsActiveAsync()
    {
        var user = (await (changedState ?? authentication.GetAuthenticationStateAsync())).User;
        var sid = user.FindFirstValue("sid");
        return user.Identity?.IsAuthenticated == true && !string.IsNullOrWhiteSpace(sid) && sessions.IsActive(sid);
    }

    public void Dispose() => authentication.AuthenticationStateChanged -= OnAuthenticationStateChanged;
}
