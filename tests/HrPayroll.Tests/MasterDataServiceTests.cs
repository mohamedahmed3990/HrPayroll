using HrPayroll.BLL.Dtos;
using HrPayroll.BLL.Services.Interfaces;
using HrPayroll.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HrPayroll.Tests;

public class MasterDataServiceTests
{
    // =====================================================================================
    // Branches
    // =====================================================================================

    [Fact]
    public async Task Branch_create_trims_validates_and_rejects_duplicates()
    {
        using var w = new IdentityTestWorld();
        var svc = w.Get<IBranchService>();

        Assert.Contains("Err_Required", (await svc.CreateAsync(new BranchFormDto { NameAr = "   " })).Errors);
        var id = (await svc.CreateAsync(new BranchFormDto { NameAr = "  فرع المعادي ", NameEn = " ", IsActive = true })).Value;

        var saved = await w.Db.Branches.SingleAsync(b => b.Id == id);
        Assert.Equal("فرع المعادي", saved.NameAr);          // trimmed
        Assert.Null(saved.NameEn);                            // blank English name is stored as nothing
        Assert.Contains("Err_BranchNameExists", (await svc.CreateAsync(new BranchFormDto { NameAr = "فرع المعادي" })).Errors);
        Assert.Contains(await w.Db.AuditLogs.ToListAsync(), a => a.Action == "Create" && a.EntityName == "Branch");
    }

    [Fact]
    public async Task Branch_update_keeps_names_unique_and_can_deactivate()
    {
        using var w = new IdentityTestWorld();
        var svc = w.Get<IBranchService>();
        var a = (await svc.CreateAsync(new BranchFormDto { NameAr = "A" })).Value;
        var b = (await svc.CreateAsync(new BranchFormDto { NameAr = "B" })).Value;

        Assert.Contains("Err_BranchNameExists", (await svc.UpdateAsync(new BranchFormDto { Id = b, NameAr = "A" })).Errors);
        Assert.True((await svc.UpdateAsync(new BranchFormDto { Id = a, NameAr = "A", NameEn = "Alpha", IsActive = false })).Succeeded);   // same name for itself is fine
        Assert.False((await w.Db.Branches.SingleAsync(x => x.Id == a)).IsActive);
        Assert.Contains("Err_NotFound", (await svc.UpdateAsync(new BranchFormDto { Id = 999, NameAr = "Z" })).Errors);
        Assert.Contains("Err_NotFound", (await svc.UpdateAsync(new BranchFormDto { NameAr = "Z" })).Errors);
        Assert.Null(await svc.GetForEditAsync(999));
    }

    [Fact]
    public async Task Branch_with_employees_cannot_be_deleted_and_an_empty_one_frees_its_name()
    {
        using var w = new IdentityTestWorld();
        var svc = w.Get<IBranchService>();
        var used = (await svc.CreateAsync(new BranchFormDto { NameAr = "Used" })).Value;
        var empty = (await svc.CreateAsync(new BranchFormDto { NameAr = "Empty" })).Value;
        await w.EmployeeAsync("E1", branchId: used);

        Assert.Contains("Err_BranchHasEmployees", (await svc.DeleteAsync(used)).Errors);
        Assert.True((await svc.DeleteAsync(empty)).Succeeded);
        Assert.Contains("Err_NotFound", (await svc.DeleteAsync(empty)).Errors);
        Assert.True((await svc.CreateAsync(new BranchFormDto { NameAr = "Empty" })).Succeeded);   // the name can be reused

        var list = await svc.GetAllAsync();
        Assert.Equal(1, list.Single(b => b.NameAr == "Used").EmployeeCount);
        Assert.Equal(0, list.Single(b => b.NameAr == "Empty").EmployeeCount);
    }

    [Fact]
    public async Task Branch_options_hide_inactive_branches_except_the_one_being_edited()
    {
        using var w = new IdentityTestWorld();
        var svc = w.Get<IBranchService>();
        var on = await w.BranchAsync("On");
        var off = await w.BranchAsync("Off", active: false);

        Assert.Equal(new[] { on }, (await svc.GetOptionsAsync()).Select(o => o.Id).ToArray());
        Assert.Equal(new[] { on, off }.OrderBy(x => x), (await svc.GetOptionsAsync(off)).Select(o => o.Id).OrderBy(x => x));
    }

    // =====================================================================================
    // Employees
    // =====================================================================================

    private static EmployeeFormDto Emp(string code, int branchId, decimal insured = 1000) =>
        new() { Code = code, NameAr = "موظف", BranchId = branchId, HireDate = new DateTime(2022, 1, 1), InsuredSalary = insured };

