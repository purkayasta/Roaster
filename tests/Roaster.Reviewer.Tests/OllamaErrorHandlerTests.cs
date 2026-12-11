/// <summary>
/// Author: Pritom Purkayasta
//  Copyright (c) Pritom Purkayasta All rights reserved.
//  FREE TO USE TO CONNECT THE WORLD
/// </summary>
using System.Net;
using System.Text;
using FluentAssertions;
using Roaster.Reviewer.Services;

namespace Roaster.Reviewer.Tests;

public sealed class OllamaErrorHandlerTests
{
    private static HttpClient Client(HttpStatusCode status, string body) =>
        new(new OllamaErrorHandler { InnerHandler = new StubHandler(status, body) })
        {
            BaseAddress = new Uri("http://ollama:11434/")
        };

    [Fact]
    public async Task ErrorBody_IsKeptInTheException()
    {
        var client = Client(HttpStatusCode.NotFound, """{"error":"model 'x:7b' not found"}""");

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync("api/chat"));

        ex.StatusCode.Should().Be(HttpStatusCode.NotFound);
        ex.Message.Should().Be("Ollama returned 404 Not Found: model 'x:7b' not found");
    }

    [Fact]
    public async Task NonJsonBody_IsUsedAsIs()
    {
        var client = Client(HttpStatusCode.BadGateway, "upstream exploded");

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync("api/chat"));

        ex.Message.Should().Contain("upstream exploded");
    }

    [Fact]
    public async Task Success_PassesThrough()
    {
        var response = await Client(HttpStatusCode.OK, "{}").GetAsync("api/chat");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
    }
}
