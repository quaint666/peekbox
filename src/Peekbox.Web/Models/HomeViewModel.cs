using Peekbox.Web.Content;
using Peekbox.Web.Services;

namespace Peekbox.Web.Models;

// Featured: the hamper drawn at the top, null if the database does not have it. Season: the occasion whose hampers the page
// shows, with SeasonHampers its hampers, cheapest first. Summaries: the hamper count of each occasion, by occasion id, for
// the cards. Reviews: the latest approved ones (F30, wave 4b), none when there are none.
public sealed record HomeViewModel(
    HomeContent Content, ReadyHamperCard? Featured, HomeOccasion Season, IReadOnlyList<ReadyHamperCard> SeasonHampers,
    IReadOnlyDictionary<string, OccasionSummary> Summaries, IReadOnlyList<PublicReview> Reviews);
