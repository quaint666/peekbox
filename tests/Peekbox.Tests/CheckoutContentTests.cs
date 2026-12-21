using System.Text.Json.Nodes;
using Peekbox.Web.Content;
using Peekbox.Web.Services;

namespace Peekbox.Tests;

// The text of the checkout page (content/data/checkout.json), and the three fees its line under the ward menu names.
public class CheckoutContentTests
{
    [Fact]
    public void A_missing_key_stops_the_load_instead_of_leaving_a_null()
    {
        var shipped = File.ReadAllText(CheckoutContent.FilePath);
        var keys = JsonNode.Parse(shipped)!.AsObject().Select(pair => pair.Key).Where(key => !key.StartsWith('_')).ToList();
        Assert.Contains("submit_cod", keys);
        var path = Path.Combine(Path.GetTempPath(), $"checkout-{Guid.NewGuid():N}.json");
        try
        {
            foreach (var key in keys)
            {
                var node = JsonNode.Parse(shipped)!.AsObject();
                node.Remove(key);
                File.WriteAllText(path, node.ToJsonString());
                var error = Assert.Throws<InvalidOperationException>(() => CheckoutContent.Load(path));
                Assert.Contains(key, error.Message);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void The_fees_are_listed_from_the_nearest_ring_to_the_farthest() => Assert.Equal([25_000L, 35_000, 45_000], DeliveryFees.All);
}