    [Fact]
    public async Task Employee_account_number_is_saved_cleaned_validated_and_listed()
    {
        using var w = new IdentityTestWorld();
        var svc = w.Get<IEmployeeService>();
        var branch = await w.BranchAsync();

        var dto = Emp("ACC1", branch);
        dto.AccountNumber = "  EG38 0019   0005 0000 0000 2631 8000 2 ";
        var created = await svc.CreateAsync(dto);
        Assert.True(created.Succeeded, string.Join(",", created.Errors));
        var id = created.Value;

        Assert.Equal("EG38 0019 0005 0000 0000 2631 8000 2", (await w.Db.Employees.SingleAsync(e => e.Id == id)).AccountNumber);   // trimmed, spaces collapsed
        Assert.Equal("EG38 0019 0005 0000 0000 2631 8000 2", (await svc.GetPagedAsync(new EmployeeFilterDto { Search = "2631" })).Items.Single().AccountNumber);   // listed and searchable
        Assert.Equal("EG38 0019 0005 0000 0000 2631 8000 2", (await svc.GetForEditAsync(id))!.AccountNumber);

        // optional: blank is stored as nothing, and an existing employee can get one later
        var noAccount = Emp("ACC2", branch);
        noAccount.AccountNumber = "   ";
        var id2 = (await svc.CreateAsync(noAccount)).Value;
        Assert.Null((await w.Db.Employees.AsNoTracking().SingleAsync(e => e.Id == id2)).AccountNumber);

        var edit = (await svc.GetForEditAsync(id2))!;
        edit.AccountNumber = "123-456-789";
        Assert.True((await svc.UpdateAsync(edit)).Succeeded);
        Assert.Equal("123-456-789", (await w.Db.Employees.AsNoTracking().SingleAsync(e => e.Id == id2)).AccountNumber);

        // invalid characters or too long
        foreach (var bad in new[] { "123/456", "حساب 123", new string('1', 35), "- -" })
        {
            var x = Emp("BAD" + bad.Length, branch);
            x.AccountNumber = bad;
            Assert.Contains("Err_AccountNumberFormat", (await svc.CreateAsync(x)).Errors);
        }

        // unique: another employee cannot take the same account, even typed with other spaces, dashes or case
        foreach (var dup in new[] { "EG38 0019 0005 0000 0000 2631 8000 2", "eg380019000500000000263180002", "EG38-0019-0005-0000-0000-2631-8000-2" })
        {
            var x = Emp("DUP" + dup.Length, branch);
            x.AccountNumber = dup;
            Assert.Contains("Err_AccountNumberExists", (await svc.CreateAsync(x)).Errors);
        }
        var other = (await svc.GetForEditAsync(id2))!;
        other.AccountNumber = "EG380019000500000000263180002";
        Assert.Contains("Err_AccountNumberExists", (await svc.UpdateAsync(other)).Errors);

        // the employee who owns it can still save their own record unchanged
        Assert.True((await svc.UpdateAsync((await svc.GetForEditAsync(id))!)).Succeeded);
    }

    [Fact]
    public async Task Employee_create_generates_code_when_blank()
    {
        using var w = new IdentityTestWorld();
        var svc = w.Get<IEmployeeService>();
        var branch = await w.BranchAsync("B");

        var first = await svc.CreateAsync(Emp("", branch));
        Assert.True(first.Succeeded);
        Assert.Equal("0001", (await svc.GetForEditAsync(first.Value))!.Code);

        Assert.True((await svc.CreateAsync(Emp("0041", branch))).Succeeded);   // manual codes still allowed
        var next = await svc.CreateAsync(Emp("  ", branch));
        Assert.Equal("0042", (await svc.GetForEditAsync(next.Value))!.Code);
    }

