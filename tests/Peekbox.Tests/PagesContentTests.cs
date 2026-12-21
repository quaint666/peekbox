using Peekbox.Web.Content;

namespace Peekbox.Tests;

// content/data/pages.json: the labels of the legal page's frame and the error pages.
public class PagesContentTests
{
    [Fact]
    public void The_file_in_the_app_loads() => Assert.NotEmpty(PagesContent.Load(PagesContent.FilePath).NotFoundTitle);

    [Fact]
    public void A_missing_key_stops_the_app_with_the_file_name()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """{"legal_title":"x"}""");

            var error = Assert.Throws<InvalidOperationException>(() => PagesContent.Load(path));

            Assert.Contains(path, error.Message);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
