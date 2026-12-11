/// <summary>
/// Author: Pritom Purkayasta
//  Copyright (c) Pritom Purkayasta All rights reserved.
//  FREE TO USE TO CONNECT THE WORLD
/// </summary>
using System.Text.Json;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Roaster.Api.Health;

/// <summary>Checks that Ollama answers and that the configured review model is pulled.</summary>
public sealed class OllamaHealthCheck(HttpClient client, IConfiguration config) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        var model = config["Ollama:ModelId"];
        if (string.IsNullOrWhiteSpace(model))
            return HealthCheckResult.Unhealthy("Ollama:ModelId is not configured.");

        OllamaTags? tags;
        try
        {
            tags = await client.GetFromJsonAsync<OllamaTags>("api/tags", ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return HealthCheckResult.Unhealthy($"Cannot reach Ollama at {client.BaseAddress}. Is it running?", ex);
        }

        var pulled = tags?.Models?.Any(m => IsSameModel(m.Name, model)) == true;
        return pulled
            ? HealthCheckResult.Healthy($"Model {model} is ready.")
            : HealthCheckResult.Unhealthy($"Model {model} is not pulled. Run: ollama pull {model}");
    }

    // Ollama treats a name with no tag as ":latest".
    private static bool IsSameModel(string? pulled, string wanted) =>
        string.Equals(pulled, wanted, StringComparison.OrdinalIgnoreCase)
        || (!wanted.Contains(':') && string.Equals(pulled, wanted + ":latest", StringComparison.OrdinalIgnoreCase));

    private sealed record OllamaTags(IReadOnlyList<OllamaModel>? Models);
    private sealed record OllamaModel(string? Name);
}
