using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Peekbox.Web.Navigation;
using Peekbox.Web.Security;

namespace Peekbox.Tests;

// A change (a POST) that a page on another site sent must be refused before the anti-forgery check, and one of our own pages, or
// a caller that sends neither header, must reach it. The tests post to /track without the anti-forgery token: "reached" is the
// anti-forgery 400, "refused" is this check's 403 with its own text.
[Collection(DatabaseCollection.Name)]
public class FetchMetadataCheckTests(PeekboxFixture fixture)
{
    private async Task<HttpResponseMessage> PostAsync(string method, params (string Name, string Value)[] headers)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), SiteLinks.TrackPath) { Content = new FormUrlEncodedContent([]) };
        foreach (var (name, value) in headers)
        {
            request.Headers.Add(name, value);
        }

        return await fixture.Client().SendAsync(request);
    }

    [Theory]
    [InlineData("cross-site")]
    [InlineData("same-site")]
    [InlineData("anything-else")]
    public async Task A_change_that_another_site_sent_is_refused(string site)
    {
        var response = await PostAsync("POST", ("Sec-Fetch-Site", site));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(FetchMetadataCheck.Refusal, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("same-origin")]
    [InlineData("none")]
    public async Task A_change_from_our_own_page_reaches_the_anti_forgery_check(string site)
    {
        var response = await PostAsync("POST", ("Sec-Fetch-Site", site));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_caller_that_sends_neither_header_reaches_the_anti_forgery_check()
    {
        var response = await PostAsync("POST");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("http://evil.example", HttpStatusCode.Forbidden)]
    [InlineData("null", HttpStatusCode.Forbidden)]
    [InlineData("not a url", HttpStatusCode.Forbidden)]
    [InlineData("http://localhost", HttpStatusCode.BadRequest)]
    [InlineData("https://LOCALHOST", HttpStatusCode.BadRequest)]
    public async Task Without_fetch_metadata_the_origin_must_name_this_host(string origin, HttpStatusCode expected)
    {
        var response = await PostAsync("POST", ("Origin", origin));

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task Sec_Fetch_Site_decides_when_both_headers_are_sent()
    {
        var refused = await PostAsync("POST", ("Sec-Fetch-Site", "cross-site"), ("Origin", "http://localhost"));
        var reached = await PostAsync("POST", ("Sec-Fetch-Site", "same-origin"), ("Origin", "http://evil.example"));

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, reached.StatusCode);
    }

    [Theory]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task Every_method_that_changes_something_is_checked(string method)
    {
        var response = await PostAsync(method, ("Sec-Fetch-Site", "cross-site"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/builder")]
    public async Task A_page_is_still_readable_from_another_site(string path)
    {
        // A link from another site is a cross-site GET; refusing it would break every shared link.
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("Sec-Fetch-Site", "cross-site");

        var response = await fixture.Client().SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task The_refusal_carries_the_security_headers()
    {
        var response = await PostAsync("POST", ("Sec-Fetch-Site", "cross-site"));

        Assert.True(response.Headers.Contains(ContentSecurityPolicy.HeaderName));
        Assert.True(response.Headers.Contains(ContentTypeOptions.HeaderName));
    }
}
