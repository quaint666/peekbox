namespace Peekbox.Web.Formatting;

// The name of a lunar year, worked out by the 60-year rule (10 stems and 12 branches): 2027 is Đinh Mùi.
public static class LunarYear
{
    private static readonly string[] Stems = ["Giáp", "Ất", "Bính", "Đinh", "Mậu", "Kỷ", "Canh", "Tân", "Nhâm", "Quý"];
    private static readonly string[] Branches = ["Tý", "Sửu", "Dần", "Mão", "Thìn", "Tỵ", "Ngọ", "Mùi", "Thân", "Dậu", "Tuất", "Hợi"];

    // A Tết date is always in January or February, so its calendar year is the lunar year it starts.
    public static string Name(int year) => Stems[(year - 4) % 10] + " " + Branches[(year - 4) % 12];
}
