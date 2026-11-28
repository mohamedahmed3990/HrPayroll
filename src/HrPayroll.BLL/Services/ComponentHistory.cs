using HrPayroll.DAL.Entities;

namespace HrPayroll.BLL.Services;

/// <summary>
/// Effective-dated values of one component for one employee. A raise never rewrites the past:
/// it closes the row in effect and starts a new one, so older payslips can always be explained.
/// </summary>
public static class ComponentHistory
{
    /// <summary>The row in effect on a date: started on or before it and not yet ended.</summary>
    public static EmployeeComponent? InEffect(IEnumerable<EmployeeComponent> rows, DateTime date)
    {
        date = date.Date;
        return rows.Where(r => r.EffectiveFrom.Date <= date && (r.EffectiveTo == null || r.EffectiveTo.Value.Date >= date))
                   .OrderByDescending(r => r.EffectiveFrom)
                   .FirstOrDefault();
    }

    /// <summary>
    /// Sets the value that applies from <paramref name="date"/> onward.
    /// Returns whether anything changed and, when a new row was created, that row (the caller attaches it).
    /// </summary>
    public static (bool Changed, EmployeeComponent? Added) Apply(IList<EmployeeComponent> rows, DateTime date, decimal amount)
    {
        date = date.Date;

        // Same start date: correct that row instead of creating a duplicate.
        var exact = rows.FirstOrDefault(r => r.EffectiveFrom.Date == date);
        if (exact != null)
        {
            if (exact.Amount == amount) return (false, null);
            exact.Amount = amount;
            return (true, null);
        }

        var previous = rows.Where(r => r.EffectiveFrom.Date < date).OrderByDescending(r => r.EffectiveFrom).FirstOrDefault();
        if ((previous?.Amount ?? 0m) == amount) return (false, null);   // nothing to record

        var next = rows.Where(r => r.EffectiveFrom.Date > date).OrderBy(r => r.EffectiveFrom).FirstOrDefault();
        var added = new EmployeeComponent
        {
            Amount = amount,
            EffectiveFrom = date,
            EffectiveTo = next?.EffectiveFrom.Date.AddDays(-1)   // a later scheduled change stays intact
        };
        if (previous != null) previous.EffectiveTo = date.AddDays(-1);
        rows.Add(added);
        return (true, added);
    }
}
