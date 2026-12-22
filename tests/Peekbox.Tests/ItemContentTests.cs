using System.Text.Json.Nodes;
using Peekbox.Web.Content;

namespace Peekbox.Tests;

// The text of the item page (content/data/item.json): every key must be there, or the app stops at start instead of
// showing an empty heading.
public class ItemContentTests
{
    private static string Shipped => File.ReadAllText(ItemContent.FilePath);

    private static void Refused(string json, string mention)
    {
        var path = Path.Combine(Path.GetTempPath(), $"item-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, json);
        try
        {
            var error = Assert.ThrowsAny<Exception>(() => ItemContent.Load(path));
            Assert.Contains(path, error.Message);
            Assert.Contains(mention, error.Message);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void The_shipped_file_loads_and_has_no_empty_text()
    {
        var content = ItemContent.Load(ItemContent.FilePath);

        Assert.Equal("Đặt ngân sách và ngày giao", content.BuyStart);
        Assert.Equal("Hộp của bạn còn {0}, giao {1}.", content.BuyBox);
        foreach (var property in typeof(ItemContent).GetProperties().Where(p => p.PropertyType == typeof(string) && p.Name != nameof(ItemContent.FilePath)))
        {
            Assert.False(string.IsNullOrWhiteSpace((string?)property.GetValue(content)), property.Name);
        }
    }

    [Fact]
    public void A_missing_key_stops_the_load_instead_of_leaving_a_null()
    {
        var keys = JsonNode.Parse(Shipped)!.AsObject().Select(pair => pair.Key).Where(key => !key.StartsWith('_')).ToList();
        Assert.Contains("buy_start", keys);
        Assert.Contains("delivery_returns_link", keys);

        foreach (var key in keys)
        {
            var node = JsonNode.Parse(Shipped)!.AsObject();
            node.Remove(key);
            Refused(node.ToJsonString(), key);
        }
    }

    [Fact]
    public void An_empty_file_stops_the_load()
    {
        var path = Path.Combine(Path.GetTempPath(), $"item-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, "null");
        try
        {
            Assert.Contains(path, Assert.ThrowsAny<Exception>(() => ItemContent.Load(path)).Message);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
