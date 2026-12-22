namespace Peekbox.Web.Models;

// What one error page says. Incident is the code of a 500, or null; Occasions adds the way to the occasions (the 404).
public sealed record Problem(int Code, string Title, string Text, string? Incident = null, bool Occasions = false);
