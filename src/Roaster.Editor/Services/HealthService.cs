/// <summary>
/// Author: Pritom Purkayasta
//  Copyright (c) Pritom Purkayasta All rights reserved.
//  FREE TO USE TO CONNECT THE WORLD
/// </summary>
using Roaster.Editor.Models;

namespace Roaster.Editor.Services;

public sealed class HealthService(HttpClient client)
{
    public async Task<ApiResponse<HealthReportResponse>> GetReportAsync(CancellationToken ct = default)
    {
        var response = await client.GetAsync("/api/health", ct);
        return await ApiResponse<HealthReportResponse>.FromAsync(response);
    }
}
