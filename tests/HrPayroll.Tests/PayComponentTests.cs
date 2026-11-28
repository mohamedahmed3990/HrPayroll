using ClosedXML.Excel;
using HrPayroll.BLL.Dtos;
using HrPayroll.BLL.Services;
using HrPayroll.DAL.Data;
using HrPayroll.DAL.Entities;
using HrPayroll.DAL.Enums;
using HrPayroll.DAL.Repositories;
using HrPayroll.DAL.Seed;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HrPayroll.Tests;

public class PayComponentTests
{
    private static async Task<(AppDbContext Db, UnitOfWork Uow, PayComponentService Svc)> CreateAsync()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await DbSeeder.SeedBranchesAsync(db);
        await DbSeeder.SeedComponentsAsync(db);
        var uow = new UnitOfWork(db);
        return (db, uow, new PayComponentService(uow, new TestAudit()));
    }

    private static PayComponentFormDto Bonus(string code = "bonus", string ar = "مكافأة", string en = "Bonus",
        ComponentKind kind = ComponentKind.Earning, ComponentSource source = ComponentSource.Fixed) =>
        new() { Code = code, NameAr = ar, NameEn = en, Kind = kind, Source = source };

    private static async Task<List<string>> OrderAsync(AppDbContext db) =>
        (await db.PayComponents.OrderBy(c => c.DisplayOrder).Select(c => c.Code).ToListAsync());

    [Fact]
    public async Task New_earning_is_placed_after_the_last_earning_and_orders_are_renumbered()
    {
        var (db, _, svc) = await CreateAsync();
        var result = await svc.CreateAsync(Bonus());

        Assert.True(result.Succeeded);
        var order = await OrderAsync(db);
        Assert.Equal("phone_allowance", order[6]);   // last of the 7 seeded earnings
        Assert.Equal("bonus", order[7]);             // new one right after them
        Assert.Equal("buffet_ded", order[8]);        // deductions moved down
        Assert.Equal(Enumerable.Range(1, 22), await db.PayComponents.OrderBy(c => c.DisplayOrder).Select(c => c.DisplayOrder).ToListAsync());
    }

    [Fact]
    public async Task New_component_defaults_follow_its_kind()
    {
        var (db, _, svc) = await CreateAsync();
        await svc.CreateAsync(Bonus("canteen", "كانتين", "Canteen", ComponentKind.Deduction, ComponentSource.Monthly));
        var c = await db.PayComponents.SingleAsync(x => x.Code == "canteen");

        Assert.False(c.IncludedInGross);
        Assert.False(c.IsSystem);
        Assert.Equal(CalcType.None, c.CalcType);
        Assert.Equal(0m, c.Rate);
        Assert.Equal("family_ins", (await OrderAsync(db))[19]);   // deductions end with the seeded last one, then the new one
        Assert.Equal("canteen", (await OrderAsync(db))[20]);
    }

    [Theory]
    [InlineData("Bonus Code")]     // space
    [InlineData("1bonus")]         // starts with a digit
    [InlineData("b")]              // too short
    [InlineData("bónus")]          // non-ascii
    public async Task Invalid_codes_are_rejected(string code)
    {
        var (_, _, svc) = await CreateAsync();
        var result = await svc.CreateAsync(Bonus(code));
        Assert.Contains("Err_ComponentCodeFormat", result.Errors);
    }

    [Fact]
    public async Task Code_is_lowercased_and_must_be_unique()
    {
        var (db, _, svc) = await CreateAsync();
        Assert.True((await svc.CreateAsync(Bonus("Bonus"))).Succeeded);
        Assert.Equal("bonus", (await db.PayComponents.SingleAsync(c => c.NameEn == "Bonus")).Code);

        var dup = await svc.CreateAsync(Bonus("BONUS", "اسم اخر", "Other name"));
        Assert.Contains("Err_ComponentCodeExists", dup.Errors);
    }

    [Fact]
    public async Task Names_must_be_unique_even_with_arabic_spelling_variants()
    {
        var (_, _, svc) = await CreateAsync();
        // "الراتب الاساسى" exists; yeh instead of alef-maksura and a hamza variant must still collide
        var dup = await svc.CreateAsync(Bonus("basic2", "الراتب الأساسي", "Another"));
        Assert.Contains("Err_ComponentNameExists", dup.Errors);

        var dupEn = await svc.CreateAsync(Bonus("x_new", "اسم جديد", "  basic   SALARY "));
        Assert.Contains("Err_ComponentNameExists", dupEn.Errors);
    }

    [Fact]
    public async Task Calculated_component_needs_a_calculation_and_a_valid_rate()
    {
        var (db, _, svc) = await CreateAsync();

        var noCalc = Bonus("pension", "معاش", "Pension", ComponentKind.Deduction, ComponentSource.Calculated);
        noCalc.RatePercent = 5;
        Assert.Contains("Err_CalcRequired", (await svc.CreateAsync(noCalc)).Errors);

        var badRate = Bonus("pension", "معاش", "Pension", ComponentKind.Deduction, ComponentSource.Calculated);
        badRate.CalcType = CalcType.PercentOfInsuredSalary;
        badRate.RatePercent = 0;
        Assert.Contains("Err_RateInvalid", (await svc.CreateAsync(badRate)).Errors);
        badRate.RatePercent = 150;
        Assert.Contains("Err_RateInvalid", (await svc.CreateAsync(badRate)).Errors);

        badRate.RatePercent = 2.5m;
        Assert.True((await svc.CreateAsync(badRate)).Succeeded);
        Assert.Equal(0.025m, (await db.PayComponents.SingleAsync(c => c.Code == "pension")).Rate);
    }

    [Fact]
    public async Task Rate_is_ignored_for_non_calculated_components()
    {
        var (db, _, svc) = await CreateAsync();
        var dto = Bonus();
        dto.RatePercent = 50;
        dto.CalcType = CalcType.PercentOfInsuredSalary;
        await svc.CreateAsync(dto);
        var c = await db.PayComponents.SingleAsync(x => x.Code == "bonus");
        Assert.Equal(0m, c.Rate);
        Assert.Equal(CalcType.None, c.CalcType);
    }

    [Fact]
    public async Task Insurance_rate_can_be_changed_but_its_type_cannot()
    {
        var (db, _, svc) = await CreateAsync();
        var ins = await db.PayComponents.SingleAsync(c => c.Code == "social_ins_emp");
        var form = (await svc.GetForEditAsync(ins.Id))!;
        Assert.Equal(11m, form.RatePercent);
        Assert.True(form.TypeLocked);

        form.RatePercent = 12.5m;
        form.Kind = ComponentKind.Earning;            // tampering: ignored
        form.Source = ComponentSource.Monthly;        // tampering: ignored
        form.NameEn = "Social insurance (employee)";
        Assert.True((await svc.UpdateAsync(form)).Succeeded);

        var after = await db.PayComponents.SingleAsync(c => c.Code == "social_ins_emp");
        Assert.Equal(0.125m, after.Rate);
        Assert.Equal(ComponentKind.Deduction, after.Kind);
        Assert.Equal(ComponentSource.Calculated, after.Source);
        Assert.Equal("social_ins_emp", after.Code);   // the code never changes
    }

    [Fact]
    public async Task Unused_custom_component_can_change_type_but_not_once_it_has_data()
    {
        var (db, uow, svc) = await CreateAsync();
        var id = (await svc.CreateAsync(Bonus())).Value;

        var form = (await svc.GetForEditAsync(id))!;
        Assert.False(form.TypeLocked);
        form.Kind = ComponentKind.Deduction;
        form.Source = ComponentSource.Monthly;
        Assert.True((await svc.UpdateAsync(form)).Succeeded);
        var c = await db.PayComponents.SingleAsync(x => x.Id == id);
        Assert.Equal(ComponentKind.Deduction, c.Kind);
        Assert.False(c.IncludedInGross);
        var order = await OrderAsync(db);
        Assert.Equal("bonus", order[^2]);              // moved to the end of the deductions
        Assert.Equal("social_ins_company", order[^1]); // company contributions stay last

        // give it data, then try to change its kind again
        var emp = new Employee { Code = "1", NameAr = "a", BranchId = (await db.Branches.FirstAsync()).Id, HireDate = DateTime.Today };
        db.Employees.Add(emp);
        await db.SaveChangesAsync();
        db.EmployeeComponents.Add(new EmployeeComponent { EmployeeId = emp.Id, ComponentId = id, Amount = 5, EffectiveFrom = DateTime.Today });
        await db.SaveChangesAsync();

        form = (await svc.GetForEditAsync(id))!;
        Assert.True(form.TypeLocked);
        form.Kind = ComponentKind.Earning;
        await svc.UpdateAsync(form);
        Assert.Equal(ComponentKind.Deduction, (await db.PayComponents.SingleAsync(x => x.Id == id)).Kind);
    }

    [Fact]
    public async Task System_and_used_components_cannot_be_deleted_but_unused_custom_ones_can()
    {
        var (db, _, svc) = await CreateAsync();
        var basic = await db.PayComponents.SingleAsync(c => c.Code == "basic_salary");
        Assert.Contains("Err_SystemComponent", (await svc.DeleteAsync(basic.Id)).Errors);

        var id = (await svc.CreateAsync(Bonus())).Value;
        Assert.True((await svc.DeleteAsync(id)).Succeeded);
        Assert.Null(await svc.GetForEditAsync(id));

        // the code can be reused afterwards
        Assert.True((await svc.CreateAsync(Bonus())).Succeeded);

        var used = (await svc.CreateAsync(Bonus("spiff", "حافز", "Spiff"))).Value;
        var emp = new Employee { Code = "1", NameAr = "a", BranchId = (await db.Branches.FirstAsync()).Id, HireDate = DateTime.Today };
        db.Employees.Add(emp);
        await db.SaveChangesAsync();
        db.EmployeeComponents.Add(new EmployeeComponent { EmployeeId = emp.Id, ComponentId = used, Amount = 1, EffectiveFrom = DateTime.Today });
        await db.SaveChangesAsync();
        Assert.Contains("Err_ComponentInUse", (await svc.DeleteAsync(used)).Errors);
    }

    [Fact]
    public async Task Deactivating_hides_a_component_from_the_employee_editor_and_reactivating_restores_it()
    {
        var (db, uow, svc) = await CreateAsync();
        var employees = new EmployeeService(uow, new TestAudit());
        var branch = await db.Branches.FirstAsync();
        var empId = (await employees.CreateAsync(new EmployeeFormDto { Code = "E1", NameAr = "x", BranchId = branch.Id, HireDate = DateTime.Today })).Value;

        var fuel = await db.PayComponents.SingleAsync(c => c.Code == "fuel_allowance");
        Assert.Contains((await employees.GetDetailsAsync(empId))!.Components, c => c.Code == "fuel_allowance");

        await svc.SetActiveAsync(fuel.Id, false);
        Assert.DoesNotContain((await employees.GetDetailsAsync(empId))!.Components, c => c.Code == "fuel_allowance");

        await svc.SetActiveAsync(fuel.Id, true);
        Assert.Contains((await employees.GetDetailsAsync(empId))!.Components, c => c.Code == "fuel_allowance");
    }

    [Fact]
    public async Task A_new_fixed_component_appears_in_the_employee_editor_with_no_code_change()
    {
        var (db, uow, svc) = await CreateAsync();
        var employees = new EmployeeService(uow, new TestAudit());
        var branch = await db.Branches.FirstAsync();
        var empId = (await employees.CreateAsync(new EmployeeFormDto { Code = "E1", NameAr = "x", BranchId = branch.Id, HireDate = DateTime.Today })).Value;

        var compId = (await svc.CreateAsync(Bonus())).Value;
        var details = await employees.GetDetailsAsync(empId);
        Assert.Contains(details!.Components, c => c.Code == "bonus" && c.Kind == ComponentKind.Earning);

        // and a value can be saved for it
        var saved = await employees.SaveComponentsAsync(empId, new DateTime(2026, 11, 1), new Dictionary<int, decimal> { [compId] = 750m });
        Assert.Equal(1, saved.Value);
        Assert.Equal(750m, (await employees.GetDetailsAsync(empId, new DateTime(2026, 11, 30)))!.Components.Single(c => c.Code == "bonus").Amount);
    }

    [Fact]
    public async Task A_new_fixed_component_is_picked_up_by_the_excel_import_by_its_name()
    {
        var (db, uow, svc) = await CreateAsync();
        await svc.CreateAsync(Bonus("bonus", "بدل مكافأة", "Bonus allowance"));

        var ms = new MemoryStream();
        using (var wb = new XLWorkbook())
        {
            var ws = wb.AddWorksheet("s");
            var headers = new[] { "الكود", "اسم الموظف", "الفرع", "تاريخ التعيين", "الراتب التأميني", "بدل مكافأة" };
            for (var i = 0; i < headers.Length; i++) ws.Cell(1, i + 1).Value = headers[i];
            ws.Cell(2, 1).Value = "7"; ws.Cell(2, 2).Value = "x"; ws.Cell(2, 3).Value = "فرع الكوربة";
            ws.Cell(2, 4).Value = new DateTime(2020, 1, 1); ws.Cell(2, 5).Value = 100; ws.Cell(2, 6).Value = 300;
            wb.SaveAs(ms);
        }
        ms.Position = 0;

        var report = await new EmployeeImportService(uow, new TestAudit())
            .ImportAsync(ms, new ImportOptionsDto { EffectiveFrom = new DateTime(2026, 11, 1), DryRun = false });

        Assert.Empty(report.Messages.Where(m => m.Key == "Imp_UnknownColumn"));
        Assert.Equal(300m, (await db.EmployeeComponents.Include(e => e.Component).SingleAsync(e => e.Component.Code == "bonus")).Amount);
    }

    [Fact]
    public async Task Move_swaps_with_the_neighbour_of_the_same_kind_only()
    {
        var (db, _, svc) = await CreateAsync();
        var phone = await db.PayComponents.SingleAsync(c => c.Code == "phone_allowance");   // last earning
        var buffet = await db.PayComponents.SingleAsync(c => c.Code == "buffet_ded");       // first deduction

        await svc.MoveAsync(phone.Id, up: false);   // already the last earning: must NOT hop over the deductions
        var order = await OrderAsync(db);
        Assert.Equal("phone_allowance", order[6]);
        Assert.Equal("buffet_ded", order[7]);

        await svc.MoveAsync(buffet.Id, up: true);   // first deduction: nothing above it of its kind
        Assert.Equal("buffet_ded", (await OrderAsync(db))[7]);

        await svc.MoveAsync(phone.Id, up: true);
        order = await OrderAsync(db);
        Assert.Equal("phone_allowance", order[5]);
        Assert.Equal("travel_allowance", order[6]);
        Assert.Equal(Enumerable.Range(1, 21), await db.PayComponents.OrderBy(c => c.DisplayOrder).Select(c => c.DisplayOrder).ToListAsync());
    }

    [Fact]
    public async Task List_reports_usage_and_move_availability()
    {
        var (_, _, svc) = await CreateAsync();
        var list = await svc.GetAllAsync();

        Assert.Equal(21, list.Count);
        var first = list.First(c => c.Kind == ComponentKind.Earning);
        Assert.False(first.CanMoveUp);
        Assert.True(first.CanMoveDown);
        var lastDeduction = list.Last(c => c.Kind == ComponentKind.Deduction);
        Assert.True(lastDeduction.CanMoveUp);
        Assert.False(lastDeduction.CanMoveDown);
        Assert.All(list, c => Assert.False(c.CanDelete));   // all seeded ones are system components
        Assert.Equal(11m, list.Single(c => c.Code == "social_ins_emp").RatePercent);

        var company = list.Single(c => c.Code == "social_ins_company");
        Assert.Equal(ComponentKind.CompanyContribution, company.Kind);
        Assert.Equal(ComponentSource.Calculated, company.Source);
        Assert.Equal(18.75m, company.RatePercent);
        Assert.True(company.IsSystem);
    }

    [Fact]
    public async Task Company_contribution_must_be_calculated()
    {
        var (_, _, svc) = await CreateAsync();
        var result = await svc.CreateAsync(Bonus("company_medical", "حصة الشركة طبي", "Company medical share",
            ComponentKind.CompanyContribution, ComponentSource.Fixed));
        Assert.Contains("Err_CompanyContributionCalculated", result.Errors);
    }
}
