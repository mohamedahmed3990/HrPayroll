using HrPayroll.BLL.Dtos;
using HrPayroll.BLL.Services;
using HrPayroll.DAL.Entities;
using Xunit;

namespace HrPayroll.Tests;

public class ComponentHistoryTests
{
    private static DateTime D(int y, int m, int d) => new(y, m, d);

    [Fact]
    public void First_value_creates_an_open_ended_row()
    {
        var rows = new List<EmployeeComponent>();
        var (changed, added) = ComponentHistory.Apply(rows, D(2026, 1, 1), 2000m);

        Assert.True(changed);
        Assert.NotNull(added);
        Assert.Equal(2000m, added!.Amount);
        Assert.Null(added.EffectiveTo);
    }

    [Fact]
    public void Raise_closes_the_previous_row_the_day_before_and_keeps_history()
    {
        var rows = new List<EmployeeComponent>();
        ComponentHistory.Apply(rows, D(2026, 1, 1), 2000m);
        var (changed, added) = ComponentHistory.Apply(rows, D(2026, 7, 1), 2500m);

        Assert.True(changed);
        Assert.Equal(2, rows.Count);
        var old = rows.First(r => r.Amount == 2000m);
        Assert.Equal(D(2026, 6, 30), old.EffectiveTo);     // the old value still explains June
        Assert.Null(added!.EffectiveTo);
        Assert.Equal(2000m, ComponentHistory.InEffect(rows, D(2026, 6, 15))!.Amount);
        Assert.Equal(2500m, ComponentHistory.InEffect(rows, D(2026, 7, 1))!.Amount);
    }

    [Fact]
    public void Same_value_is_not_recorded_again()
    {
        var rows = new List<EmployeeComponent>();
        ComponentHistory.Apply(rows, D(2026, 1, 1), 2000m);
        var (changed, added) = ComponentHistory.Apply(rows, D(2026, 5, 1), 2000m);

        Assert.False(changed);
        Assert.Null(added);
        Assert.Single(rows);
    }

    [Fact]
    public void Same_start_date_corrects_the_row_instead_of_duplicating()
    {
        var rows = new List<EmployeeComponent>();
        ComponentHistory.Apply(rows, D(2026, 1, 1), 2000m);
        var (changed, added) = ComponentHistory.Apply(rows, D(2026, 1, 1), 2100m);

        Assert.True(changed);
        Assert.Null(added);
        Assert.Single(rows);
        Assert.Equal(2100m, rows[0].Amount);
    }

    [Fact]
    public void Back_dated_change_in_the_middle_keeps_the_later_scheduled_change()
    {
        var rows = new List<EmployeeComponent>();
        ComponentHistory.Apply(rows, D(2026, 1, 1), 1000m);
        ComponentHistory.Apply(rows, D(2026, 10, 1), 3000m);

        ComponentHistory.Apply(rows, D(2026, 5, 1), 2000m);   // inserted between the two

        Assert.Equal(1000m, ComponentHistory.InEffect(rows, D(2026, 4, 30))!.Amount);
        Assert.Equal(2000m, ComponentHistory.InEffect(rows, D(2026, 5, 1))!.Amount);
        Assert.Equal(2000m, ComponentHistory.InEffect(rows, D(2026, 9, 30))!.Amount);
        Assert.Equal(3000m, ComponentHistory.InEffect(rows, D(2026, 10, 1))!.Amount);
    }

    [Fact]
    public void Setting_zero_removes_an_allowance_from_that_date()
    {
        var rows = new List<EmployeeComponent>();
        ComponentHistory.Apply(rows, D(2026, 1, 1), 550m);
        ComponentHistory.Apply(rows, D(2026, 9, 1), 0m);

        Assert.Equal(550m, ComponentHistory.InEffect(rows, D(2026, 8, 31))!.Amount);
        Assert.Equal(0m, ComponentHistory.InEffect(rows, D(2026, 9, 1))!.Amount);
    }

