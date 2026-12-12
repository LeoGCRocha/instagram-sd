using Instagram.Api.Feed;
using Instagram.Api.Follows;
using Instagram.Api.Photos;
using Instagram.Application;
using Instagram.Infrastructure.Aws;
using Instagram.Infrastructure.Caching;
using Instagram.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);
var configuration = builder.Configuration;

builder.Services
    .AddProblemDetails()
    .AddPersistence(configuration.GetConnectionString("Postgres")
        ?? throw new InvalidOperationException("Missing connection string 'Postgres'."))
    .AddRedis(configuration.GetConnectionString("Redis")
        ?? throw new InvalidOperationException("Missing connection string 'Redis'."))
    .AddFeedPhotoCache()
    .AddPhotoUploadRequests()
    .AddFeedReads()
    .AddFollows()
    .AddS3UploadSigner(configuration);

var app = builder.Build();

app.UseExceptionHandler();
app.MapGet("/healthz", () => Results.Ok());
app.MapPhotoEndpoints();
app.MapFeedEndpoints();
app.MapFollowEndpoints();

app.Run();
