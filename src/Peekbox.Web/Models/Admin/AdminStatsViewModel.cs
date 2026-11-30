using System.Globalization;
using Peekbox.Web.Formatting;
using Peekbox.Web.Services;

namespace Peekbox.Web.Models.Admin;

public sealed record AdminStatsViewModel(StatsReport Report)
{
    // "↑ 12% so với 30 ngày trước", or the words for a period before that had nothing.
    public string ChangeText(double now, double before)
    {
        if (StatsReport.Change(now, before) is not { } change)
        {
            return $"{Report.Days} ngày trước chưa có số liệu";
        }

        return $"{(change >= 0 ? "↑" : "↓")} {Math.Abs(change).ToString("0", CultureInfo.InvariantCulture)}% so với {Report.Days} ngày trước";
    }

    public int MaxOrdersPerDay => Math.Max(1, Report.PerDay.Max(d => d.Orders));

    // The height of a bar in a 100-high drawing: at least 1 for a day that had an order, 0 for a day that had none.
    public int BarHeight(int orders) => orders == 0 ? 0 : Math.Max(1, (int)Math.Round(orders * 90.0 / MaxOrdersPerDay));

    public int Percent(int step, int of) => of == 0 ? 0 : (int)Math.Round(step * 100.0 / of);

    public string Money(long vnd) => Vnd.Format(vnd);
}
