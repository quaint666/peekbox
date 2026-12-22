namespace Peekbox.Web.Services;

// The delivery fee by ring (F47), whole dong, tax included. Bloomy's values, and the owner's choice for Peekbox too (2026-12-01): the same
// fees as Bloomy, kept as constants (not an admin setting). The fee is paid on top of the budget, which covers the goods and the packaging. The cart shows it
// once a ward is picked (wave 5), the checkout as it always did.
public static class DeliveryFees
{
    // The three fees in ring order, for the line that says what delivery costs before a ward is picked.
    public static IReadOnlyList<long> All => [ForRing(1), ForRing(2), ForRing(3)];

    public static long ForRing(int ring) => ring switch
    {
        1 => 25_000,
        2 => 35_000,
        3 => 45_000,
        _ => throw new ArgumentOutOfRangeException(nameof(ring), ring, "A ward's ring is 1, 2 or 3."),
    };
}
