/// <summary>
/// Author: Pritom Purkayasta
//  Copyright (c) Pritom Purkayasta All rights reserved.
//  FREE TO USE TO CONNECT THE WORLD
/// </summary>
using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Roaster.Api.Health;

namespace Roaster.Api.Tests;

public sealed class OllamaHealthCheckTests
{
    private const string TagsJson = """{"models":[{"name":"qwen2.5-coder:3b"},{"name":"llama3:latest"}]}""";

    private static Task<HealthCheckResult> Check(string model, HttpMessageHandler handler)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Ollama:ModelId"] = model })
            .Build();
        var client = new HttpClient(handler) { BaseAddress = new Uri("http://ollama:11434/") };
        var check = new OllamaHealthCheck(client, config);
        return check.CheckHealthAsync(new HealthCheckContext());
    }

    [Fact]
    public async Task PulledModel_IsHealthy()
    {
        var result = await Check("qwen2.5-coder:3b", new StubHandler(HttpStatusCode.OK, TagsJson));
        result.Status.Should().Be(HealthStatus.Healthy);
    }

    [Fact]
    public async Task ModelWithoutTag_MatchesLatest()
    {
        var result = await Check("llama3", new StubHandler(HttpStatusCode.OK, TagsJson));
        result.Status.Should().Be(HealthStatus.Healthy);
    }

    [Fact]
    public async Task MissingModel_IsUnhealthy_WithPullHint()
    {
        var result = await Check("qwen2.5-coder:7b-instruct-q4_K_M", new StubHandler(HttpStatusCode.OK, TagsJson));
        result.Status.Should().Be(HealthStatus.Unhealthy);
        result.Description.Should().Contain("ollama pull qwen2.5-coder:7b-instruct-q4_K_M");
    }

    [Fact]
    public async Task OllamaDown_IsUnhealthy()
    {
        var result = await Check("qwen2.5-coder:3b", new StubHandler(throws: true));
        result.Status.Should().Be(HealthStatus.Unhealthy);
        result.Description.Should().Contain("Cannot reach Ollama");
    }

    private sealed class StubHandler(HttpStatusCode status = HttpStatusCode.OK, string body = "", bool throws = false)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (throws) throw new HttpRequestException("Connection refused");
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
        }
    }
}
