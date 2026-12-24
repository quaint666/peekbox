using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Peekbox.Tests;

// The files git tracks, for the checks that read the repository itself. Paths are relative, with forward slashes.
public static class RepoFiles
{
    public static IReadOnlyList<string> All { get; } = List();

    public static IEnumerable<string> Markdown => All.Where(f => f.EndsWith(".md", StringComparison.Ordinal));

    public static string Read(string file) => File.ReadAllText(Path.Combine(RepoRoot.Path, file));

    // A file as it says how things are NOW: decisions.md is a log, and the review runs in repo-review.md are records of
    // their day. Both may name what is gone.
    public static string Current(string file) => file switch
    {
        "docs/decisions.md" => "",
        "docs/repo-review.md" => Read(file).Split("\n## Found", 2)[0],
        _ => Read(file),
    };

    public static string WithoutFences(string markdown) => Regex.Replace(markdown, @"^\s*```.*?^\s*```", "", RegexOptions.Multiline | RegexOptions.Singleline);

    private static List<string> List()
    {
        var start = new ProcessStartInfo("git", ["ls-files", "-z"]) { WorkingDirectory = RepoRoot.Path, RedirectStandardOutput = true };
        using var git = Process.Start(start) ?? throw new InvalidOperationException("git did not start.");
        var output = git.StandardOutput.ReadToEnd();
        git.WaitForExit();
        var files = output.Split('\0', StringSplitOptions.RemoveEmptyEntries).ToList();
        return git.ExitCode == 0 && files.Count > 0 ? files : throw new InvalidOperationException("git ls-files listed nothing.");
    }
}
