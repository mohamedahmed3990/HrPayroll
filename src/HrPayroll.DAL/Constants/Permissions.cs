namespace HrPayroll.DAL.Constants;

/// <summary>Permission keys. The role-to-permission mapping lives in the RolePermissions table (editable in the UI).</summary>
public static class Permissions
{
    public const string MyPayslipsView = "MyPayslips.View";

    public const string EmployeesView = "Employees.View";
    public const string EmployeesEdit = "Employees.Edit";
    public const string BranchesManage = "Branches.Manage";
    public const string EmployeeComponentsEdit = "EmployeeComponents.Edit";

    public const string ComponentsManage = "Components.Manage";

    public const string MonthlyInputsView = "MonthlyInputs.View";
    public const string MonthlyInputsEdit = "MonthlyInputs.Edit";

    public const string PayrollView = "Payroll.View";
    public const string PayrollCalculate = "Payroll.Calculate";
    public const string PayrollApprove = "Payroll.Approve";
    public const string PayrollLock = "Payroll.Lock";
    public const string PayrollUnlock = "Payroll.Unlock";

    /// <summary>See the company contributions (employer cost) on the payroll sheet and in reports.</summary>
    public const string CompanyShareView = "CompanyShare.View";

    public const string ReportsView = "Reports.View";
    public const string UsersManage = "Users.Manage";
    public const string RolesManage = "Roles.Manage";
    public const string AuditView = "Audit.View";

    public static readonly string[] All =
    {
        MyPayslipsView, EmployeesView, EmployeesEdit, BranchesManage, EmployeeComponentsEdit,
        ComponentsManage, MonthlyInputsView, MonthlyInputsEdit,
        PayrollView, PayrollCalculate, PayrollApprove, PayrollLock, PayrollUnlock,
        CompanyShareView, ReportsView, UsersManage, RolesManage, AuditView
    };

    /// <summary>Default mapping used by the seeder. Admin gets everything.</summary>
    public static readonly Dictionary<string, string[]> Defaults = new()
    {
        [AppRoles.Employee] = new[] { MyPayslipsView },
        [AppRoles.Manager] = new[]
        {
            MyPayslipsView, EmployeesView, EmployeesEdit, BranchesManage, EmployeeComponentsEdit,
            PayrollView, ReportsView
        },
        [AppRoles.Accounting] = new[]
        {
            MyPayslipsView, EmployeesView, MonthlyInputsView, MonthlyInputsEdit,
            PayrollView, PayrollCalculate, PayrollApprove, PayrollLock, ReportsView
        },
        [AppRoles.Admin] = All
    };
}
