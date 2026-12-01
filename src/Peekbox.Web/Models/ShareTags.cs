namespace Peekbox.Web.Models;

// What the share card of a page says (Views/Shared/_ShareTags.cshtml): its title (" · Peekbox" is added), a sentence, the picture's path under
// the site (the file the page already shows) and the page's own path without a query, which is the address a card links to.
public sealed record ShareTags(string Title, string Description, string ImagePath, string Path);