    [Fact]
    public void Nothing_is_in_effect_before_the_first_row()
    {
        var rows = new List<EmployeeComponent>();
        ComponentHistory.Apply(rows, D(2026, 3, 1), 100m);
        Assert.Null(ComponentHistory.InEffect(rows, D(2026, 2, 28)));
    }

    [Fact]
    public void Zero_with_no_history_records_nothing()
    {
        var rows = new List<EmployeeComponent>();
        var (changed, _) = ComponentHistory.Apply(rows, D(2026, 1, 1), 0m);
        Assert.False(changed);
        Assert.Empty(rows);
    }

    // =====================================================================================
    // Business scenarios: each save is its own row; a repeated amount never merges into a later row
    // =====================================================================================

    /// <summary>Builds a history by applying (date, amount) saves in order, checking the boundaries after each one.</summary>
    private static List<EmployeeComponent> History(params (DateTime Date, decimal Amount)[] saves)
    {
        var rows = new List<EmployeeComponent>();
        foreach (var (date, amount) in saves) Save(rows, date, amount);
        return rows;
    }

    private static (bool Changed, EmployeeComponent? Added) Save(List<EmployeeComponent> rows, DateTime date, decimal amount)
    {
        var result = ComponentHistory.Apply(rows, date, amount);
        AssertContinuous(rows);
        return result;
    }

    private static decimal? On(List<EmployeeComponent> rows, DateTime date) => ComponentHistory.InEffect(rows, date)?.Amount;

    /// <summary>
    /// Scenario 6, checked after every save: sorted by start, each row ends the day before the next starts,
    /// only the last row is open-ended, no row ends before it starts, and no two rows share a start date.
    /// </summary>
    private static void AssertContinuous(List<EmployeeComponent> rows)
    {
        var sorted = rows.OrderBy(r => r.EffectiveFrom).ToList();
        Assert.Equal(sorted.Count, sorted.Select(r => r.EffectiveFrom.Date).Distinct().Count());
        for (var i = 0; i < sorted.Count; i++)
        {
            var r = sorted[i];
            if (r.EffectiveTo != null) Assert.True(r.EffectiveTo.Value.Date >= r.EffectiveFrom.Date, "a row ends before it starts");
            if (i < sorted.Count - 1) Assert.Equal(sorted[i + 1].EffectiveFrom.Date.AddDays(-1), r.EffectiveTo?.Date);
            else Assert.Null(r.EffectiveTo);
        }
    }

    [Fact]
    public void S1_same_amount_on_an_earlier_date_adds_its_own_row_and_keeps_the_later_one()
    {
        var rows = History((D(2026, 12, 1), 38000m));

        var (changed, added) = Save(rows, D(2026, 10, 1), 38000m);

        Assert.True(changed);
        Assert.NotNull(added);
        Assert.Equal(2, rows.Count);
        Assert.Equal(D(2026, 11, 30), added!.EffectiveTo);                       // ends where the existing value starts
        Assert.Contains(rows, r => r.EffectiveFrom == D(2026, 12, 1) && r.EffectiveTo == null);
        Assert.Null(On(rows, D(2026, 9, 30)));
        Assert.Equal(38000m, On(rows, D(2026, 10, 31)));
        Assert.Equal(38000m, On(rows, D(2026, 11, 30)));
        Assert.Equal(38000m, On(rows, D(2027, 6, 30)));
    }

    [Fact]
    public void S2a_bringing_a_scheduled_raise_forward_keeps_the_scheduled_row()
    {
        var rows = History((D(2026, 1, 1), 20000m), (D(2026, 12, 1), 25000m));

        Save(rows, D(2026, 10, 1), 25000m);

        Assert.Equal(3, rows.Count);
        Assert.Contains(rows, r => r.EffectiveFrom == D(2026, 12, 1) && r.Amount == 25000m);   // the original decision is still recorded
        Assert.Equal(20000m, On(rows, D(2026, 9, 30)));
        Assert.Equal(25000m, On(rows, D(2026, 10, 1)));
        Assert.Equal(25000m, On(rows, D(2027, 1, 31)));
    }

