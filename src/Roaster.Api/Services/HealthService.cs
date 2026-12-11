/// <summary>
/// Author: Pritom Purkayasta
//  Copyright (c) Pritom Purkayasta All rights reserved.
//  FREE TO USE TO CONNECT THE WORLD
/// </summary>
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Roaster.Contracts.Dtos;

namespace Roaster.Api.Services;

public sealed class HealthService(HealthCheckService healthChecks)
{
    public async Task<ServiceResult<HealthReportDto>> GetReportAsync(CancellationToken ct)
    {
        var report = await healthChecks.CheckHealthAsync(ct);

        var checks = report.Entries
            .Select(e => new HealthCheckDto(
                e.Key,
                e.Value.Status.ToString(),
                e.Value.Description ?? e.Value.Exception?.Message,
                e.Value.Duration.TotalMilliseconds))
            .ToList();

        return ServiceResult<HealthReportDto>.Ok(new HealthReportDto(
            report.Status.ToString(), DateTime.UtcNow, report.TotalDuration.TotalMilliseconds, checks));
    }
}
