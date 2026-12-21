using System.Text;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Content;
using Peekbox.Web.Data;
using Peekbox.Web.Navigation;

namespace Peekbox.Web.Services;

// What the site tells a search engine about itself (wave 6): /robots.txt and /sitemap.xml. Addresses are built from Site:BaseUrl (else the
// request's own address), as the canonical link is.
//
// robots.txt allows everything: a page that must stay out of a search result (the cart, the track page, the checkout, an order, the admin)
// says so itself with noindex, and a crawler that is not allowed to fetch a page can never read that. The staging site is kept out of
// the world by Cloudflare Access, not by a file that production would have to remember to change.
//
// The sitemap lists the pages a visitor can open and a search result should show: the home page, the builder, the About and Legal pages,
// the blog and each post, each occasion, each ready hamper and each item. No cart, checkout, order, track, admin or JSON address. It has
// no lastmod: nothing here knows when a page last changed, and a wrong date is worse than none.
public sealed class SiteIndex(PeekboxDbContext db, BlogPosts blog)
{
    public static string Robots(string origin) => $"User-agent: *\nAllow: /\n\nSitemap: {origin.TrimEnd('/')}/sitemap.xml\n";

    public async Task<string> SitemapAsync(string origin, CancellationToken cancellationToken = default)
    {
        var addresses = new List<string>
        {
            SiteLinks.HomePath, SiteLinks.BuilderPath, SiteLinks.AboutPath, SiteLinks.LegalPath, SiteLinks.BlogPath,
        };
        addresses.AddRange(blog.All.Select(post => SiteLinks.BlogPost(post.Slug)));
        addresses.AddRange((await db.Occasions.AsNoTracking().OrderBy(o => o.SortOrder).Select(o => o.Id).ToListAsync(cancellationToken)).Select(id => SiteLinks.Occasion(id)));
        addresses.AddRange((await db.ReadyHampers.AsNoTracking().OrderBy(h => h.Slug).Select(h => h.Slug).ToListAsync(cancellationToken)).Select(slug => SiteLinks.Hamper(slug)));
        addresses.AddRange((await db.Products.AsNoTracking().OrderBy(p => p.Slug).Select(p => p.Slug).ToListAsync(cancellationToken)).Select(SiteLinks.Item));

        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        var root = origin.TrimEnd('/');
        var document = new XDocument(
            new XDeclaration("1.0", "utf-8", null),
            new XElement(ns + "urlset", addresses.Select(path => new XElement(ns + "url", new XElement(ns + "loc", root + path)))));
        return document.Declaration + "\n" + document.ToString(SaveOptions.DisableFormatting) + "\n";
    }
}
