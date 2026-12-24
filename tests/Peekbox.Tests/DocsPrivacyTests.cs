using System.Text.RegularExpressions;

namespace Peekbox.Tests;

// The repository is public: no private IP address, real email address or home folder in any tracked text file. This
// finds them; it does not prevent the leak, since a pushed branch is public already. Host names are not looked for.
public class DocsPrivacyTests
{
    // Invented addresses the tests and mockups use on real top-level domains. Do not add to this list.
    private static readonly string[] InventedDomains = ["a.vn", "b.vn", "c.vn", "x.vn", "y.vn", "cuahang.vn", "ten-mien.vn", "shop.example.vn", "peekbox.vn"];

    // Already public and waiting for the owner: two sender addresses in the decision log. Counted, not named, so that they
    // are not written out again. A third fails, and so does one fewer: lower the number then.
    private static readonly (string File, int Count) KnownGap = ("docs/decisions.md", 2);

    private static readonly Regex Ip = new(@"(?<![\d.])(?:10(?:\.\d{1,3}){3}|192\.168(?:\.\d{1,3}){2}|172\.(?:1[6-9]|2\d|3[01])(?:\.\d{1,3}){2}|100\.(?:6[4-9]|[7-9]\d|1[01]\d|12[0-7])(?:\.\d{1,3}){2})(?![\d.]*\d)");

    // Lower case top-level domain: "title-@post.Slug" in a view is not an address.
    private static readonly Regex Email = new(@"[A-Za-z0-9._%+-]+@(?<domain>(?:[A-Za-z0-9-]+\.)+[a-z]{2,})(?![A-Za-z0-9])");

    private static readonly Regex Home = new(@"(?:/home|/Users)/[a-z_][A-Za-z0-9_.-]*");

    private static bool Invented(string domain) =>
        Regex.IsMatch(domain, @"(^|\.)(example\.(com|org|net)|example|test|invalid)$|^internal\.local$") || InventedDomains.Contains(domain);

    private static IEnumerable<(string File, string Found)> Findings(string file, string text) =>
        Ip.Matches(text).Concat(Home.Matches(text)).Select(m => (file, m.Value))
            .Concat(Email.Matches(text).Where(m => !Invented(m.Groups["domain"].Value)).Select(m => (file, m.Value)));

    [Fact]
    public void No_tracked_text_has_a_private_address_an_email_or_a_home_folder()
    {
        var texts = RepoFiles.All.Where(f => !f.EndsWith("package-lock.json", StringComparison.Ordinal))
            .Select(file => (file, text: RepoFiles.Read(file))).Where(t => !t.text.Contains('\0')).ToList();
        var found = texts.SelectMany(t => Findings(t.file, t.text)).ToList();

        Assert.NotEmpty(texts);
        Assert.Empty(found.Where(f => f.File != KnownGap.File).Select(f => $"{f.File}: {f.Found}"));
        Assert.Equal(KnownGap.Count, found.Count(f => f.File == KnownGap.File));
    }

    [Fact]
    public void A_private_address_an_email_and_a_home_folder_are_found()
    {
        // Put together here, so that this file does not hold what it looks for.
        string[] bad = ["10." + "1.2.3", "192." + "168.0.9", "100." + "101.1.1", "someone@" + "mail.invented-shop.vn", "/home/" + "someone"];
        var fine = "127.0.0.1 1.1.1.1 a@example.com ten@shop.example title-@post.Slug /home";

        Assert.Equal(bad.Order(), Findings("a.md", string.Join(' ', bad) + " " + fine).Select(f => f.Found).Order());
    }
}
