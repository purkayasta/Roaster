/// <summary>
/// Author: Pritom Purkayasta
//  Copyright (c) Pritom Purkayasta All rights reserved.
//  FREE TO USE TO CONNECT THE WORLD
/// </summary>
using System.IO.Compression;
using MassTransit;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using Roaster.Api.Endpoints;
using Roaster.Api.Health;
using Roaster.Api.Middleware;
using Roaster.Data.Context;
using Scalar.AspNetCore;
using Serilog;
using Serilog.Templates;
using Serilog.Templates.Themes;

// SubmissionId and CorrelationId come from LogContext and only show when they are set.
const string LogTemplate =
    "[{@t:HH:mm:ss} {@l:u3}] " +
    "{#if SubmissionId is not null}[sub {SubmissionId}] {#end}" +
    "{#if CorrelationId is not null}[corr {CorrelationId}] {#end}" +
    "{@m}\n{@x}";

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((ctx, cfg) => cfg
    .ReadFrom.Configuration(ctx.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console(new ExpressionTemplate(LogTemplate, theme: TemplateTheme.Literate)));

builder.Services.AddDbContext<RoasterDbContext>(opts =>
    opts.UseNpgsql(builder.Configuration.GetConnectionString("Postgres")));

builder.Services.AddCors(opts =>
    opts.AddDefaultPolicy(p =>
        p.WithOrigins(builder.Configuration.GetSection("Cors:Origins").Get<string[]>()!)
         .AllowAnyHeader()
         .AllowAnyMethod()));

builder.Services.AddMassTransit(x =>
    x.UsingRabbitMq((ctx, cfg) =>
    {
        cfg.Host(builder.Configuration["RabbitMQ:Uri"]);
        cfg.ConfigureEndpoints(ctx);
    }));

var amqpUri = builder.Configuration["RabbitMQ:Uri"]!.Replace("rabbitmq://", "amqp://");
builder.Services.AddSingleton(new ConnectionFactory { Uri = new Uri(amqpUri) });

builder.Services.AddHttpClient<OllamaHealthCheck>(client =>
{
    client.BaseAddress = new Uri(builder.Configuration["Ollama:Endpoint"] ?? "http://localhost:11434");
    client.Timeout = TimeSpan.FromSeconds(5);
});

string[] coreTags = [HealthTags.Core];
builder.Services.AddHealthChecks()
    .AddNpgSql(builder.Configuration.GetConnectionString("Postgres")!, name: "postgres", tags: coreTags)
    .AddRabbitMQ(sp => sp.GetRequiredService<ConnectionFactory>().CreateConnectionAsync(), name: "rabbitmq", tags: coreTags)
    .AddCheck<ConsumerHealthCheck>("consumer", timeout: TimeSpan.FromSeconds(5))
    .AddCheck<OllamaHealthCheck>("ollama", timeout: TimeSpan.FromSeconds(5));

builder.Services.AddResponseCompression(opts =>
{
    opts.EnableForHttps = true;
    opts.Providers.Add<BrotliCompressionProvider>();
    opts.Providers.Add<GzipCompressionProvider>();
});
builder.Services.Configure<BrotliCompressionProviderOptions>(opts => opts.Level = CompressionLevel.Fastest);
builder.Services.Configure<GzipCompressionProviderOptions>(opts => opts.Level = CompressionLevel.Fastest);

builder.Services.AddOpenApi();
builder.Services.AddScoped<Roaster.Api.Services.SessionService>();
builder.Services.AddScoped<Roaster.Api.Services.SubmissionService>();
builder.Services.AddScoped<Roaster.Api.Services.ReviewService>();
builder.Services.AddScoped<Roaster.Api.Services.ThreadService>();
builder.Services.AddScoped<Roaster.Api.Services.EventService>();
builder.Services.AddScoped<Roaster.Api.Services.HealthService>();
builder.Services.AddValidation();

var app = builder.Build();
app.UseResponseCompression();
app.UseCors();
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseSerilogRequestLogging();

app.MapScalarApiReference();

app.MapOpenApi();
app.MapSessionEndpoints();
app.MapSubmissionEndpoints();
app.MapReviewEndpoints();
app.MapThreadEndpoints();
app.MapEventEndpoints();
app.MapHealthEndpoints();

await app.RunAsync();

public partial class Program { }
