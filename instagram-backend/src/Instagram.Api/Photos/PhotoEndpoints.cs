using Instagram.Api.Feed;
using Instagram.Api.Http;
using Instagram.Application.Photos.Download;
using Instagram.Application.Photos.Search;
using Instagram.Application.Photos.Upload;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Instagram.Api.Photos;

public sealed record CreatePhotoBody(string Title, string? Description, string ContentType, long SizeBytes);

/// <summary>Tells the client exactly how to send the bytes: the signed Content-Type must be repeated on the PUT.</summary>
public sealed record CreatePhotoResponse(
    Guid PhotoId, Uri UploadUrl, string UploadMethod, IReadOnlyDictionary<string, string> UploadHeaders, DateTimeOffset ExpiresAt);

public sealed record DownloadPhotoResponse(Uri Url, DateTimeOffset ExpiresAt);

public static class PhotoEndpoints
{
    public const string IdempotencyKeyHeader = "Idempotency-Key";

    public static IEndpointRouteBuilder MapPhotoEndpoints(this IEndpointRouteBuilder app)
    {
        var photos = app.MapGroup("/photos");

        photos.MapPost("/", CreateAsync).AddEndpointFilter<RequireUserFilter>().AddEndpointFilter<DomainValidationFilter>();

        // Public reads (no identity needed): anyone can search titles and get a short-lived link to an Uploaded photo.
        photos.MapGet("/", SearchAsync).AddEndpointFilter<DomainValidationFilter>();
        photos.MapGet("/{id:guid}/download", DownloadAsync);
        return app;
    }

    private static async Task<Results<Ok<FeedResponse>, ValidationProblem>> SearchAsync(
        string? title, string? cursor, int? limit, SearchPhotos useCase, CancellationToken cancellationToken)
    {
        if (!Paging.TryParse(cursor, limit, out var after, out var pageSize, out var problem))
        {
            return problem!;
        }

        var page = await useCase.ExecuteAsync(title ?? string.Empty, after, pageSize, cancellationToken);

        return TypedResults.Ok(new FeedResponse(
            [.. page.Items.Select(i => new FeedItemResponse(i.PhotoId, i.OwnerId, i.Title, i.Description, i.CreatedAt))],
            page.Next?.Encode()));
    }

    private static async Task<Results<Ok<DownloadPhotoResponse>, ProblemHttpResult>> DownloadAsync(
        Guid id, GetPhotoDownload useCase, CancellationToken cancellationToken)
    {
        var download = await useCase.ExecuteAsync(id, cancellationToken);

        return download is null
            ? TypedResults.Problem("Photo not found.", statusCode: StatusCodes.Status404NotFound)
            : TypedResults.Ok(new DownloadPhotoResponse(download.Url, download.ExpiresAt));
    }

    private static async Task<Results<Created<CreatePhotoResponse>, Ok<CreatePhotoResponse>, ProblemHttpResult, ValidationProblem>> CreateAsync(
        CreatePhotoBody body,
        [FromHeader(Name = IdempotencyKeyHeader)] string? idempotencyKey,
        HttpContext http,
        RequestPhotoUpload useCase,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return Problems.Invalid(IdempotencyKeyHeader, "The header is required: retries must send the same key.");
        }

        var result = await useCase.ExecuteAsync(
            new RequestPhotoUploadCommand(http.UserId(), idempotencyKey, body.Title, body.Description, body.ContentType, body.SizeBytes),
            cancellationToken);

        return result.Outcome switch
        {
            RequestPhotoUploadOutcome.Created => TypedResults.Created($"/photos/{result.PhotoId}", Response(result, body)),
            RequestPhotoUploadOutcome.Replayed => TypedResults.Ok(Response(result, body)),
            RequestPhotoUploadOutcome.OwnerNotFound => TypedResults.Problem("User not found.", statusCode: StatusCodes.Status404NotFound),
            RequestPhotoUploadOutcome.KeyReusedWithDifferentRequest => TypedResults.Problem(
                $"This {IdempotencyKeyHeader} was already used for a different request.",
                statusCode: StatusCodes.Status422UnprocessableEntity),
            _ => throw new InvalidOperationException($"Unexpected outcome {result.Outcome}."),
        };
    }

    // Replayed and Created carry the same body; the signed Content-Type is the one the photo was created with.
    private static CreatePhotoResponse Response(RequestPhotoUploadResult result, CreatePhotoBody body) =>
        new(result.PhotoId!.Value, result.Upload!.Url, "PUT",
            new Dictionary<string, string> { ["Content-Type"] = body.ContentType.ToLowerInvariant() },
            result.Upload.ExpiresAt);
}
