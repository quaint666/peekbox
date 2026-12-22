using System.Text.Json.Nodes;
using Peekbox.Web.Content;

namespace Peekbox.Tests;

// The text of the cart page (content/data/cart.json): every key must be there, or the app stops at start instead of showing
// an empty line.
public class CartContentTests
{
    [Fact]
    public void A_missing_key_stops_the_load_instead_of_leaving_a_null()
    {
        var shipped = File.ReadAllText(CartContent.FilePath);
        var keys = JsonNode.Parse(shipped)!.AsObject().Select(pair => pair.Key).Where(key => !key.StartsWith('_')).ToList();
        Assert.Contains("checkout", keys);
        var path = Path.Combine(Path.GetTempPath(), $"cart-{Guid.NewGuid():N}.json");
        try
        {
            foreach (var key in keys)
            {
                var node = JsonNode.Parse(shipped)!.AsObject();
                node.Remove(key);
                File.WriteAllText(path, node.ToJsonString());
                var error = Assert.Throws<InvalidOperationException>(() => CartContent.Load(path));
                Assert.Contains(key, error.Message);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }
}
