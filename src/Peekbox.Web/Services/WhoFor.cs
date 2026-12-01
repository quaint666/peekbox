namespace Peekbox.Web.Services;

// "Bạn tặng ai?" on the builder (wave 5, #107 item 2): five groups of recipients that sort the ready hampers by their own "ForWhom"
// label. The labels are the phrases of content/data/hampers.json ("Biếu sếp", "Tặng cô, tặng mẹ"...); each is in exactly one group, and
// a test fails when a new label has no group, so a hamper can never be left out of every tile. Nothing is stored: the choice is in
// the address (/builder?cho=sep-doi-tac).
public sealed record WhoForGroup(string Id, string Label, IReadOnlyList<string> Labels);

public static class WhoFor
{
    public static readonly IReadOnlyList<WhoForGroup> All =
    [
        new("gia-dinh", "Gia đình, bạn bè",
            ["Tặng gia đình", "Biếu gia đình", "Tặng mẹ", "Tặng ông bà", "Biếu ông bà", "Biếu bố mẹ", "Biếu người lớn", "Quà cho các bé", "Tặng mẹ, tặng vợ", "Tặng bạn bè", "Biếu bạn bè", "Biếu hàng xóm"]),
        new("dong-nghiep", "Đồng nghiệp",
            ["Tặng đồng nghiệp", "Biếu đồng nghiệp", "Tặng đồng nghiệp nữ", "Biếu cả phòng"]),
        new("sep-doi-tac", "Sếp, đối tác",
            ["Biếu sếp", "Biếu đối tác", "Biếu đối tác lớn", "Quà công ty"]),
        new("thay-co", "Thầy cô",
            ["Tặng thầy", "Tặng cô", "Tặng thầy cô", "Tặng cô, tặng mẹ", "Quà chung của lớp", "Quà của phụ huynh"]),
        new("nguoi-yeu", "Người yêu, vợ chồng",
            ["Tặng người yêu", "Tặng bạn gái", "Tặng vợ", "Tặng vợ, tặng chồng", "Tặng bạn trai", "Tặng cặp đôi", "Tặng người mình thích", "Tặng người đặc biệt"]),
    ];

    // The group with this id, or null (an address made up by hand shows no choice, never an error).
    public static WhoForGroup? Find(string? id) => All.FirstOrDefault(g => g.Id == id);
}
