namespace HrPayroll.DAL.Repositories.Interfaces;

public interface IUnitOfWork : IDisposable
{
    IEmployeeRepository Employees { get; }
    IPayrollPeriodRepository Periods { get; }
    IPayslipRepository Payslips { get; }
    IPayComponentRepository Components { get; }
    IAuditLogRepository AuditLogs { get; }

    /// <summary>Generic repository for any other entity (Branch, PayComponent, MonthlyInput...).</summary>
    IGenericRepository<T> Repository<T>() where T : class;

    /// <summary>Saves everything tracked by the unit of work in one transaction.</summary>
    Task<int> CommitAsync(CancellationToken ct = default);
}