    [Fact]
    public async Task Employee_create_validates_every_field()
    {
        using var w = new IdentityTestWorld();
        var svc = w.Get<IEmployeeService>();
        var branch = await w.BranchAsync("B");
        var inactive = await w.BranchAsync("Dead", active: false);

        Assert.True((await svc.CreateAsync(Emp("E-1", branch))).Succeeded);
        Assert.Contains("Err_CodeExists", (await svc.CreateAsync(Emp("E-1", branch))).Errors);
        foreach (var bad in new[] { "has space", "a/b", "waytoolongcode_waytoolongcode", "كود" })
            Assert.Contains("Err_CodeFormat", (await svc.CreateAsync(Emp(bad, branch))).Errors);

        Assert.Contains("Err_BranchInvalid", (await svc.CreateAsync(Emp("E-2", 99999))).Errors);
        Assert.Contains("Err_BranchInvalid", (await svc.CreateAsync(Emp("E-2", inactive))).Errors);     // new employees only join active branches
        Assert.Contains("Err_NegativeAmount", (await svc.CreateAsync(Emp("E-2", branch, insured: -1))).Errors);
        Assert.Contains("Err_Required", (await svc.CreateAsync(new EmployeeFormDto { Code = "E-2", NameAr = " ", BranchId = branch, HireDate = DateTime.Today })).Errors);

        var oldHire = Emp("E-2", branch); oldHire.HireDate = new DateTime(1949, 12, 31);
        var farFuture = Emp("E-2", branch); farFuture.HireDate = DateTime.Today.AddYears(2);
        Assert.Contains("Err_HireDate", (await svc.CreateAsync(oldHire)).Errors);
        Assert.Contains("Err_HireDate", (await svc.CreateAsync(farFuture)).Errors);
        var nextMonth = Emp("E-2", branch); nextMonth.HireDate = DateTime.Today.AddMonths(1);
        Assert.True((await svc.CreateAsync(nextMonth)).Succeeded);   // hired next month: allowed

        Assert.Equal(2, await w.Db.Employees.CountAsync());   // none of the rejected ones were saved
    }

    [Fact]
    public async Task Employee_update_cannot_change_the_code_and_may_keep_an_inactive_branch()
    {
        using var w = new IdentityTestWorld();
        var svc = w.Get<IEmployeeService>();
        var branch = await w.BranchAsync("B");
        var other = await w.BranchAsync("Other");
        var id = (await svc.CreateAsync(Emp("E-1", branch))).Value;

        var edit = (await svc.GetForEditAsync(id))!;
        edit.Code = "HACKED"; edit.NameAr = "اسم جديد"; edit.InsuredSalary = 2500.456m; edit.BranchId = other;
        Assert.True((await svc.UpdateAsync(edit)).Succeeded);
        var saved = await w.Db.Employees.SingleAsync(e => e.Id == id);
        Assert.Equal("E-1", saved.Code);
        Assert.Equal("اسم جديد", saved.NameAr);
        Assert.Equal(2500.46m, saved.InsuredSalary);          // rounded to 2 decimals
        Assert.Equal(other, saved.BranchId);

        // the branch is deactivated later: the employee can still be edited while staying in it
        (await w.Db.Branches.SingleAsync(b => b.Id == other)).IsActive = false;
        await w.Db.SaveChangesAsync();
        edit = (await svc.GetForEditAsync(id))!;
        edit.NameAr = "اسم ثالث";
        Assert.True((await svc.UpdateAsync(edit)).Succeeded);
        edit.BranchId = branch;                                // moving to a different ACTIVE branch is fine too
        Assert.True((await svc.UpdateAsync(edit)).Succeeded);
        Assert.Contains("Err_NotFound", (await svc.UpdateAsync(new EmployeeFormDto { Id = 999, NameAr = "x", BranchId = branch, HireDate = DateTime.Today })).Errors);
    }

    [Fact]
    public async Task Employee_list_pages_searches_and_filters()
    {
        using var w = new IdentityTestWorld();
        var svc = w.Get<IEmployeeService>();
        var north = await w.BranchAsync("North"); var south = await w.BranchAsync("South");
        for (var i = 1; i <= 25; i++) await w.EmployeeAsync($"N{i:00}", active: i != 25, branchId: i <= 20 ? north : south);

        var page2 = await svc.GetPagedAsync(new EmployeeFilterDto { Page = 2, PageSize = 10 });
        Assert.Equal(25, page2.TotalCount);
        Assert.Equal(3, page2.TotalPages);
        Assert.Equal("N11", page2.Items[0].Code);

        Assert.Single((await svc.GetPagedAsync(new EmployeeFilterDto { Search = "N07" })).Items);
        Assert.Equal(20, (await svc.GetPagedAsync(new EmployeeFilterDto { BranchId = north, PageSize = 50 })).TotalCount);
        Assert.Equal(24, (await svc.GetPagedAsync(new EmployeeFilterDto { IsActive = true, PageSize = 50 })).TotalCount);
        Assert.Equal(1, (await svc.GetPagedAsync(new EmployeeFilterDto { IsActive = false, PageSize = 50 })).TotalCount);
        var first = (await svc.GetPagedAsync(new EmployeeFilterDto { PageSize = 5 })).Items[0];
        Assert.False(first.HasLogin);
        Assert.NotEmpty(first.BranchName);
    }

