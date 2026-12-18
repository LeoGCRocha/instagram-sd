using Instagram.Api.Feed;
using Instagram.Api.Follows;
using Instagram.Api.Photos;
using Instagram.Api.Users;
using Instagram.Application;
using Instagram.Infrastructure.Aws;
using Instagram.Infrastructure.Caching;
using Instagram.Infrastructure.Persistence;
using Instagram.Infrastructure.Telemetry;
using OpenTelemetry.Trace;

var builder = WebApplication.CreateBuilder(args);
var configuration = builder.Configuration;

builder.AddInstagramTelemetry("instagram-api")
    .WithTracing(tracing => tracing.AddAspNetCoreInstrumentation());

builder.Services
    .AddProblemDetails()
    .AddPersistence(configuration.GetConnectionString("Postgres")
        ?? throw new InvalidOperationException("Missing connection string 'Postgres'."))
    .AddRedis(configuration.GetConnectionString("Redis")
        ?? throw new InvalidOperationException("Missing connection string 'Redis'."))
    .AddFeedPhotoCache()
    .AddPhotoUploadRequests()
    .AddFeedReads()
    .AddPhotoReads()
    .AddFollows()
    .AddUserRegistration()
    .AddS3UploadSigner(configuration);

var app = builder.Build();

app.UseExceptionHandler();

// Hand the trace id back so a client (or a bug report) can find every log line and span of one request.
app.Use(async (context, next) =>
{
    context.Response.OnStarting(() =>
    {
        if (System.Diagnostics.Activity.Current is { } activity)
        {
            context.Response.Headers["X-Trace-Id"] = activity.TraceId.ToString();
        }

        return Task.CompletedTask;
    });
    await next();
});

app.MapGet("/healthz", () => Results.Ok());
app.MapPhotoEndpoints();
app.MapFeedEndpoints();
app.MapFollowEndpoints();
app.MapUserEndpoints();

app.Run();
