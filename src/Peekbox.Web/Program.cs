using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;
using Peekbox.Web.Content;
using Peekbox.Web.Data;
using Peekbox.Web.Navigation;
using Peekbox.Web.Security;
using Peekbox.Web.Security.Admin;
using Peekbox.Web.Services;
using Peekbox.Web.Services.ZaloPay;
using Peekbox.Web.Services.Email;

var builder = WebApplication.CreateBuilder(args);

// For the calls to other services (ZaloPay, Resend): each has one fixed address and authorizes its own requests, so no redirect is
// followed and no cookie is kept.
static HttpMessageHandler OutboundHandler() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false };

// Every POST, PUT, PATCH and DELETE without the anti-forgery token is a 400. A payment callback opts out with
// [IgnoreAntiforgeryToken].
builder.Services.AddControllersWithViews(options =>
{
    options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
    // A value that cannot be bound (a quantity of "abc") is a 400 before any action runs; see the filter.
    options.Filters.Add<RefuseUnboundValuesFilter>();
});

// No "Server: Kestrel" header: it only helps someone looking for a known hole.
builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);

// Scope checks in every environment, not only Development: a singleton holding a scoped service (the DbContext) stops
// the app at start instead of sharing one object between all visitors.
builder.Host.UseDefaultServiceProvider(options =>
{
    options.ValidateScopes = true;
    options.ValidateOnBuild = true;
});

// Page text from content/data/, read once at start; a missing or broken file stops the app.
builder.Services.AddSingleton(HomeContent.Load(HomeContent.FilePath));
builder.Services.AddSingleton(BuilderContent.Load(BuilderContent.FilePath));
builder.Services.AddSingleton(OccasionDatesContent.Load(OccasionDatesContent.FilePath));
builder.Services.AddSingleton(OccasionsContent.Load(OccasionsContent.FilePath));
builder.Services.AddSingleton(CartContent.Load(CartContent.FilePath));
builder.Services.AddSingleton(ItemContent.Load(ItemContent.FilePath));
builder.Services.AddSingleton(CheckoutContent.Load(CheckoutContent.FilePath));
builder.Services.AddSingleton(OrdersContent.Load(OrdersContent.FilePath));
builder.Services.AddSingleton(PagesContent.Load(PagesContent.FilePath));
builder.Services.AddSingleton(BlogPosts.Load(BlogPosts.FolderPath));
builder.Services.AddSingleton(AboutContent.Load(AboutContent.FilePath));
builder.Services.AddSingleton(LegalContent.Load(LegalContent.FolderPath));

// The clock is passed in (not read directly), so the tests can pick any day. See Services/BuilderLimits.cs.
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<BuilderLimits>();
builder.Services.AddSingleton<OccasionDates>();
builder.Services.AddScoped<HamperService>();
builder.Services.AddScoped<ItemCatalog>();
builder.Services.AddScoped<ReadyHampers>();
builder.Services.AddSingleton(PaymentStandIn.FromConfiguration(builder.Configuration));

// Payment:Mode StandIn (the default) or ZaloPay. ZaloPay mode needs its settings, checked now so a wrong one stops the site at
// start; see Services/ZaloPay/PaymentSettings.cs.
var paymentSettings = PaymentSettings.FromConfiguration(builder.Configuration);
builder.Services.AddSingleton(paymentSettings);
if (paymentSettings.ZaloPay is { } zaloPay)
{
    builder.Services.AddSingleton(zaloPay);
    builder.Services.AddHttpClient<IZaloPayGateway, ZaloPayClient>((http, services) =>
        new ZaloPayClient(http, zaloPay, services.GetRequiredService<TimeProvider>()))
        .ConfigurePrimaryHttpMessageHandler(OutboundHandler);
}