    [Fact]
    public void S2b_undoing_an_earlier_change_never_removes_a_future_scheduled_raise()
    {
        var rows = History((D(2026, 1, 1), 20000m), (D(2026, 12, 1), 25000m));
        Save(rows, D(2026, 10, 1), 25000m);    // raise brought forward to October...

        Save(rows, D(2026, 10, 1), 20000m);    // ...then management reverses that: Oct-Nov stay at 20,000

        Assert.Equal(20000m, On(rows, D(2026, 10, 31)));
        Assert.Equal(20000m, On(rows, D(2026, 11, 30)));
        Assert.Equal(25000m, On(rows, D(2026, 12, 31)));   // the December raise survives
        Assert.Equal(25000m, On(rows, D(2027, 6, 30)));
    }

    [Fact]
    public void S2b_undo_also_works_when_the_scheduled_value_was_the_only_one()
    {
        var rows = History((D(2026, 12, 1), 38000m));
        Save(rows, D(2026, 10, 1), 38000m);

        Save(rows, D(2026, 10, 1), 0m);        // the early start was a mistake

        Assert.Equal(0m, On(rows, D(2026, 11, 30)));
        Assert.Equal(38000m, On(rows, D(2026, 12, 31)));
    }

    [Fact]
    public void S3_returning_to_an_earlier_amount_after_a_raise_is_a_new_decision()
    {
        var rows = History((D(2026, 1, 1), 20000m), (D(2026, 7, 1), 25000m));

        var (changed, added) = Save(rows, D(2026, 10, 1), 20000m);

        Assert.True(changed);
        Assert.NotNull(added);
        Assert.Equal(3, rows.Count);
        Assert.Equal(D(2026, 6, 30), rows.Single(r => r.EffectiveFrom == D(2026, 1, 1)).EffectiveTo);   // the old row is not reopened
        Assert.Equal(20000m, On(rows, D(2026, 6, 30)));
        Assert.Equal(25000m, On(rows, D(2026, 9, 30)));
        Assert.Equal(20000m, On(rows, D(2026, 10, 1)));
    }

    [Fact]
    public void S3b_saving_the_amount_already_in_effect_records_nothing()
    {
        var rows = History((D(2026, 1, 1), 20000m), (D(2026, 7, 1), 25000m));

        var (changed, _) = Save(rows, D(2026, 3, 1), 20000m);

        Assert.False(changed);
        Assert.Equal(2, rows.Count);
    }

    [Fact]
    public void S4a_several_scheduled_changes_same_amount_as_the_next_one()
    {
        var rows = History((D(2026, 1, 1), 20000m), (D(2026, 7, 1), 25000m), (D(2026, 12, 1), 30000m));

        Save(rows, D(2026, 9, 1), 30000m);

        Assert.Equal(4, rows.Count);
        Assert.Equal(25000m, On(rows, D(2026, 8, 31)));
        Assert.Equal(30000m, On(rows, D(2026, 9, 1)));
        Assert.Equal(30000m, On(rows, D(2026, 12, 1)));
        Assert.Contains(rows, r => r.EffectiveFrom == D(2026, 12, 1));
    }

    [Fact]
    public void S4b_several_scheduled_changes_later_values_are_kept_as_entered()
    {
        var rows = History((D(2026, 1, 1), 20000m), (D(2026, 7, 1), 25000m), (D(2026, 12, 1), 30000m));

        Save(rows, D(2026, 5, 1), 30000m);

        Assert.Equal(20000m, On(rows, D(2026, 4, 30)));
        Assert.Equal(30000m, On(rows, D(2026, 6, 30)));
        Assert.Equal(25000m, On(rows, D(2026, 7, 1)));    // the July decision is untouched
        Assert.Equal(30000m, On(rows, D(2026, 12, 1)));
    }

