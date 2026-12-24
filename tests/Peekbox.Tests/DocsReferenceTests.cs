using System.Text.RegularExpressions;

namespace Peekbox.Tests;

// What the docs point at, and what points at the docs, is there: links and anchors (offline; web addresses are not
// opened), file paths in backticks, section and rule numbers, and names that were retired. Each check has a test that
// gives it a planted error, and fails if it found nothing to look at.
public class DocsReferenceTests
{
    // Named on purpose and not tracked: a script in another repository, and two folders that only a build makes. An entry
    // nothing names any more fails, so the list only shrinks.
    private static readonly string[] NotTracked = ["scripts/peekbox_restore_test.sh", "wwwroot/js/", "Seed/"];

    // Where a short path may start: "data/home.json" means content/data/home.json.
    private static readonly string[] PathRoots = ["", "src/Peekbox.Web/", "content/", "design/", "tests/Peekbox.Tests/"];

    // Names of things that are gone. Only the history files may still use them.
    private static readonly string[] Retired = ["peekbox-migrate"];

    private static readonly Regex Heading = new(@"^#{1,6} +(.*?)\s*$", RegexOptions.Multiline);

    // GitHub's anchor for a heading: lower case, punctuation dropped, spaces to hyphens, "-1" for the second of a name.
    private static HashSet<string> Anchors(string markdown)
    {
        var anchors = new HashSet<string>();
        foreach (Match heading in Heading.Matches(RepoFiles.WithoutFences(markdown)))
        {
            var text = Regex.Replace(heading.Groups[1].Value, @"\[([^\]]*)\]\([^)]*\)", "$1");
            var slug = Regex.Replace(text.ToLowerInvariant(), @"[^\p{L}\p{M}\p{N}_ -]", "").Replace(' ', '-');
            var unique = slug;
            for (var n = 1; !anchors.Add(unique); n++)
            {
                unique = $"{slug}-{n}";
            }
        }

        return anchors;
    }

    private static List<string> Links(string markdown) =>
        Regex.Matches(Regex.Replace(RepoFiles.WithoutFences(markdown), "`[^`\n]*`", "``"), @"\]\(<?([^)\s>]+)>?(?:\s+""[^""]*"")?\)")
            .Select(m => m.Groups[1].Value).Where(link => !Regex.IsMatch(link, "^[a-z][a-z0-9+.-]*:", RegexOptions.IgnoreCase)).ToList();

    private static string? BrokenLink(string file, string link, IReadOnlyCollection<string> files, Func<string, string> read)
    {
        var parts = link.Split('#', 2);
        var target = parts[0].Length == 0 ? file : Normalise(Path.GetDirectoryName(file) + "/" + Uri.UnescapeDataString(parts[0]));
        if (!Exists(target, files))
        {
            return $"{file}: {link} (no such file)";
        }

        return parts.Length == 2 && target.EndsWith(".md", StringComparison.Ordinal) && !Anchors(read(target)).Contains(parts[1])
            ? $"{file}: {link} (no such heading)"
            : null;
    }

    private static string Normalise(string path)
    {
        var parts = new List<string>();
        foreach (var part in path.Replace('\\', '/').Split('/'))
        {
            if (part == "..")
            {
                if (parts.Count > 0)
                {
                    parts.RemoveAt(parts.Count - 1);
                }
            }
            else if (part is not ("" or "."))
            {
                parts.Add(part);
            }
        }

        return string.Join('/', parts) + (path.EndsWith('/') ? "/" : "");
    }

    private static bool Exists(string path, IReadOnlyCollection<string> files) =>
        files.Contains(path) || files.Any(f => f.StartsWith(path.TrimEnd('/') + "/", StringComparison.Ordinal));

    // A backticked path with a folder in it, ending in a file extension or a slash.
    private static List<string> NamedPaths(string markdown) =>
        Regex.Matches(RepoFiles.WithoutFences(markdown), @"`([A-Za-z0-9_.-]+(?:/[A-Za-z0-9_.-]+)*/(?:[A-Za-z0-9_.-]*\.[a-z0-9]{1,8})?)`")
            .Select(m => m.Groups[1].Value).ToList();

    // A file is looked for from the usual roots. A folder may be named by its end alone ("states/" for
    // design/mockups/states/), as the docs do next to the folder they are talking about.
    private static bool PathExists(string file, string path, IReadOnlyCollection<string> files) =>
        PathRoots.Append(Path.GetDirectoryName(file) + "/").Any(root => Exists(Normalise(root + path), files))
        || (path.EndsWith('/') && files.Any(f => ("/" + f).Contains("/" + path, StringComparison.Ordinal)));

    // "docs/architecture.md, section 10", "section 7 and section 11", "frontend-plan.md rule 5", "decisions.md, 2026-11-30".
    private static readonly Regex Pointer = new(
        @"(?<!ansible-homelab/)(?<doc>(?:(?:docs|design|content)/[A-Za-z0-9_./-]+|\b(?:architecture|frontend-plan|decisions|design-notes))\.md)" +
        @"(?:\]\([^)]*\))?`?(?:,? +(?<kind>sections?|rule) +(?<n>\d+(?:\.\d+)?)(?: +and +(?:section +)?(?<m>\d+(?:\.\d+)?))?|,? +(?<date>\d{4}-\d{2}-\d{2}))?");

