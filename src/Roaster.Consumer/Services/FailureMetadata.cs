/// <summary>
/// Author: Pritom Purkayasta
//  Copyright (c) Pritom Purkayasta All rights reserved.
//  FREE TO USE TO CONNECT THE WORLD
/// </summary>
using System.Text.Json;
using System.Text.Json.Serialization;
using Roaster.Reviewer.Models;

namespace Roaster.Consumer.Services;

// Builds the metadata JSON of a Failed event, so the Events page shows what really went wrong.
internal static class FailureMetadata
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static string From(Exception ex, bool willRetry, long? threadId = null)
    {
        var failure = ex is AiServiceException ai
            ? new Failure(ai.Message, ai.InnerException?.GetType().Name ?? nameof(AiServiceException),
                ai.Caller, ai.ModelId, ai.Endpoint, ai.StatusCode, willRetry, threadId)
            : new Failure(ex.Message, ex.GetType().Name, null, null, null, null, willRetry, threadId);

        return JsonSerializer.Serialize(failure, Json);
    }

    private sealed record Failure(
        string Error,
        string Type,
        string? Caller,
        string? Model,
        string? Endpoint,
        int? StatusCode,
        bool WillRetry,
        long? ThreadId);
}
