using Instagram.Application.Feeds;
using Instagram.Api.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Instagram.Api.Feed;

public sealed record FeedItemResponse(Guid PhotoId, Guid OwnerId, string Title, string? Description, DateTimeOffset CreatedAt);

/// <param name="NextCursor">Opaque; send it back as <c>?cursor=</c>. Null when there is nothing older.</param>
public sealed record FeedResponse(IReadOnlyList<FeedItemResponse> Items, string? NextCursor);

public static class FeedEndpoints
{
    public static IEndpointRouteBuilder MapFeedEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/feed", GetAsync).AddEndpointFilter<RequireUserFilter>();
        return app;
    }

    private static async Task<Results<Ok<FeedResponse>, ValidationProblem>> GetAsync(
        string? cursor,
        int? limit,
        HttpContext http,
        GetFeed useCase,
        CancellationToken cancellationToken)
    {
        if (!Paging.TryParse(cursor, limit, out var after, out var pageSize, out var problem))
        {
            return problem!;
        }

        var page = await useCase.ExecuteAsync(new GetFeedQuery(http.UserId(), after, pageSize), cancellationToken);

        return TypedResults.Ok(new FeedResponse(
            [.. page.Items.Select(i => new FeedItemResponse(i.PhotoId, i.OwnerId, i.Title, i.Description, i.CreatedAt))],
            page.Next?.Encode()));
    }
}
