using HrPayroll.DAL.Data;
using HrPayroll.DAL.Repositories.Interfaces;

namespace HrPayroll.DAL.Repositories;

public class UnitOfWork : IUnitOfWork
{
    private readonly AppDbContext _context;
    private readonly Dictionary<Type, object> _repos = new();

    public UnitOfWork(AppDbContext context)
    {
        _context = context;
        Employees = new EmployeeRepository(context);
        Periods = new PayrollPeriodRepository(context);
        Payslips = new PayslipRepository(context);
        Components = new PayComponentRepository(context);
        AuditLogs = new AuditLogRepository(context);
    }

    public IEmployeeRepository Employees { get; }
    public IPayrollPeriodRepository Periods { get; }
    public IPayslipRepository Payslips { get; }
    public IPayComponentRepository Components { get; }
    public IAuditLogRepository AuditLogs { get; }

    public IGenericRepository<T> Repository<T>() where T : class
    {
        if (!_repos.TryGetValue(typeof(T), out var repo))
        {
            repo = new GenericRepository<T>(_context);
            _repos[typeof(T)] = repo;
        }
        return (IGenericRepository<T>)repo;
    }

    public Task<int> CommitAsync(CancellationToken ct = default) => _context.SaveChangesAsync(ct);

    public void Dispose() => _context.Dispose();
}
