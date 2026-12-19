using Instagram.Api.Http;
using Instagram.Application.Follows;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Instagram.Api.Follows;

public static class FollowEndpoints
{
    public static IEndpointRouteBuilder MapFollowEndpoints(this IEndpointRouteBuilder app)
    {
        var follows = app.MapGroup("/users/{id:guid}")
            .AddEndpointFilter<RequireUserFilter>()
            .AddEndpointFilter<DomainValidationFilter>();

        follows.MapPost("/follow", FollowAsync);
        follows.MapPost("/unfollow", UnfollowAsync);
        return app;
    }

    // 204 for a new follow and for a repeat: the client cannot tell, and does not need to (idempotent).
    private static async Task<Results<NoContent, ProblemHttpResult>> FollowAsync(
        Guid id, HttpContext http, FollowUser useCase, CancellationToken cancellationToken)
    {
        var outcome = await useCase.ExecuteAsync(http.UserId(), id, cancellationToken);

        return outcome switch
        {
            FollowOutcome.Followed or FollowOutcome.AlreadyFollowing => TypedResults.NoContent(),
            FollowOutcome.UserNotFound => TypedResults.Problem("User not found.", statusCode: StatusCodes.Status404NotFound),
            _ => throw new InvalidOperationException($"Unexpected outcome {outcome}."),
        };
    }

    // 204 whether or not an edge existed (unknown account included): idempotent, nothing to tell the client.
    private static async Task<NoContent> UnfollowAsync(
        Guid id, HttpContext http, UnfollowUser useCase, CancellationToken cancellationToken)
    {
        await useCase.ExecuteAsync(http.UserId(), id, cancellationToken);

        return TypedResults.NoContent();
    }
}
