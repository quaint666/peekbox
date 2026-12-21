using Peekbox.Web.Content;

namespace Peekbox.Tests;

// content/data/pages.json: the labels of the About page and the blog.
public class PagesContentTests
{
    [Fact]
    public void The_file_in_the_app_loads() => Assert.NotEmpty(PagesContent.Load(PagesContent.FilePath).BlogLead);

    [Fact]
    public void A_missing_key_stops_the_app_with_the_file_name()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """{"contact_title":"x"}""");

            var error = Assert.Throws<InvalidOperationException>(() => PagesContent.Load(path));

            Assert.Contains(path, error.Message);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
