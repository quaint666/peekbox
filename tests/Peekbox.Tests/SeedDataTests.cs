using System.Text.Json;
using System.Text.Json.Nodes;
using Peekbox.Web.Data;

namespace Peekbox.Tests;

// products.json is read when the database is seeded. A key the code reads that is missing from it must
// stop the load, not turn into a null name or a price of 0. The keys come from the records themselves, so
// a field added to a record later is covered without editing this test. (Keys the records do not read,
// such as the English ones, may be missing.)
public class SeedDataTests
{
    private static JsonObject Original() => JsonNode.Parse(File.ReadAllText(SeedData.FilePath))!.AsObject();

    // The JSON key of each constructor parameter of a record (the file uses snake_case).
    private static List<string> KeysRead(Type record) =>
        record.GetConstructors().Single().GetParameters()
            .Select(p => JsonNamingPolicy.SnakeCaseLower.ConvertName(p.Name!)).ToList();

    [Fact]
    public void A_missing_top_level_key_stops_the_load()
    {
        var keys = KeysRead(typeof(SeedFile));
        Assert.NotEmpty(keys);

        foreach (var key in keys)
        {
            var node = Original();
            Assert.True(node.Remove(key), $"{key} is not in the file");
            Assert.Throws<JsonException>(() => SeedData.Parse(node.ToJsonString()));
        }
    }

    [Theory]
    [InlineData("categories", typeof(SeedCategory))]
    [InlineData("products", typeof(SeedProduct))]
    public void A_missing_key_inside_the_first_item_stops_the_load(string list, Type record)
    {
        var keys = KeysRead(record);
        Assert.NotEmpty(keys);

        foreach (var key in keys)
        {
            var node = Original();
            Assert.True(node[list]!.AsArray()[0]!.AsObject().Remove(key), $"{list}[0].{key} is not in the file");
            Assert.Throws<JsonException>(() => SeedData.Parse(node.ToJsonString()));
        }
    }

    // The brands are invented names, one product family each: no placeholder is left, and a brand
    // that holds a single item (a typo that split one brand in two) is caught.
    [Fact]
    public void Every_item_has_a_real_brand_name_and_no_brand_stands_alone()
    {
        var products = Original()["products"]!.AsArray().Select(p => p!.AsObject()).ToList();

        foreach (var p in products)
        {
            var brand = (string)p["brand"]!;
            Assert.False(string.IsNullOrWhiteSpace(brand), $"{p["slug"]} has no brand");
            Assert.DoesNotMatch(@"^(Thương hiệu|Brand) [A-Z]$", brand);
            Assert.Equal(brand, (string)p["brand_en"]!);
        }

        foreach (var group in products.GroupBy(p => (string)p["brand"]!))
            Assert.True(group.Count() >= 2, $"{group.Key} has one item only");
    }

    // The same for packaging.json: a missing key stops the load instead of becoming a free, nameless packaging.
    [Fact]
    public void A_missing_key_inside_the_first_packaging_stops_the_load()
    {
        var keys = KeysRead(typeof(SeedPackaging));
        Assert.NotEmpty(keys);

        foreach (var key in keys)
        {
            var node = JsonNode.Parse(File.ReadAllText(SeedData.PackagingFilePath))!.AsObject();
            Assert.True(node["packaging"]!.AsArray()[0]!.AsObject().Remove(key), $"packaging[0].{key} is not in the file");
            Assert.Throws<JsonException>(() => SeedData.ParsePackaging(node.ToJsonString()));
        }
    }

    // The same for wards.json: a ward without a ring would get no fee at checkout.
    [Fact]
    public void A_missing_key_inside_the_first_ward_stops_the_load()
    {
        var keys = KeysRead(typeof(SeedWard));
        Assert.NotEmpty(keys);

        foreach (var key in keys)
        {
            var node = JsonNode.Parse(File.ReadAllText(SeedData.WardsFilePath))!.AsObject();
            Assert.True(node["wards"]!.AsArray()[0]!.AsObject().Remove(key), $"wards[0].{key} is not in the file");
            Assert.Throws<JsonException>(() => SeedData.ParseWards(node.ToJsonString()));
        }
    }

    // The same for hampers.json: a hamper without a budget or a packaging would show a wrong total.
    [Theory]
    [InlineData("occasions", typeof(SeedOccasion))]
    [InlineData("hampers", typeof(SeedReadyHamper))]
    public void A_missing_key_inside_the_first_occasion_or_hamper_stops_the_load(string list, Type record)
    {
        var keys = KeysRead(record);
        Assert.NotEmpty(keys);

        foreach (var key in keys)
        {
            var node = JsonNode.Parse(File.ReadAllText(SeedData.HampersFilePath))!.AsObject();
            Assert.True(node[list]!.AsArray()[0]!.AsObject().Remove(key), $"{list}[0].{key} is not in the file");
            Assert.Throws<JsonException>(() => SeedData.ParseHampers(node.ToJsonString()));
        }
    }
}
