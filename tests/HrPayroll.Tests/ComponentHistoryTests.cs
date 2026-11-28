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
}
