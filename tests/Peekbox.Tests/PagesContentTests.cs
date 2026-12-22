using Peekbox.Web.Content;

namespace Peekbox.Tests;

// content/data/pages.json: the labels of the About page, the blog, the legal page and the error pages.
public class PagesContentTests
{
    [Fact]
    public void The_file_in_the_app_loads()
    {
        var content = PagesContent.Load(PagesContent.FilePath);

        Assert.NotEmpty(content.BlogLead);
        Assert.NotEmpty(content.NotFoundTitle);
    }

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
