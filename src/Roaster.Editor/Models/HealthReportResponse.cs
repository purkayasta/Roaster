/// <summary>
/// Author: Pritom Purkayasta
//  Copyright (c) Pritom Purkayasta All rights reserved.
//  FREE TO USE TO CONNECT THE WORLD
/// </summary>
namespace Roaster.Editor.Models;

public sealed record HealthReportResponse
{
    public string Status { get; init; } = string.Empty;
    public DateTime CheckedAt { get; init; }
    public double TotalDurationMs { get; init; }
    public List<HealthCheckResponse> Checks { get; init; } = [];
}

public sealed record HealthCheckResponse
{
    public string Name { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string? Description { get; init; }
    public double DurationMs { get; init; }
}
