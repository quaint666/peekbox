using System.Text.Json;
using System.Text.Json.Nodes;
using Peekbox.Web.Content;

namespace Peekbox.Tests;

// The text of the occasion pages (content/data/occasions.json): every key must be there, and a short lead must belong to a
// real occasion, or the app stops at start instead of showing an empty line.
public class OccasionsContentTests
{
    private static string Shipped => File.ReadAllText(OccasionsContent.FilePath);

    private static void Refused(string json, string mention)
    {
        var path = Path.Combine(Path.GetTempPath(), $"occasions-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, json);
        try
        {
            var error = Assert.ThrowsAny<Exception>(() => OccasionsContent.Load(path));
            Assert.Contains(mention, error.Message);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void The_shipped_file_loads_with_a_lead_for_every_occasion_but_Christmas()
    {
        var content = OccasionsContent.Load(OccasionsContent.FilePath);
        Assert.Equal(["20-11", "phu-nu", "tet", "trung-thu", "valentine"], content.Leads.Keys.Order());
        Assert.Equal("15 hộp có sẵn, giá gồm cả hộp và thuế. Bạn giữ nguyên hoặc đổi món tùy ý.", content.Lead("giang-sinh", 15));
        Assert.StartsWith("Hộp quà ngọt cho người thương. 15 hộp có sẵn", content.Lead("valentine", 15));
    }

    [Fact]
    public void A_missing_key_stops_the_load_instead_of_leaving_a_null()
    {
        var keys = JsonNode.Parse(Shipped)!.AsObject().Select(pair => pair.Key).Where(key => !key.StartsWith('_')).ToList();
        Assert.Contains("budget_title", keys);
        Assert.Contains("leads", keys);

        foreach (var key in keys)
        {
            var node = JsonNode.Parse(Shipped)!.AsObject();
            node.Remove(key);
            Refused(node.ToJsonString(), key);
        }
    }

    [Fact]
    public void A_lead_for_a_name_that_is_not_an_occasion_stops_the_load() =>
        Refused(Shipped.Replace("\"valentine\":", "\"easter\":"), "easter");
}
