using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace Peekbox.Web.Services.Email;

// Why an email was not sent. The message holds the HTTP status only: never the key, the address or the text.
public sealed class EmailSendException(string message, Exception? inner = null) : Exception(message, inner);

// Sends through Resend's HTTP API (POST /emails, Bearer key; Bloomy uses the same). One try, cut off after the timeout, with no
// retry and no queue: a failure is thrown and the caller logs it (an order is never failed by it). The Idempotency-Key header
// is the order's number, so a repeated call for the same order is not sent twice by Resend (kept 24 hours).
public sealed class ResendEmailSender(HttpClient http, EmailSettings settings, TimeSpan? timeout = null) : IEmailSender
{
    public static readonly Uri Endpoint = new("https://api.resend.com/emails");

    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(8);

    private sealed record Payload(
        [property: JsonPropertyName("from")] string From, [property: JsonPropertyName("to")] string[] To,
        [property: JsonPropertyName("subject")] string Subject, [property: JsonPropertyName("text")] string Text);

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        try
        {
            using var cutOff = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cutOff.CancelAfter(timeout ?? DefaultTimeout);
            using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
            {
                Content = JsonContent.Create(new Payload(settings.From, [message.To], message.Subject, message.Body)),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.ApiKey);
            if (message.IdempotencyKey is { Length: > 0 } key)
            {
                request.Headers.Add("Idempotency-Key", key);
            }

            using var response = await http.SendAsync(request, cutOff.Token);
            if (!response.IsSuccessStatusCode)
            {
                throw new EmailSendException($"Resend answered HTTP {(int)response.StatusCode}.");
            }
        }
        catch (EmailSendException)
        {
            throw;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new EmailSendException("Resend did not answer in time.");
        }
        catch (HttpRequestException ex)
        {
            throw new EmailSendException($"Resend could not be reached ({ex.GetType().Name}).", ex);
        }
    }
}
