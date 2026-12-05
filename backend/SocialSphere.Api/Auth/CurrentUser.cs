using System.Security.Claims;

namespace SocialSphere.Api.Auth;

/// <summary>The signed-in user for the current request. Every query on user-owned data filters by <see cref="Id"/>.</summary>
public sealed class CurrentUser(IHttpContextAccessor accessor)
{
    private Guid? _backgroundUser;

    /// <summary>
    /// Backend jobs (the scheduled publisher) have no request and no sign-in. They create their own scope per post and
    /// act as that post's owner, so every query is still limited to that one user's rows. Request code never calls this.
    /// </summary>
    public void RunAs(Guid userId) => _backgroundUser = userId;

    public Guid Id
    {
        get
        {
            if (_backgroundUser is { } background) return background;
            var value = accessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier);
            return Guid.TryParse(value, out var id)
                ? id
                : throw new InvalidOperationException("No signed-in user on this request.");
        }
    }
}
