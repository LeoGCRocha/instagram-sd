using Instagram.Application.Photos.Upload;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Instagram.Api.Photos;

public sealed record CreatePhotoBody(string Title, string? Description, string ContentType, long SizeBytes);

/// <summary>Tells the client exactly how to send the bytes: the signed Content-Type must be repeated on the PUT.</summary>
public sealed record CreatePhotoResponse(
    Guid PhotoId, Uri UploadUrl, string UploadMethod, IReadOnlyDictionary<string, string> UploadHeaders, DateTimeOffset ExpiresAt);

public static class PhotoEndpoints
{
    public const string IdempotencyKeyHeader = "Idempotency-Key";

    /// <summary>TEMPORARY identity until auth exists. Replace <see cref="CurrentUser"/> only; the endpoint stays.</summary>
    public const string UserIdHeader = "X-User-Id";

    public static IEndpointRouteBuilder MapPhotoEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/photos", CreateAsync);
        return app;
    }

    private static async Task<Results<Created<CreatePhotoResponse>, Ok<CreatePhotoResponse>, ProblemHttpResult, ValidationProblem>> CreateAsync(
        CreatePhotoBody body,
        [FromHeader(Name = IdempotencyKeyHeader)] string? idempotencyKey,
        HttpRequest http,
        IRequestPhotoUpload useCase,
        CancellationToken cancellationToken)
    {
        if (CurrentUser(http) is not { } ownerId)
        {
            return TypedResults.Problem($"Missing or invalid {UserIdHeader} header.", statusCode: StatusCodes.Status401Unauthorized);
        }

        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return Invalid(IdempotencyKeyHeader, "The header is required: retries must send the same key.");
        }

        RequestPhotoUploadResult result;
        try
        {
            result = await useCase.ExecuteAsync(
                new RequestPhotoUploadCommand(ownerId, idempotencyKey, body.Title, body.Description, body.ContentType, body.SizeBytes),
                cancellationToken);
        }
        catch (ArgumentException e) // domain validation (Photo.Create, PhotoUploadRequest.Create): nothing was written
        {
            return Invalid(e.ParamName ?? "request", e.Message);
        }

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

    internal static Guid? CurrentUser(HttpRequest http) =>
        Guid.TryParse(http.Headers[UserIdHeader], out var id) && id != Guid.Empty ? id : null;

    private static ValidationProblem Invalid(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

    // Replayed and Created carry the same body; the signed Content-Type is the one the photo was created with.
    private static CreatePhotoResponse Response(RequestPhotoUploadResult result, CreatePhotoBody body) =>
        new(result.PhotoId!.Value, result.Upload!.Url, "PUT",
            new Dictionary<string, string> { ["Content-Type"] = body.ContentType.ToLowerInvariant() },
            result.Upload.ExpiresAt);
}
