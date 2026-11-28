using HrPayroll.BLL.Services;
using HrPayroll.BLL.Services.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace HrPayroll.BLL.Extensions;

public static class BllServiceCollectionExtensions
{
    // Register business services here as phases add them (EmployeeService, PayrollService, ...)
    public static IServiceCollection AddBusinessServices(this IServiceCollection services)
    {
        services.AddMemoryCache();
        services.AddScoped<IPermissionService, PermissionService>();
        services.AddScoped<IAuditService, AuditService>();
        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<IRoleService, RoleService>();
        services.AddScoped<IBranchService, BranchService>();
        services.AddScoped<IEmployeeService, EmployeeService>();
        services.AddScoped<ICompanyShareService, CompanyShareService>();
        services.AddScoped<IEmployeeImportService, EmployeeImportService>();
        services.AddScoped<IPayComponentService, PayComponentService>();
        services.AddScoped<IMonthlyInputService, MonthlyInputService>();
        services.AddScoped<IMonthlyInputImportService, MonthlyInputImportService>();
        services.AddScoped<IPayrollService, PayrollService>();
        services.AddScoped<IPayslipService, PayslipService>();
        services.AddScoped<IReportService, ReportService>();
        services.AddScoped<IDashboardService, DashboardService>();
        services.AddScoped<IAuditQueryService, AuditQueryService>();
        return services;
    }
}
