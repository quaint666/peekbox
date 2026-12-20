namespace Peekbox.Web.Models;

// The builder's steps strip (_Steps): the step being shown (0 budget, 1 items, 2 review), and whether step 2 has its
// tick. An empty box leaves step 2 without one, still a link (decision 2026-12-20).
public sealed record StepsBar(int Current, bool ItemsDone = true);
