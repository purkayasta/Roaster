/// <summary>
/// Author: Pritom Purkayasta
//  Copyright (c) Pritom Purkayasta All rights reserved.
//  FREE TO USE TO CONNECT THE WORLD
/// </summary>
using System.Text.Json;

namespace Roaster.Reviewer.Services;

// OllamaSharp throws a bare "404 (Not Found)" and drops the body, which holds the real reason
// (for example "model 'x' not found"). This handler reads the body first and puts it in the exception.
internal sealed class OllamaErrorHandler : DelegatingHandler
{
    private const int MaxBodyChars = 500;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var response = await base.SendAsync(request, ct);
        if (response.IsSuccessStatusCode) return response;

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            var reason = ReadError(body);
            throw new HttpRequestException(
                $"Ollama returned {(int)response.StatusCode} {response.ReasonPhrase}: {reason}",
                inner: null,
                response.StatusCode);
        }
    }

    // Ollama errors look like {"error":"..."}. Fall back to the raw body if they do not.
    private static string ReadError(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return "(empty response)";
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("error", out var error)
                && error.ValueKind == JsonValueKind.String)
                return error.GetString()!;
        }
        catch (JsonException) { }

        return body.Length > MaxBodyChars ? body[..MaxBodyChars] : body;
    }
}
