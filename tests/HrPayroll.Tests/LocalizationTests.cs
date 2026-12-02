using System.Text.RegularExpressions;
using System.Xml.Linq;
using HrPayroll.BLL.Payroll;
using HrPayroll.DAL.Constants;
using HrPayroll.DAL.Enums;
using Xunit;

namespace HrPayroll.Tests;

/// <summary>
/// Keeps the Arabic and English texts complete. A missing key shows up on screen as the raw key name, so this scans the
/// source for every key that is used and checks both resource files have it.
/// </summary>
public class LocalizationTests
{
    private static readonly string Root = FindRoot();
    private static readonly string Web = Path.Combine(Root, "src", "HrPayroll.Web");

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "HrPayroll.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("HrPayroll.sln not found above the test output folder");
    }

    private static HashSet<string> Keys(string file) =>
        XDocument.Load(Path.Combine(Web, "Resources", file)).Root!.Elements("data").Select(e => e.Attribute("name")!.Value).ToHashSet();

    private static readonly HashSet<string> English = Keys("SharedResource.resx");
    private static readonly HashSet<string> Arabic = Keys("SharedResource.ar.resx");

    private static IEnumerable<string> Source(string folder, params string[] patterns) =>
        patterns.SelectMany(p => Directory.EnumerateFiles(Path.Combine(Root, folder), p, SearchOption.AllDirectories))
                .Where(f => !f.Contains(Path.Combine("obj", "")) && !f.Contains(Path.Combine("bin", "")) && !f.Contains("Migrations"));

    private static IEnumerable<(string Key, string File)> Matches(string regex, IEnumerable<string> files) =>
        files.SelectMany(f => Regex.Matches(File.ReadAllText(f), regex).Select(m => (m.Groups[1].Value, Path.GetFileName(f))));

    private static void AssertAllPresent(IEnumerable<(string Key, string File)> used, string what)
    {
        var missing = used.Where(u => !English.Contains(u.Key) || !Arabic.Contains(u.Key))
                          .Select(u => $"{u.Key} (in {u.File})").Distinct().OrderBy(x => x).ToList();
        Assert.True(missing.Count == 0, $"{what} missing from the resource files:{Environment.NewLine}  " + string.Join(Environment.NewLine + "  ", missing));
    }

    [Fact]
    public void English_and_arabic_files_have_exactly_the_same_keys()
    {
        var onlyEnglish = English.Except(Arabic).OrderBy(x => x).ToList();
        var onlyArabic = Arabic.Except(English).OrderBy(x => x).ToList();
        Assert.True(onlyEnglish.Count == 0, "Missing in Arabic: " + string.Join(", ", onlyEnglish));
        Assert.True(onlyArabic.Count == 0, "Missing in English: " + string.Join(", ", onlyArabic));
    }

    [Fact]
    public void No_resource_has_an_empty_text()
    {
        foreach (var file in new[] { "SharedResource.resx", "SharedResource.ar.resx" })
        {
            var empty = XDocument.Load(Path.Combine(Web, "Resources", file)).Root!.Elements("data")
                .Where(e => string.IsNullOrWhiteSpace(e.Element("value")?.Value)).Select(e => e.Attribute("name")!.Value).ToList();
            Assert.True(empty.Count == 0, $"{file} has empty texts: " + string.Join(", ", empty));
        }
    }

    [Fact]
    public void Placeholders_match_between_the_two_languages()
    {
        var en = XDocument.Load(Path.Combine(Web, "Resources", "SharedResource.resx")).Root!.Elements("data")
            .ToDictionary(e => e.Attribute("name")!.Value, e => e.Element("value")!.Value);
        var ar = XDocument.Load(Path.Combine(Web, "Resources", "SharedResource.ar.resx")).Root!.Elements("data")
            .ToDictionary(e => e.Attribute("name")!.Value, e => e.Element("value")!.Value);

        string Placeholders(string s) => string.Join(",", Regex.Matches(s, @"\{\d+\}").Select(m => m.Value).Distinct().OrderBy(x => x));
        var mismatched = en.Keys.Where(k => ar.ContainsKey(k) && Placeholders(en[k]) != Placeholders(ar[k])).ToList();
        Assert.True(mismatched.Count == 0, "Different {0}-style placeholders in: " + string.Join(", ", mismatched));
    }

    [Fact]
    public void Every_literal_key_used_in_views_and_controllers_exists()
    {
        // T["Key"], T["Key", arg], _t["Key"] and Html localizer calls
        // (verbatim strings: a quote inside is written as "")
        var used = Matches(@"\b_?[Tt]\[""([^""\]]+)""[\],]", Source("src/HrPayroll.Web", "*.cshtml", "*.cs")).ToList();
        // guard against a scan that silently finds nothing (a wrong path or pattern would make this test pass for the wrong reason)
        Assert.True(used.Select(u => u.Key).Distinct().Count() > 200, $"only {used.Select(u => u.Key).Distinct().Count()} distinct keys were found");
        AssertAllPresent(used, "Keys used in views and controllers are");
    }

    [Fact]
    public void Texts_with_placeholders_are_never_printed_in_a_view_without_their_values()
    {
        // @T["Key"] in a view runs string.Format with no arguments: a text containing {0} then throws
        // "Index (zero based) must be greater than or equal to zero..." and the whole page fails.
        // Such texts must be printed as T["Key", value] or passed raw with T["Key"].Value.
        var values = XDocument.Load(Path.Combine(Web, "Resources", "SharedResource.resx")).Root!.Elements("data")
            .ToDictionary(e => e.Attribute("name")!.Value, e => e.Element("value")!.Value);
        var withPlaceholders = values.Where(kv => Regex.IsMatch(kv.Value, @"\{\d+\}")).Select(kv => kv.Key).ToHashSet();

        var bad = Matches(@"@T\[""([^""\]]+)""\](?!\.Value)", Source("src/HrPayroll.Web/Views", "*.cshtml"))
            .Where(u => withPlaceholders.Contains(u.Key)).Select(u => $"{u.Key} (in {u.File})").Distinct().ToList();
        Assert.True(bad.Count == 0, "Printed without their values: " + string.Join(", ", bad));
    }

    [Fact]
    public void Every_label_and_validation_message_in_view_models_exists()
    {
        var files = Source("src/HrPayroll.Web/ViewModels", "*.cs");
        AssertAllPresent(Matches(@"Display\(Name = ""([^""]+)""\)", files), "[Display] labels are");
        AssertAllPresent(Matches(@"ErrorMessage = ""([^""]+)""", files), "Validation messages are");
    }

    [Fact]
    public void Every_error_and_import_message_key_returned_by_the_services_exists()
    {
        // Services return resource keys ("Err_..." for errors, "Imp_..." for import reports) that the UI translates
        var files = Source("src/HrPayroll.BLL", "*.cs").Concat(Source("src/HrPayroll.Web", "*.cs"));
        AssertAllPresent(Matches("\"(Err_[A-Za-z]+)\"", files), "Error keys are");
        AssertAllPresent(Matches("\"(Imp_[A-Za-z]+)\"", files), "Import message keys are");
    }

    [Fact]
    public void Dynamic_key_families_are_complete()
    {
        var needed = new List<(string, string)>();
        needed.AddRange(Enumerable.Range(1, 12).Select(m => ($"Month.{m}", "month names")));
        needed.AddRange(AppRoles.All.Select(r => ($"Role.{r}", "roles")));
        needed.AddRange(Permissions.All.Select(p => ($"Perm.{p}", "permissions")));
        needed.AddRange(Enum.GetNames<PeriodStatus>().Select(s => ($"PStatus.{s}", "month statuses")));
        needed.AddRange(Enum.GetNames<ComponentKind>().Select(s => ($"Kind.{s}", "component kinds")));
        needed.AddRange(Enum.GetNames<ComponentSource>().Select(s => ($"Source.{s}", "component sources")));
        needed.AddRange(new[] { PayrollRules.WarnNegativeNet, PayrollRules.WarnNoMonthlyInputs, PayrollRules.WarnTaxMismatch }.Select(w => ($"Warn.{w}", "payroll warnings")));
        needed.Add(("Calc.PercentOfInsuredSalary", "calculation types"));
        needed.AddRange(Enum.GetNames<HrPayroll.BLL.Dtos.ValueTiming>().Select(s => ($"Timing.{s}", "pay value timings")));

        AssertAllPresent(needed, "Dynamic keys are");
    }

    [Fact]
    public void Every_identity_error_the_describer_can_return_has_a_text()
    {
        var used = Matches(@"Error\([^,]+,\s*""(Id\.[A-Za-z]+)""", Source("src/HrPayroll.Web/Security", "*.cs"));
        Assert.NotEmpty(used);
        AssertAllPresent(used, "Identity messages are");
    }

    [Fact]
    public void Views_do_not_contain_hardcoded_english_labels()
    {
        // Visible text between tags that is not a Razor expression and not a localization call. Short symbols and
        // technical words are allowed. This catches a forgotten T["..."] in a new view.
        var allowed = new HashSet<string> { "Code", "OK", "N/A", "PDF", "Excel", "xlsx" };
        var offenders = new List<string>();
        foreach (var file in Source("src/HrPayroll.Web/Views", "*.cshtml"))
        {
            var text = File.ReadAllText(file);
            text = Regex.Replace(text, @"@\*.*?\*@", "", RegexOptions.Singleline);              // razor comments
            text = Regex.Replace(text, @"<script.*?</script>|<style.*?</style>", "", RegexOptions.Singleline);
            foreach (Match m in Regex.Matches(text, @">\s*([A-Z][a-z]{3,}(?:\s+[A-Za-z]+){0,4})\s*<"))
            {
                var phrase = m.Groups[1].Value.Trim();
                if (allowed.Contains(phrase)) continue;
                offenders.Add($"{Path.GetFileName(file)}: \"{phrase}\"");
            }
        }
        Assert.True(offenders.Count == 0, "Hardcoded English text in views (use T[\"Key\"]):" + Environment.NewLine + "  " + string.Join(Environment.NewLine + "  ", offenders.Distinct()));
    }
}
