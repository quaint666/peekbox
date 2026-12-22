using Peekbox.Web.Content;

namespace Peekbox.Tests;

// content/data/orders.json: the text of the order, payment-failed and track pages.
public class OrdersContentTests
{
    [Fact]
    public void The_file_in_the_app_loads() => Assert.NotEmpty(OrdersContent.Load(OrdersContent.FilePath).ThanksTitle);

    [Fact]
    public void A_missing_key_stops_the_app_with_the_file_name()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """{"title":"x"}""");

            var error = Assert.Throws<InvalidOperationException>(() => OrdersContent.Load(path));

            Assert.Contains(path, error.Message);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
