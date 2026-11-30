namespace Peekbox.Web.Data;

// The general delivery rule the Owner or a Manager edits in the admin (wave 4a): how many days ahead an order must be, and the time
// of day after which an order counts as placed the next day. One row (Id 1). With no row, the site behaves as it always did:
// delivery from tomorrow, and no time of day. CutoffTime is a Vietnam clock time or null for none.
public class DeliveryRule
{
    public const int SingleId = 1;

    public const int MaxMinDaysAhead = 14;

    public int Id { get; set; } = SingleId;

    public int MinDaysAhead { get; set; } = 1;

    public TimeOnly? CutoffTime { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

public enum DeliveryDayKind { Closed, Limited, Open }

// A day with its own rule (wave 4a): Closed takes no order, Limited takes at most Limit orders in the whole day (on top of the
// limit of each window), Open is a note only ("nhận đơn bình thường"). Orders already placed for the day are never touched.
public class DeliveryDay
{
    public const int NoteMaxLength = 200;

    public const int MaxLimit = 1000;

    public DateOnly Date { get; set; }

    public DeliveryDayKind Kind { get; set; }

    public int? Limit { get; set; }

    public string? Note { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
