using Peekbox.Web.Services;

namespace Peekbox.Web.Models;

// The review page (F34 to F36): the box, the occasion "Hoặc chọn một hộp có sẵn" of the empty page opens, and today
// (a delivery day of another year keeps its year).
public sealed record ReviewPage(Box Box, string ReadyOccasion, DateOnly Today);