    private static IEnumerable<string> BrokenPointers(string file, string text, IReadOnlyCollection<string> files, Func<string, string> read)
    {
        foreach (Match pointer in Pointer.Matches(text))
        {
            var doc = pointer.Groups["doc"].Value;
            if (!doc.Contains('/'))
            {
                doc = (doc == "design-notes.md" ? "design/" : "docs/") + doc;
            }

            if (!files.Contains(doc))
            {
                yield return $"{file}: {doc} does not exist";
                continue;
            }

            var target = read(doc);
            foreach (var number in new[] { pointer.Groups["n"], pointer.Groups["m"] }.Where(g => g.Success).Select(g => Regex.Escape(g.Value)))
            {
                var rule = pointer.Groups["kind"].Value == "rule";
                if (!Regex.IsMatch(target, rule ? $@"^{number}\. " : $@"^#{{2,4}} {number}[. ]", RegexOptions.Multiline))
                {
                    yield return $"{file}: {doc} has no {(rule ? "rule" : "section")} {number.Replace("\\", "")}";
                }
            }

            var date = pointer.Groups["date"].Value;
            if (date.Length > 0 && doc == "docs/decisions.md" && !target.Contains($"\n- {date}", StringComparison.Ordinal))
            {
                yield return $"{file}: {doc} has no line dated {date}";
            }
        }
    }

    [Fact]
    public void Every_relative_link_and_anchor_resolves()
    {
        var links = RepoFiles.Markdown.SelectMany(file => Links(RepoFiles.Read(file)).Select(link => (file, link))).ToList();

        Assert.NotEmpty(links);
        Assert.Empty(links.Select(l => BrokenLink(l.file, l.link, [.. RepoFiles.All], RepoFiles.Read)).OfType<string>());
    }

    [Fact]
    public void A_broken_link_and_a_broken_anchor_are_found()
    {
        string[] files = ["docs/a.md"];
        Func<string, string> read = _ => "## 2. Setting up (once)\n## Same\n## Same\n";
        var links = Links("[ok](#2-setting-up-once) [ok](a.md#same-1) [web](https://example.com/x.md) [x](b.md) [y](a.md#gone) `[z](no.md)`");

        Assert.Equal(
            ["docs/a.md: b.md (no such file)", "docs/a.md: a.md#gone (no such heading)"],
            links.Select(link => BrokenLink("docs/a.md", link, files, read)).OfType<string>());
    }

    [Fact]
    public void Every_file_path_the_docs_name_exists()
    {
        var files = RepoFiles.All.ToHashSet();
        var named = RepoFiles.Markdown.Where(f => !f.StartsWith("content/", StringComparison.Ordinal))
            .SelectMany(file => NamedPaths(RepoFiles.Current(file)).Select(path => (file, path))).ToList();

        Assert.NotEmpty(named);
        Assert.Empty(named.Where(n => !NotTracked.Contains(n.path) && !PathExists(n.file, n.path, files)).Select(n => $"{n.file}: {n.path}"));
        Assert.All(NotTracked, known => Assert.Contains(named, n => n.path == known));
    }

    [Fact]
    public void A_path_that_is_not_there_is_found()
    {
        string[] files = ["content/data/home.json", "src/Peekbox.Web/Program.cs"];
        var paths = NamedPaths("`data/home.json` `src/Peekbox.Web/` `Program.cs` `/cart/add` `data/gone.json` `Services/` `Web/` `data/`");

        Assert.Equal(["data/gone.json", "Services/", "Web/"], paths.Where(path => !PathExists("docs/a.md", path, files)));
    }

    [Fact]
    public void Every_pointer_into_the_docs_resolves()
    {
        // This file holds planted pointers, so it is not read.
        var texts = RepoFiles.All
            .Where(f => Regex.IsMatch(f, @"(\.(cs|cshtml|ts|mts|mjs|css|yml|json|sh|md)|Dockerfile|ignore)$") && !f.StartsWith("content/", StringComparison.Ordinal)
                && !f.EndsWith("package-lock.json", StringComparison.Ordinal) && f != "tests/Peekbox.Tests/DocsReferenceTests.cs")
            .Select(file => (file, text: RepoFiles.Current(file))).Where(t => Pointer.IsMatch(t.text)).ToList();

        Assert.NotEmpty(texts);
        Assert.Empty(texts.SelectMany(t => BrokenPointers(t.file, t.text, [.. RepoFiles.All], RepoFiles.Read)));
    }

    [Fact]
    public void A_pointer_to_a_missing_doc_section_rule_or_day_is_found()
    {
        string[] files = ["docs/architecture.md", "docs/frontend-plan.md", "docs/decisions.md"];
        Func<string, string> read = _ => "## 7. Forms\n1. **One rule.**\n- 2026-11-30: a decision\n";
        var text = "docs/architecture.md, section 7 and section 99; docs/gone.md; frontend-plan.md rule 1; frontend-plan.md rule 8; "
            + "(docs/decisions.md, 2026-11-30) (decisions.md 2020-01-01)";

        Assert.Equal(
            [
                "x.cs: docs/architecture.md has no section 99",
                "x.cs: docs/gone.md does not exist",
                "x.cs: docs/frontend-plan.md has no rule 8",
                "x.cs: docs/decisions.md has no line dated 2020-01-01",
            ],
            BrokenPointers("x.cs", text, files, read));
    }

    private static IEnumerable<string> RetiredNames(string file, string text) =>
        Retired.Where(name => text.Contains(name, StringComparison.OrdinalIgnoreCase)).Select(name => $"{file}: {name}");

    [Fact]
    public void Retired_names_are_only_in_the_history_files()
    {
        // This file holds the list itself.
        var files = RepoFiles.All.Where(f => f != "tests/Peekbox.Tests/DocsReferenceTests.cs").ToList();

        Assert.NotEmpty(files);
        Assert.Empty(files.SelectMany(file => RetiredNames(file, RepoFiles.Current(file))));
        Assert.All(Retired, name => Assert.Contains(name, RepoFiles.Read("docs/decisions.md")));
        Assert.Equal(["a.md: " + Retired[0]], RetiredNames("a.md", $"run {Retired[0]} first"));
    }
}
