/// <summary>
/// Author: Pritom Purkayasta
//  Copyright (c) Pritom Purkayasta All rights reserved.
//  FREE TO USE TO CONNECT THE WORLD
/// </summary>
using System.Net;
using Roaster.Reviewer.Options;

namespace Roaster.Reviewer.Models;

/// <summary>
/// A call to the AI failed. The message says who called, which model and endpoint were used,
/// and what Ollama said. <see cref="IsTransient"/> tells the caller whether a retry can help.
/// </summary>
public sealed class AiServiceException(
    string message,
    string caller,
    string modelId,
    string endpoint,
    int? statusCode,
    bool isTransient,
    Exception inner) : Exception(message, inner)
{
    /// <summary>Who made the call: an agent name ("Security", "Bug", "Syntax") or "Reply".</summary>
    public string Caller { get; } = caller;
    public string ModelId { get; } = modelId;
    public string Endpoint { get; } = endpoint;

    /// <summary>The HTTP status Ollama answered with. Null when Ollama could not be reached.</summary>
    public int? StatusCode { get; } = statusCode;

    /// <summary>
    /// True when a retry may work (Ollama down, timeout, 5xx, 408, 429).
    /// False when it cannot (missing model, bad request), so the caller should give up at once.
    /// </summary>
    public bool IsTransient { get; } = isTransient;

    internal static AiServiceException From(string caller, Exception ex, OllamaOptions ollama)
    {
        var status = (ex as HttpRequestException)?.StatusCode;

        var (reason, transient) = (ex, status) switch
        {
            (HttpRequestException, HttpStatusCode.NotFound) =>
                ($"{ex.Message}. The model is probably not pulled. Run: ollama pull {ollama.ModelId}", false),
            (HttpRequestException, HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests) =>
                (ex.Message, true),
            (HttpRequestException, { } code) when (int)code is >= 400 and < 500 =>
                (ex.Message, false),
            (HttpRequestException, null) =>
                ($"Cannot reach Ollama ({ex.Message}). Is it running?", true),
            (TaskCanceledException, _) =>
                ($"Ollama did not answer in time ({ex.Message})", true),
            _ => ($"{ex.GetType().Name}: {ex.Message}", true)
        };

        return new AiServiceException(
            $"{caller} failed calling Ollama at {ollama.Endpoint} with model {ollama.ModelId}: {reason}",
            caller, ollama.ModelId, ollama.Endpoint, (int?)status, transient, ex);
    }
}