    [Fact]
    public async Task Employee_with_payroll_history_cannot_be_deleted_and_deleting_frees_the_code_and_the_login_link()
    {
        using var w = new IdentityTestWorld();
        var svc = w.Get<IEmployeeService>();
        var withSlip = await w.EmployeeAsync("HAS-SLIP");
        var withInput = await w.EmployeeAsync("HAS-INPUT");
        var plain = await w.EmployeeAsync("PLAIN", userId: "login-1");
        var period = new PayrollPeriod { Year = 2026, Month = 11 };
        w.Db.PayrollPeriods.Add(period);
        await w.Db.SaveChangesAsync();
        w.Db.Payslips.Add(new Payslip { PeriodId = period.Id, EmployeeId = withSlip.Id, EmployeeCode = "HAS-SLIP", EmployeeNameAr = "x", BranchNameAr = "x" });
        var comp = new PayComponent { Code = "c1", NameAr = "c", NameEn = "c", Kind = HrPayroll.DAL.Enums.ComponentKind.Deduction, Source = HrPayroll.DAL.Enums.ComponentSource.Monthly };
        w.Db.PayComponents.Add(comp);
        await w.Db.SaveChangesAsync();
        w.Db.MonthlyInputs.Add(new MonthlyInput { PeriodId = period.Id, EmployeeId = withInput.Id, ComponentId = comp.Id, Amount = 5 });
        await w.Db.SaveChangesAsync();

        Assert.Contains("Err_EmployeeHasPayroll", (await svc.DeleteAsync(withSlip.Id)).Errors);
        Assert.Contains("Err_EmployeeHasPayroll", (await svc.DeleteAsync(withInput.Id)).Errors);
        Assert.Contains("Err_NotFound", (await svc.DeleteAsync(99999)).Errors);

        Assert.True((await svc.DeleteAsync(plain.Id)).Succeeded);
        Assert.Null(await svc.GetForEditAsync(plain.Id));
        var raw = await w.Db.Employees.IgnoreQueryFilters().SingleAsync(e => e.Id == plain.Id);
        Assert.True(raw.IsDeleted);
        Assert.Null(raw.UserId);                                                               // the login is free to be linked to someone else
        Assert.True((await svc.CreateAsync(Emp("PLAIN", await w.BranchAsync()))).Succeeded);   // and the code is reusable
    }

    [Fact]
    public async Task Fixed_pay_changes_are_rejected_for_unknown_components_and_negative_amounts()
    {
        using var w = new IdentityTestWorld();
        var svc = w.Get<IEmployeeService>();
        var e = await w.EmployeeAsync("E1");
        var monthly = new PayComponent { Code = "m1", NameAr = "m", NameEn = "m", Kind = HrPayroll.DAL.Enums.ComponentKind.Earning, Source = HrPayroll.DAL.Enums.ComponentSource.Monthly };
        var fixedComp = new PayComponent { Code = "f1", NameAr = "f", NameEn = "f", Kind = HrPayroll.DAL.Enums.ComponentKind.Earning, Source = HrPayroll.DAL.Enums.ComponentSource.Fixed };
        w.Db.PayComponents.AddRange(monthly, fixedComp);
        await w.Db.SaveChangesAsync();

        var date = new DateTime(2026, 1, 1);
        Assert.Contains("Err_ComponentInvalid", (await svc.SaveComponentsAsync(e.Id, date, new() { [monthly.Id] = 5 })).Errors);   // monthly: not editable here
        Assert.Contains("Err_ComponentInvalid", (await svc.SaveComponentsAsync(e.Id, date, new() { [99999] = 5 })).Errors);
        Assert.Contains("Err_NegativeAmount", (await svc.SaveComponentsAsync(e.Id, date, new() { [fixedComp.Id] = -1 })).Errors);
        Assert.Contains("Err_DateRequired", (await svc.SaveComponentsAsync(e.Id, default, new() { [fixedComp.Id] = 1 })).Errors);
        Assert.Contains("Err_NotFound", (await svc.SaveComponentsAsync(999, date, new() { [fixedComp.Id] = 1 })).Errors);
        Assert.Equal(0, await w.Db.EmployeeComponents.CountAsync());
        Assert.Empty((await svc.SaveComponentsAsync(e.Id, date, new() { [fixedComp.Id] = 0 })).Value!);   // zero with no history: nothing to record
    }
}
