namespace Peekbox.Web.Data;

public enum ReviewStatus { Pending, Approved, Hidden }

// A customer's review of an item (F30, wave 4b). Written only by someone who has a DELIVERED order that holds the item (the order number and
// the sender's phone, as on the track page), once per item per order. It starts Pending and shows on the site only when a Manager or the
// Owner approves it; Hidden is a review taken down again. AuthorName is what the customer typed, shown with the review.
public class Review
{
    public const int NameMaxLength = 60;

    public const int TextMaxLength = 1000;

    public int Id { get; set; }

    public int ProductId { get; set; }

    public Product? Product { get; set; }

    public int OrderId { get; set; }

    public int Rating { get; set; }

    public required string AuthorName { get; set; }

    public required string Text { get; set; }

    public ReviewStatus Status { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? DecidedAt { get; set; }

    // The admin who approved or hid it (the id of the account; nobody is deleted).
    public int? DecidedBy { get; set; }
}
