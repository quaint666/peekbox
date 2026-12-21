using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Peekbox.Web.Services;

namespace Peekbox.Tests;

// A browser without scripts: keeps every cookie (hamper, anti-forgery, TempData) and follows no redirect.
internal sealed class Visitor(HttpClient client)
{
    private readonly Dictionary<string, string> _cookies = [];
    private string _formToken = "";

    // The token of the visitor's box, once the server has set the cookie.
    public string? HamperToken => _cookies.GetValueOrDefault(HamperCookie.Name);

    // Sets a cookie by hand, as a made-up or old one a visitor could still hold.
    public void SetCookie(string name, string value) => _cookies[name] = value;

    // The raw Set-Cookie lines of the last response.
    public List<string> LastSetCookies { get; private set; } = [];

    public Visitor(HttpClient client, string? hamperToken) : this(client)
    {
        if (hamperToken is not null)
        {
            _cookies[HamperCookie.Name] = hamperToken;
        }
    }

    public async Task<HttpResponseMessage> GetAsync(string path) => await SendAsync(new HttpRequestMessage(HttpMethod.Get, path));

    // Reads a page (it must be a 200) and its anti-forgery token; the text comes back decoded, runs of spaces made one.
    public async Task<string> PageAsync(string path)
    {
        var response = await GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await TextAsync(response);
    }

    // The same read, but the page comes back as the server sent it (not decoded, spaces kept), for a test that compares markup.
    public async Task<string> RawPageAsync(string path)
    {
        var response = await GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var raw = await response.Content.ReadAsStringAsync();
        var token = Regex.Match(raw, @"name=""__RequestVerificationToken"" type=""hidden"" value=""([^""]+)""").Groups[1].Value;
        _formToken = token.Length > 0 ? token : _formToken;
        return raw;
    }

    // What an item card's "Thêm", − and + do: posts the item and the new amount to the form's address (with its query).
    public Task<HttpResponseMessage> SetQuantityAsync(string action, string slug, int quantity, bool withToken = true) =>
        PostAsync(action, new Dictionary<string, string> { ["slug"] = slug, ["quantity"] = quantity.ToString(CultureInfo.InvariantCulture) }, withToken);

    public async Task<string> TextAsync(HttpResponseMessage response)
    {
        var raw = await response.Content.ReadAsStringAsync();
        var token = Regex.Match(raw, @"name=""__RequestVerificationToken"" type=""hidden"" value=""([^""]+)""").Groups[1].Value;
        _formToken = token.Length > 0 ? token : _formToken;
        return WebUtility.HtmlDecode(Regex.Replace(raw, @"\s+", " "));
    }

    public async Task<HttpResponseMessage> PostAsync(string path, Dictionary<string, string>? fields = null, bool withToken = true)
    {
        if (_formToken.Length == 0)
        {
            await PageAsync("/builder");
        }

        fields ??= [];
        if (withToken)
        {
            fields["__RequestVerificationToken"] = _formToken;
        }

        return await SendAsync(new HttpRequestMessage(HttpMethod.Post, path) { Content = new FormUrlEncodedContent(fields) });
    }

    // A request exactly as a test built it (a body that is not a form, a wrong content type); the cookies still go along.
    public Task<HttpResponseMessage> SendRawAsync(HttpRequestMessage request) => SendAsync(request);

    // The anti-forgery token of the last page read.
    public string FormToken => _formToken;

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
    {
        if (_cookies.Count > 0)
        {
            request.Headers.Add("Cookie", string.Join("; ", _cookies.Select(c => $"{c.Key}={c.Value}")));
        }

        var response = await client.SendAsync(request);
        LastSetCookies = response.Headers.TryGetValues("Set-Cookie", out var lines) ? lines.ToList() : [];
        if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            foreach (var pair in cookies.Select(c => c.Split(';')[0].Split('=', 2)))
            {
                if (pair[1].Length == 0)
                {
                    _cookies.Remove(pair[0]);   // a deleted cookie (TempData once read)
                }
                else
                {
                    _cookies[pair[0]] = pair[1];
                }
            }
        }

        return response;
    }
}
