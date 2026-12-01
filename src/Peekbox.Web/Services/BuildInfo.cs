namespace Peekbox.Web.Services;

// Which build is running (wave 6): the commit and the time it was built, given to the image by CI (Dockerfile: Build__Sha and Build__Time)
// and written to the log once at start, so "what is on staging?" is answered from `docker logs` or `docker inspect`, with no guessing from
// the image tag. It is not on a page or in /healthz: the deploy's own check expects that body to be exactly "ok", and a visitor has no use
// for it. A local run or a build with no arguments says "unknown".
public static class BuildInfo
{
    public const string Unknown = "unknown";

    public static string Describe(IConfiguration configuration)
    {
        var sha = Clean(configuration["Build:Sha"]);
        var time = Clean(configuration["Build:Time"]);
        return $"Peekbox build {(sha.Length > 12 ? sha[..12] : sha)}, built {time}.";
    }

    // Text that arrives from the environment and goes into a log line: one short line, nothing else.
    private static string Clean(string? value)
    {
        var text = new string((value ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        return text.Length == 0 ? Unknown : text.Length > 64 ? text[..64] : text;
    }
}