builder.Services.AddScoped<OrderService>();
builder.Services.AddScoped<Replacements>();
builder.Services.AddScoped<OrderCancelling>();
builder.Services.AddScoped<ZaloPayPayments>();
builder.Services.AddScoped<AdminOrders>();
builder.Services.AddScoped<AdminItems>();
builder.Services.AddScoped<AdminCoupons>();
builder.Services.AddScoped<AdminUsers>();
builder.Services.AddScoped<DeliverySheet>();
builder.Services.AddScoped<AdminAudit>();
builder.Services.AddScoped<AdminTotp>();
builder.Services.AddScoped<StatsCounters>();
builder.Services.AddScoped<AdminStats>();
builder.Services.AddScoped<Reviews>();
builder.Services.AddScoped<AdminReviews>();
builder.Services.AddScoped<AdminItemsCsv>();
builder.Services.AddScoped<AdminCampaigns>();
builder.Services.AddScoped<AdminDeliveryRules>();
// Email:Mode "send" (with Email:ResendApiKey and Email:From) sends through Resend; anything else is the stand-in, which logs the
// email's text only when Email:LogBody is on (Development, and staging by its environment); see Services/Email.
var emailSettings = EmailSettings.FromConfiguration(builder.Configuration);
builder.Services.AddSingleton(emailSettings);
if (emailSettings.Send)
{
    builder.Services.AddHttpClient<IEmailSender, ResendEmailSender>((http, _) => new ResendEmailSender(http, emailSettings))
        .ConfigurePrimaryHttpMessageHandler(OutboundHandler);
}
else
{
    builder.Services.AddSingleton<IEmailSender>(services => new LogEmailSender(
        services.GetRequiredService<ILogger<LogEmailSender>>(), emailSettings.LogBody));
}

builder.Services.AddScoped<OrderMailer>();
builder.Services.AddScoped<SiteIndex>();
// The settings the Owner edits in the admin (F59): the values of the configuration, replaced by the saved row. The pages get them
// per request, so a save shows at once. See Services/SettingsStore.cs.
builder.Services.AddSingleton(TotpSettings.FromConfiguration(builder.Configuration));
builder.Services.AddSingleton<SettingsStore>();
builder.Services.AddHostedService<SettingsLoader>();
builder.Services.AddScoped(services => new DeliveryLimit(services.GetRequiredService<SettingsStore>().Current.OrdersPerWindow));
builder.Services.AddScoped<AdminSettings>();
builder.Services.AddScoped<DeliveryCapacity>();
builder.Services.AddSingleton<RateLimits>();
builder.Services.AddScoped(services => services.GetRequiredService<SettingsStore>().Current.Shop);
builder.Services.AddScoped<HamperRetention>();
builder.Services.AddHostedService<HamperPurgeService>();
builder.Services.AddSingleton<UnpaidOrderExpiry>();
builder.Services.AddHostedService(services => services.GetRequiredService<UnpaidOrderExpiry>());

// The season banner (Banner:Occasion names the occasion whose banner shows, empty for none). See Services/SeasonBanner.cs.
builder.Services.AddScoped(services => new CurrentBanner(services.GetRequiredService<SettingsStore>().BannerOn(services.GetRequiredService<BuilderLimits>().Today)));

// Demo mode (Demo:Enabled): the site runs for people to look at, and the checkout takes no order. See Services/DemoMode.cs.
builder.Services.AddSingleton(SiteAddress.FromConfiguration(builder.Configuration));
builder.Services.AddSingleton(new DemoMode(builder.Configuration.GetValue<bool>("Demo:Enabled")));

// Behind proxies the visitor's address and "https" arrive in X-Forwarded-*. ForwardedHeaders:Hops is how many proxies sit
// in front (staging: 2, nginx then cloudflared); 0, the default, believes no header. The callers are not checked, so when
// it is on the app must be reachable only through the proxy.
var proxyHops = builder.Configuration.GetValue<int?>("ForwardedHeaders:Hops") ?? 0;
if (proxyHops < 0)
{
    throw new InvalidOperationException("ForwardedHeaders:Hops must be 0 (no proxy) or a whole number above 0.");
}

if (proxyHops > 0)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = proxyHops;
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
    });
}

// A secret, never in a file of the project: see docs/frontend-plan.md, section 2.
var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException("The connection string 'Default' is missing. See docs/frontend-plan.md, section 2.");

// The keys that make the sign-in cookie, the anti-forgery token and TempData live in the database, not in the container (a deploy
// would throw them away and a form opened before it would fail). The fixed name keeps the keys if the folder changes. They are
// encrypted when a certificate is set (Security/DataProtectionCertificate.cs).
var dataProtection = builder.Services.AddDataProtection()
    .SetApplicationName("Peekbox")
    .PersistKeysToDbContext<PeekboxDbContext>();
var keyCertificate = DataProtectionCertificate.FromConfiguration(builder.Configuration);
if (keyCertificate is not null)
{
    // It also registers the certificate for reading the keys again, though it is in no certificate store.
    dataProtection.ProtectKeysWithCertificate(keyCertificate);
}

// UseSeeding runs on database update (dotnet ef, the migration bundle); the tools call only this synchronous version.
builder.Services.AddDbContext<PeekboxDbContext>(options => options
    .UseNpgsql(ConnectionSettings.For(connectionString))
    .UseSeeding((context, _) => SeedData.Run(context)));

