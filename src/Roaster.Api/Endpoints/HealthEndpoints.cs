/// <summary>
/// Author: Pritom Purkayasta
//  Copyright (c) Pritom Purkayasta All rights reserved.
//  FREE TO USE TO CONNECT THE WORLD
/// </summary>
using Roaster.Api.Services;

namespace Roaster.Api.Endpoints;

public static class HealthEndpoints
{
    public static void MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        // Liveness probe for Docker: only the infra the API needs to serve requests.
        app.MapHealthChecks("/health", new() { Predicate = c => c.Tags.Contains(HealthTags.Core) });

        // Full report for the Health page. Always 200; the overall status is in the body.
        app.MapGet("/api/health", async (HealthService service, CancellationToken ct) =>
            await service.GetReportAsync(ct)
        ).WithName("GetHealth");
    }
}

public static class HealthTags
{
    public const string Core = "core";
}
