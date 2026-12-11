/// <summary>
/// Author: Pritom Purkayasta
//  Copyright (c) Pritom Purkayasta All rights reserved.
//  FREE TO USE TO CONNECT THE WORLD
/// </summary>
namespace Roaster.Contracts.Dtos;

public sealed record HealthReportDto(
    string Status,
    DateTime CheckedAt,
    double TotalDurationMs,
    IReadOnlyList<HealthCheckDto> Checks
);

public sealed record HealthCheckDto(
    string Name,
    string Status,
    string? Description,
    double DurationMs
);
