using System.Text.Json;
using System.Text.Json.Nodes;
using Peekbox.Web.Content;

namespace Peekbox.Tests;

// content/data/builder.json, the builder's words (2026-12-19 redesign): every key is needed, and none is left empty.
public class BuilderContentTests
{
    private static readonly string FileText = File.ReadAllText(BuilderContent.FilePath);

    private static readonly BuilderContent Content = BuilderContent.Parse(FileText)!;

    // Every key at the top and in each block, found in the file itself (a key added later is checked too).
    public static TheoryData<string> Paths()
    {
        var data = new TheoryData<string>();
        foreach (var (key, value) in JsonNode.Parse(FileText)!.AsObject().Where(p => !p.Key.StartsWith('_')))
        {
            data.Add(key);
            if (value is JsonObject block)
            {
                foreach (var inner in block.Select(p => p.Key))
                {
                    data.Add($"{key}.{inner}");
                }
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Paths))]
    public void A_missing_key_stops_the_load_instead_of_leaving_a_null(string path)
    {
        var node = JsonNode.Parse(FileText)!.AsObject();
        var parts = path.Split('.');
        var parent = parts.Length == 1 ? node : node[parts[0]]!.AsObject();
        Assert.True(parent.Remove(parts[^1]), $"{path} is not in the file");

        Assert.Throws<JsonException>(() => BuilderContent.Parse(node.ToJsonString()));
    }

    [Fact]
    public void No_builder_text_is_empty()
    {
        static IEnumerable<string> Texts(object block) =>
            block.GetType().GetProperties().SelectMany(p => p.GetValue(block) switch
            {
                string text => [text],
                IEnumerable<string> list => list,
                _ => [],
            });

        var texts = Content.Steps.Concat([Content.StepsLabel, Content.StepDone])
            .Concat(Texts(Content.Budget)).Concat(Texts(Content.Packaging)).Concat(Texts(Content.Items)).Concat(Texts(Content.Box)).ToList();

        Assert.True(texts.Count > 40, $"only {texts.Count} texts were found");
        Assert.All(texts, text => Assert.False(string.IsNullOrWhiteSpace(text)));
    }

    // The mockup's three steps, and its seven weekday letters from Monday and day names from Sunday.
    [Fact]
    public void The_steps_and_the_day_names_have_the_right_counts()
    {
        Assert.Equal(["Ngân sách", "Chọn món", "Xem lại"], Content.Steps);
        Assert.Equal(7, Content.Budget.WeekdaysShort.Count);
        Assert.Equal(7, Content.Budget.Weekdays.Count);
    }
}
