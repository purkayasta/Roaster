/// <summary>
/// Author: Pritom Purkayasta
//  Copyright (c) Pritom Purkayasta All rights reserved.
//  FREE TO USE TO CONNECT THE WORLD
/// </summary>
using MassTransit;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Moq;
using Roaster.Data.Context;

namespace Roaster.Api.Tests;

public sealed class ApiFactory : WebApplicationFactory<Program>
{
    // One open connection so test-scope writes are visible inside HTTP request scopes
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureServices(services =>
        {
            // Remove the Npgsql DbContext configuration so SQLite is the only provider
            var toRemove = services
                .Where(d => d.ServiceType == typeof(IDbContextOptionsConfiguration<RoasterDbContext>))
                .ToList();
            foreach (var d in toRemove) services.Remove(d);

            services.AddDbContext<RoasterDbContext>(opts => opts.UseSqlite(_connection));

            // Remove the RabbitMQ bus (tries to connect on startup) and replace publisher with no-op mock
            var masstransitServices = services
                .Where(d => d.ServiceType == typeof(IBusControl)
                         || d.ServiceType == typeof(IBus)
                         || d.ServiceType == typeof(IPublishEndpoint))
                .ToList();
            foreach (var d in masstransitServices) services.Remove(d);

            // Remove MassTransit hosted services (prevents RabbitMQ connection attempts)
            var hostedServices = services
                .Where(d => d.ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService)
                         && d.ImplementationType?.Namespace?.StartsWith("MassTransit") == true)
                .ToList();
            foreach (var d in hostedServices) services.Remove(d);

            var mockPublisher = new Mock<IPublishEndpoint>();
            services.AddSingleton(mockPublisher.Object);
            services.AddSingleton<IBus>(_ => new Mock<IBus>().Object);
        });

        builder.UseEnvironment("Development");
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        _connection.Open();
        var host = base.CreateHost(builder);
        using var scope = host.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<RoasterDbContext>().Database.EnsureCreated();
        return host;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) _connection.Dispose();
    }
}
