using Microsoft.AspNetCore.Diagnostics;

namespace Peekbox.Web.ViewComponents;

// True while the page after an unexpected error is being made. The error may be that the database is down, and the header's cart
// link and the resume strip ask the database: they would fail again inside the error page, and the visitor would see an empty
// answer instead of the page that says something went wrong. On this page they show nothing from the database.
public static class OnErrorPage
{
    public static bool Is(HttpContext context) => context.Features.Get<IExceptionHandlerFeature>() is not null;
}
