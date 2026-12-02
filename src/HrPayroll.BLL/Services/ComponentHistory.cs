using HrPayroll.BLL.Dtos;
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

    /// <summary>The first value that starts after a date (a scheduled change), or null.</summary>
    public static EmployeeComponent? NextAfter(IEnumerable<EmployeeComponent> rows, DateTime date) =>
        rows.Where(r => r.EffectiveFrom.Date > date.Date).OrderBy(r => r.EffectiveFrom).FirstOrDefault();

    /// <summary>Whether a value is over, in effect, or not started yet on <paramref name="today"/>.</summary>
    public static ValueTiming TimingOf(EmployeeComponent row, DateTime today) =>
        row.EffectiveFrom.Date > today.Date ? ValueTiming.Scheduled
        : row.EffectiveTo != null && row.EffectiveTo.Value.Date < today.Date ? ValueTiming.Past
        : ValueTiming.Current;

    /// <summary>Whether <see cref="Apply"/> with these arguments would record anything (without changing the rows).</summary>
    public static bool WouldChange(IEnumerable<EmployeeComponent> rows, DateTime date, decimal amount)
    {
        date = date.Date;
        var list = rows as IList<EmployeeComponent> ?? rows.ToList();
        var exact = list.FirstOrDefault(r => r.EffectiveFrom.Date == date);
        if (exact != null) return exact.Amount != amount;
        var previous = list.Where(r => r.EffectiveFrom.Date < date).OrderByDescending(r => r.EffectiveFrom).FirstOrDefault();
        return (previous?.Amount ?? 0m) != amount;
    }

    /// <summary>
    /// Sets the value that applies from <paramref name="date"/> onward.
    /// Returns whether anything changed and, when a new row was created, that row (the caller attaches it).
    /// </summary>
    public static (bool Changed, EmployeeComponent? Added) Apply(IList<EmployeeComponent> rows, DateTime date, decimal amount)
    {
        date = date.Date;
        if (!WouldChange(rows, date, amount)) return (false, null);

        // Same start date: correct that row instead of creating a duplicate.
        var exact = rows.FirstOrDefault(r => r.EffectiveFrom.Date == date);
        if (exact != null)
        {
            exact.Amount = amount;
            return (true, null);
        }

        var previous = rows.Where(r => r.EffectiveFrom.Date < date).OrderByDescending(r => r.EffectiveFrom).FirstOrDefault();

        // Each decision is its own row, even when a later row has the same amount: merging them would make a later
        // correction on this date overwrite the later (scheduled) value too.
        var next = NextAfter(rows, date);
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
