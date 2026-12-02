using HrPayroll.BLL.Dtos;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Constants;
using HrPayroll.Web.Authorization;
using HrPayroll.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace HrPayroll.Web.Controllers;

/// <summary>Read-only view of the audit trail (who changed what, and when). Administrators only by default.</summary>
[HasPermission(Permissions.AuditView)]
public class AuditController : Controller
{
    private readonly IAuditQueryService _audit;
    public AuditController(IAuditQueryService audit) => _audit = audit;

    // The filter is called "action" in the URL (?action=Approve). A C# parameter named "action" would NOT receive it:
    // MVC fills a parameter with that name from the ROUTE (the current action, "Index"). So the query string is named explicitly.
    [HttpGet]
    public async Task<IActionResult> Index(DateTime? from, DateTime? to, string? user, [FromQuery(Name = "action")] string? auditAction,
        string? entity, string? text, int page = 1, int? pageSize = null)
    {
        var action = auditAction;
        var size = PagerModel.NormalizePageSize(pageSize);
        var query = new AuditQueryDto
        {
            FromLocalDate = from, ToLocalDate = to, User = user, Action = action, Entity = entity, Text = text, Page = page, PageSize = size
        };
        var result = await _audit.GetPagedAsync(query);

        var route = new Dictionary<string, string> { ["pageSize"] = size.ToString() };
        void Keep(string key, string? value) { if (!string.IsNullOrWhiteSpace(value)) route[key] = value; }
        Keep("from", from?.ToString("yyyy-MM-dd")); Keep("to", to?.ToString("yyyy-MM-dd"));
        Keep("user", user); Keep("action", action); Keep("entity", entity); Keep("text", text);

        return View(new AuditIndexViewModel
        {
            Result = result, Query = query,
            ActionOptions = (await _audit.GetActionsAsync()).Select(a => new SelectListItem(a, a, a == action)).ToList(),
            EntityOptions = (await _audit.GetEntitiesAsync()).Select(e => new SelectListItem(e, e, e == entity)).ToList(),
            Pager = new PagerModel
            {
                Page = result.Page, TotalPages = result.TotalPages, TotalCount = result.TotalCount, Route = route, PageSize = size
            }
        });
    }
}
