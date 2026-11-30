namespace Peekbox.Web.Data;

// One of the 10 recovery codes of a person who turned the 2-step code on (wave 4c). Only a hash is kept; the code is shown once, when it is made.
// A code works once (UsedAt). Turning the 2-step code off, or on again, deletes the old ones.
public class AdminRecoveryCode
{
    public int Id { get; set; }

    public int UserId { get; set; }

    public required string CodeHash { get; set; }

    public DateTimeOffset? UsedAt { get; set; }
}
