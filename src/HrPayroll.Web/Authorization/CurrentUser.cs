using System.Security.Claims;
using HrPayroll.DAL.Abstractions;

namespace HrPayroll.Web.Authorization;

public class CurrentUser : ICurrentUser
{
    private readonly IHttpContextAccessor _accessor;
    public CurrentUser(IHttpContextAccessor accessor) => _accessor = accessor;

    private ClaimsPrincipal? Principal => _accessor.HttpContext?.User;
    public string? UserId => Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
    public string? UserName => Principal?.Identity?.IsAuthenticated == true ? Principal.Identity.Name : null;
}