    [Fact]
    public void S5a_inserting_a_different_amount_between_two_values()
    {
        var rows = History((D(2026, 1, 1), 1000m), (D(2026, 10, 1), 3000m));

        Save(rows, D(2026, 5, 1), 2000m);

        Assert.Equal(1000m, On(rows, D(2026, 4, 30)));
        Assert.Equal(2000m, On(rows, D(2026, 5, 1)));
        Assert.Equal(2000m, On(rows, D(2026, 9, 30)));
        Assert.Equal(3000m, On(rows, D(2026, 10, 1)));
    }

    [Fact]
    public void S5b_inserting_the_same_amount_as_the_next_value_adds_a_row()
    {
        var rows = History((D(2026, 1, 1), 1000m), (D(2026, 10, 1), 3000m));

        var (_, added) = Save(rows, D(2026, 5, 1), 3000m);

        Assert.NotNull(added);
        Assert.Equal(3, rows.Count);
        Assert.Equal(1000m, On(rows, D(2026, 4, 30)));
        Assert.Equal(3000m, On(rows, D(2026, 5, 1)));
        Assert.Equal(3000m, On(rows, D(2026, 10, 1)));
    }

    [Fact]
    public void S7_zero_before_the_first_value_records_nothing()
    {
        var rows = History((D(2026, 12, 1), 38000m));

        var (changed, _) = Save(rows, D(2026, 10, 1), 0m);

        Assert.False(changed);
        Assert.Single(rows);
    }

    [Fact]
    public void S8_correcting_the_amount_on_its_own_start_date_updates_that_row_only()
    {
        var rows = History((D(2026, 1, 1), 1000m), (D(2026, 7, 1), 1500m));

        var (changed, added) = Save(rows, D(2026, 1, 1), 1200m);

        Assert.True(changed);
        Assert.Null(added);
        Assert.Equal(2, rows.Count);
        Assert.Equal(1200m, On(rows, D(2026, 6, 30)));
        Assert.Equal(1500m, On(rows, D(2026, 7, 1)));
    }

    [Fact]
    public void WouldChange_matches_what_Apply_does()
    {
        var rows = History((D(2026, 1, 1), 1000m), (D(2026, 7, 1), 1500m));
        Assert.False(ComponentHistory.WouldChange(rows, D(2026, 3, 1), 1000m));   // same as the value in effect
        Assert.False(ComponentHistory.WouldChange(rows, D(2026, 7, 1), 1500m));   // same as the row on that date
        Assert.True(ComponentHistory.WouldChange(rows, D(2026, 7, 1), 1600m));    // correction
        Assert.True(ComponentHistory.WouldChange(rows, D(2026, 3, 1), 1500m));    // new decision
        Assert.Equal(2, rows.Count);                                             // and it changed nothing
    }

    [Fact]
    public void Timing_and_next_value_relative_to_a_date()
    {
        var rows = History((D(2026, 1, 1), 1000m), (D(2026, 7, 1), 1500m), (D(2027, 1, 1), 2000m));
        var today = D(2026, 12, 2);

        Assert.Equal(ValueTiming.Past, ComponentHistory.TimingOf(rows.Single(r => r.Amount == 1000m), today));
        Assert.Equal(ValueTiming.Current, ComponentHistory.TimingOf(rows.Single(r => r.Amount == 1500m), today));
        Assert.Equal(ValueTiming.Scheduled, ComponentHistory.TimingOf(rows.Single(r => r.Amount == 2000m), today));
        Assert.Equal(2000m, ComponentHistory.NextAfter(rows, today)!.Amount);
        Assert.Null(ComponentHistory.NextAfter(rows, D(2027, 1, 1)));
    }
}
