/// <summary>
/// Author: Pritom Purkayasta
//  Copyright (c) Pritom Purkayasta All rights reserved.
//  FREE TO USE TO CONNECT THE WORLD
/// </summary>
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Roaster.Consumer.Processors;
using Roaster.Consumer.Services;
using Roaster.Data.Context;
using Roaster.Reviewer;
using Roaster.Reviewer.Models;
using Roaster.Reviewer.Options;
using Serilog;
using Serilog.Templates;
using Serilog.Templates.Themes;

// SubmissionId and CorrelationId come from LogContext and only show when they are set.
const string LogTemplate =
    "[{@t:HH:mm:ss} {@l:u3}] " +
    "{#if SubmissionId is not null}[sub {SubmissionId}] {#end}" +
    "{#if CorrelationId is not null}[corr {CorrelationId}] {#end}" +
    "{@m}\n{@x}";

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddSerilog((ctx, cfg) => cfg
    .ReadFrom.Configuration(builder.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console(new ExpressionTemplate(LogTemplate, theme: TemplateTheme.Literate)));

builder.Services.AddDbContext<RoasterDbContext>(opts =>
    opts.UseNpgsql(builder.Configuration.GetConnectionString("Postgres")));

builder.Services.Configure<OllamaOptions>(builder.Configuration.GetSection("Ollama"));
builder.Services.AddAiReviewer();

builder.Services.AddScoped<CodeReviewService>();
builder.Services.AddScoped<ThreadReplyService>();

builder.Services.AddMassTransit(x =>
{
    x.AddConsumer<ReviewProcessor>();
    x.AddConsumer<ReplyProcessor>();

    x.UsingRabbitMq((ctx, cfg) =>
    {
        cfg.Host(builder.Configuration["RabbitMQ:Uri"]);

        cfg.ReceiveEndpoint("code-submitted", e =>
        {
            e.PrefetchCount = 1;
            e.ConcurrentMessageLimit = 1;
            e.UseMessageRetry(r =>
            {
                r.Exponential(ReviewProcessor.RetryLimit,
                    TimeSpan.FromSeconds(10),
                    TimeSpan.FromSeconds(120),
                    TimeSpan.FromSeconds(10));
                // A missing model or a bad request fails the same way every time.
                r.Ignore<AiServiceException>(ex => !ex.IsTransient);
            });
            e.ConfigureConsumer<ReviewProcessor>(ctx);
        });

        cfg.ReceiveEndpoint("user-thread-reply", e =>
        {
            e.ConfigureConsumer<ReplyProcessor>(ctx);
            e.UseMessageRetry(r =>
            {
                r.Intervals(ReplyProcessor.RetryIntervals);
                r.Ignore<AiServiceException>(ex => !ex.IsTransient);
            });
        });
    });
});

await builder.Build().RunAsync();