// The two other cookies the framework sets (the anti-forgery token and TempData) get the "__Host-" names and Secure too, see
// Security/CookieNames.cs. The anti-forgery system throws (a 500 on every form page) when it is told "Always" and the request
// is plain http, so in Development (dotnet run over http) it keeps the framework's own cookie; everywhere else it needs
// https, which the proxy's X-Forwarded-Proto gives once ForwardedHeaders:Hops is set.
if (!builder.Environment.IsDevelopment())
{
    builder.Services.AddAntiforgery(options =>
    {
        options.Cookie.Name = CookieNames.Antiforgery;
        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        options.Cookie.Path = "/";
    });
}

builder.Services.Configure<CookieTempDataProviderOptions>(options =>
{
    options.Cookie.Name = CookieNames.TempData;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.Path = "/";
});

// The admin's sign-in (F56, F69): see Security/Admin/AdminSignInExtensions.cs.
builder.Services.AddAdminSignIn(builder.Configuration);

var app = builder.Build();

app.Logger.LogInformation("{Build}", BuildInfo.Describe(app.Configuration));
app.Logger.LogInformation("{DataProtection}", DataProtectionCertificate.Describe(keyCertificate));
foreach (var warning in StartupWarnings.Find(app.Configuration, app.Environment))
{
    app.Logger.LogWarning("Start-up check: {Warning}", warning);
}

// First, so the rate limits and the cookie's Secure flag see the visitor's address and "https".
if (proxyHops > 0)
{
    app.UseForwardedHeaders();
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler(SiteLinks.ErrorPath);
}

// An unknown address (or any answer with an empty body) runs the "not found" page again, with the original status code (F09).
app.UseStatusCodePagesWithReExecute(SiteLinks.NotFoundPath);

// No HTTPS redirection and no HSTS: the proxy handles HTTPS.

// Before everything else, so static files and errors get the headers too. Set, not added: the 404 page runs the
// pipeline a second time.
app.Use(async (context, next) =>
{
    context.Response.Headers[ContentSecurityPolicy.HeaderName] = ContentSecurityPolicy.Value;
    context.Response.Headers[ReferrerPolicy.HeaderName] = ReferrerPolicy.Value;
    context.Response.Headers[ContentTypeOptions.HeaderName] = ContentTypeOptions.Value;
    context.Response.Headers[PermissionsPolicy.HeaderName] = PermissionsPolicy.Value;
    // HTML that set no Cache-Control of its own is private (HtmlCaching). Checked when the response starts, after the
    // filters and the anti-forgery token have had their say.
    context.Response.OnStarting(() =>
    {
        if (!context.Response.Headers.ContainsKey(HeaderNames.CacheControl)
            && context.Response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) == true)
        {
            context.Response.Headers[HeaderNames.CacheControl] = HtmlCaching.Value;
        }

        return Task.CompletedTask;
    });
    await next();
});

// A change that does not come from one of our own pages is refused before any action runs (Security/FetchMetadataCheck.cs).
app.UseMiddleware<FetchMetadataCheck>();

app.UseRouting();

// After routing, so the sign-in cookie is read for the chosen endpoint; only [Authorize] actions ask for it.
app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();

// 200 when the database answers, 503 when not. HEAD too: uptime monitors use it (they got a 405 without it).
app.MapMethods(SiteLinks.HealthPath, ["GET", "HEAD"], async (PeekboxDbContext db, CancellationToken cancellationToken) =>
    await db.Database.CanConnectAsync(cancellationToken) ? Results.Text("ok") : Results.Text("database unavailable", statusCode: StatusCodes.Status503ServiceUnavailable));

// For search engines (wave 6): robots.txt allows everything and names the sitemap; the sitemap lists the pages worth a result.
app.MapMethods(SiteLinks.RobotsPath, ["GET", "HEAD"], (HttpContext http, SiteAddress site) =>
    Results.Text(SiteIndex.Robots(site.Origin(http.Request)), "text/plain; charset=utf-8"));
app.MapMethods(SiteLinks.SitemapPath, ["GET", "HEAD"], async (HttpContext http, SiteAddress site, SiteIndex index, CancellationToken cancellationToken) =>
    Results.Text(await index.SitemapAsync(site.Origin(http.Request), cancellationToken), "application/xml; charset=utf-8"));

// Every action names its own address (SiteLinks), so each page has exactly one. There is no
// "{controller}/{action}/{id?}" route: it also answered /Home/Error, /Track/Index and /Cart/Index/x.
app.MapControllers()
    .WithStaticAssets();

app.Run();

// Lets the tests start the whole app (WebApplicationFactory<Program>).
public partial class Program;
