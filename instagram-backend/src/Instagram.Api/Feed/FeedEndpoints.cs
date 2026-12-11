using Instagram.Application.Feeds;
using Instagram.Api.Photos;
using Instagram.Domain;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Instagram.Api.Feed;

public sealed record FeedItemResponse(Guid PhotoId, Guid OwnerId, string Title, string? Description, DateTimeOffset CreatedAt);

/// <param name="NextCursor">Opaque; send it back as <c>?cursor=</c>. Null when there is nothing older.</param>
public sealed record FeedResponse(IReadOnlyList<FeedItemResponse> Items, string? NextCursor);

public static class FeedEndpoints
{
    public static IEndpointRouteBuilder MapFeedEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/feed", GetAsync);
        return app;
    }

    private static async Task<Results<Ok<FeedResponse>, ProblemHttpResult, ValidationProblem>> GetAsync(
        string? cursor,
        int? limit,
        HttpRequest http,
        IGetFeed useCase,
        CancellationToken cancellationToken)
    {
        if (PhotoEndpoints.CurrentUser(http) is not { } userId)
        {
            return TypedResults.Problem(
                $"Missing or invalid {PhotoEndpoints.UserIdHeader} header.", statusCode: StatusCodes.Status401Unauthorized);
        }

        FeedCursor? after = null;
        if (cursor is not null)
        {
            if (!FeedCursor.TryParse(cursor, out var parsed))
            {
                return Invalid(nameof(cursor), "The cursor is not valid.");
            }

            after = parsed;
        }

        var pageSize = limit ?? FeedLimits.DefaultPageSize;
        if (pageSize is < 1 or > FeedLimits.MaxPageSize)
        {
            return Invalid(nameof(limit), $"Must be between 1 and {FeedLimits.MaxPageSize}.");
        }

        var page = await useCase.ExecuteAsync(new GetFeedQuery(userId, after, pageSize), cancellationToken);

        return TypedResults.Ok(new FeedResponse(
            [.. page.Items.Select(i => new FeedItemResponse(i.PhotoId, i.OwnerId, i.Title, i.Description, i.CreatedAt))],
            page.Next?.Encode()));
    }

    private static ValidationProblem Invalid(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });
}
