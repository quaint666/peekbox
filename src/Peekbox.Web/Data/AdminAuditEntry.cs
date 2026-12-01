namespace Peekbox.Web.Data;

// One line of the audit log (wave 4a): who changed what in the admin, and when. Written after every admin change; never holds a
// password or any secret, only what was done ("đổi giá 100.000đ → 120.000đ"). UserName is kept as it was, so the line still reads
// right if the person is later renamed or switched off (nobody is deleted).
public class AdminAuditEntry
{
    public long Id { get; set; }

    public DateTimeOffset At { get; set; }

    public int UserId { get; set; }

    public required string UserName { get; set; }

    // A short key such as "item.save" or "order.cancel" (AuditActions).
    public required string Action { get; set; }

    // What it was done to, as text: "item:12", "order:PEEK000123", "settings".
    public required string Target { get; set; }

    public required string Summary { get; set; }

    public const int SummaryMaxLength = 400;
}
