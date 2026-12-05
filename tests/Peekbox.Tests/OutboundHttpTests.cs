using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Peekbox.Tests;

// The two calls the site makes to other services (ZaloPay, Resend) follow no redirect and keep no cookie: each has one fixed
// address and signs or authorizes its own requests, so an answer that points elsewhere is a failure.
[Collection(DatabaseCollection.Name)]
public class OutboundHttpTests(PeekboxFixture fixture)
{
    [Theory]
    [InlineData("IZaloPayGateway")]
    [InlineData("IEmailSender")]
    public async Task An_outgoing_client_follows_no_redirect_and_keeps_no_cookie(string client)
    {
        await using var app = fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Site:BaseUrl", "https://peekbox.example");
            builder.UseSetting("Payment:Mode", "ZaloPay");
            builder.UseSetting("ZaloPay:Endpoint", "https://sb-openapi.zalopay.vn");
            builder.UseSetting("ZaloPay:AppId", "2553");
            builder.UseSetting("ZaloPay:Key1", "not-a-real-key-1");
            builder.UseSetting("ZaloPay:Key2", "not-a-real-key-2");
            builder.UseSetting("Email:Mode", "send");
            builder.UseSetting("Email:ResendApiKey", "not-a-real-key");
            builder.UseSetting("Email:From", "Peekbox <shop@peekbox.example>");
        });

        var handler = app.Services.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler(client);
        while (handler is DelegatingHandler { InnerHandler: { } inner })
        {
            handler = inner;
        }

        var sockets = Assert.IsType<SocketsHttpHandler>(handler);
        Assert.False(sockets.AllowAutoRedirect);
        Assert.False(sockets.UseCookies);
    }
}
