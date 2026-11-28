using HrPayroll.BLL.Dtos;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace HrPayroll.Web.ViewModels;

public class HomeViewModel
{
    /// <summary>True when the user's role may see own payslips; the card is hidden otherwise.</summary>
    public bool ShowMyPay { get; set; }
    /// <summary>Null when the account is not linked to an employee.</summary>
    public MyPayDto? My { get; set; }

    /// <summary>Staff figures; only the parts the user may see are filled.</summary>
    public DashboardDto Dashboard { get; set; } = new();
    public bool ShowEmployees { get; set; }
    public bool ShowPayroll { get; set; }
    public bool CanOpenMonthly { get; set; }
    public bool CanOpenPayroll { get; set; }
}

public class PayrollIndexViewModel
{
    public List<PayrollPeriodListItemDto> Periods { get; set; } = new();
}

public class PayrollSheetViewModel
{
    public PayrollSheetDto Sheet { get; set; } = new();
    public List<SelectListItem> BranchOptions { get; set; } = new();
    public int? BranchId { get; set; }
    public string? Search { get; set; }

    // What this user may do (the service layer enforces the rules; these only decide which buttons to show)
    public bool CanCalculate { get; set; }
    public bool CanApprove { get; set; }
    public bool CanLock { get; set; }
    public bool CanUnlock { get; set; }
    public bool CanEditInputs { get; set; }
}
