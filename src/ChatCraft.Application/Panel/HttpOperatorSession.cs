using System.Security.Claims;

namespace ChatCraft.Application.Panel;

internal sealed class HttpOperatorSession(IHttpContextAccessor accessor, OperatorSessionRegistry sessions) : IOperatorSession
{
    public Task<bool> IsActiveAsync()
    {
        var user = accessor.HttpContext?.User;
        return Task.FromResult(user?.Identity?.IsAuthenticated == true
            && user.FindFirstValue("sid") is string id && sessions.IsActive(id));
    }
}
