using System.Text.Json;
using System.Text.RegularExpressions;

namespace Peekbox.Tests;

// Lists and numbers the docs copy from the code. Where a doc needs the value, it is compared with the source here;
// elsewhere the doc should point at the source instead of copying it. (The request map is in RequestMapTests.)
public class DocsFactsTests
{
    private static readonly Dictionary<string, string> LimitWords = new()
    {
        ["OrdersPer15Minutes"] = "orders",
        ["TrackPer15Minutes"] = "order lookups",
        ["NewHampersPer15Minutes"] = "new hampers",
        ["CouponTriesPer15Minutes"] = "discount-code tries",
        ["AdminLoginFailuresPer15Minutes"] = "failed admin sign-ins",
    };

    // A version named on purpose that is not the build's: a fact about that release.
    private const string AboutAnOldRelease = "PostgreSQL 18 marks `md5` as deprecated";

    private static string Only(string text, string pattern, string where)
    {
        var values = Regex.Matches(text, pattern, RegexOptions.Multiline).Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.True(values.Count == 1, $"{where}: expected one value for {pattern}, found {values.Count}");
        return values[0];
    }

    [Fact]
    public void The_rate_limits_in_the_docs_are_the_ones_in_appsettings()
    {
        using var settings = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.WebProject, "appsettings.json")),
            new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var limits = settings.RootElement.GetProperty("RateLimits").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32().ToString());
        var contract = Only(RepoFiles.Read("docs/api-contract.md"), @"^- \*\*Rate limits:\*\*(.*?)per 15 minutes", "docs/api-contract.md");

        Assert.Equal(LimitWords.Keys.Order(), limits.Keys.Order());
        Assert.All(limits, limit => Assert.Matches($@"\b{limit.Value} {LimitWords[limit.Key]}\b", contract));
        Assert.Equal(limits["AdminLoginFailuresPer15Minutes"],
            Only(RepoFiles.Read("docs/architecture.md"), @"wrong sign-ins one address may make per 15 minutes \((\d+) in", "docs/architecture.md"));
    }

    [Fact]
    public void The_controllers_in_the_architecture_are_the_ones_in_the_code()
    {
        var line = Only(RepoFiles.Read("docs/architecture.md"), @"^ +Controllers/ +one per area: (.*)$", "docs/architecture.md");
        var named = Regex.Matches(line.Split("Admin/")[0], @"(?<![(\w'])[A-Z][a-z]+(?![\w'])(?![^(]*\))").Select(m => m.Value);
        var controllers = Directory.GetFiles(Path.Combine(RepoRoot.WebProject, "Controllers"), "*Controller.cs")
            .Select(f => Path.GetFileName(f).Replace("Controller.cs", "")).ToList();

        Assert.NotEmpty(controllers);
        Assert.Equal(controllers.Order(), named.Order());
    }

    // The version notes of a dated check ("Checked on ..." in the architecture, section 11) say what was used that day.
    [Fact]
    public void The_versions_in_the_docs_are_the_ones_the_build_uses()
    {
        var postgres = Only(RepoFiles.Read(".github/pins/Dockerfile"), @"^FROM postgres:(\d+)", "pins");
        var dotnet = Only(RepoFiles.Read("Dockerfile"), @"dotnet/(?:sdk|aspnet):(\d+)\.", "Dockerfile");
        // CI reads its Node version from the Dockerfile (tools/pin.sh).
        var nodeCi = Only(RepoFiles.Read("Dockerfile"), @"^FROM node:(\d+)\.", "Dockerfile");
        var nodeFloor = Regex.Matches(RepoFiles.Read("src/Peekbox.Web/package-lock.json"), @"""node"": ""\^(22\.\d+\.\d+)")
            .Select(m => Version.Parse(m.Groups[1].Value)).Max()!.ToString();

        var docs = new[] { "README.md", "CLAUDE.md", "docs/frontend-plan.md", "docs/architecture.md" }.ToDictionary(
            f => f,
            f => Regex.Replace(Regex.Replace(RepoFiles.Read(f), @"^## 11\..*?(?=^## 12\.)", "", RegexOptions.Multiline | RegexOptions.Singleline), @"^Checked .*$", "", RegexOptions.Multiline));
        var wrong = new List<string>();
        var seen = new HashSet<string>();
        Assert.Contains(AboutAnOldRelease, docs["docs/frontend-plan.md"]);
        foreach (var (file, whole) in docs)
        {
            var text = whole.Replace(AboutAnOldRelease, "");
            foreach (var (name, pattern, expected) in new[]
            {
                ("PostgreSQL", @"(?:PostgreSQL (?:\(?version )?|postgres:)(\d+)", postgres),
                (".NET", @"\.NET (\d+)", dotnet),
                ("Node", @"Node (\d+\.\d+\.\d+) or newer", nodeFloor),
                ("Node in CI", @"GitHub uses (\d+)", nodeCi),
            })
            {
                foreach (Match m in Regex.Matches(text, pattern))
                {
                    seen.Add(name);
                    if (m.Groups[1].Value != expected)
                    {
                        wrong.Add($"{file}: {name} {m.Groups[1].Value}, the build uses {expected}");
                    }
                }
            }
        }

        Assert.Equal(4, seen.Count);
        Assert.Empty(wrong);
    }
}
