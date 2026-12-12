using Instagram.Api.Photos;
using Instagram.Application.Follows;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Instagram.Api.Follows;

public static class FollowEndpoints
{
    public static IEndpointRouteBuilder MapFollowEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/users/{id:guid}/follow", FollowAsync);
        app.MapPost("/users/{id:guid}/unfollow", UnfollowAsync);
        return app;
    }

    // 204 for a new follow and for a repeat: the client cannot tell, and does not need to (idempotent).
    private static async Task<Results<NoContent, ProblemHttpResult, ValidationProblem>> FollowAsync(
        Guid id, HttpRequest http, IFollowUser useCase, CancellationToken cancellationToken)
    {
        if (PhotoEndpoints.CurrentUser(http) is not { } followerId)
        {
            return TypedResults.Problem(
                $"Missing or invalid {PhotoEndpoints.UserIdHeader} header.", statusCode: StatusCodes.Status401Unauthorized);
        }

        FollowOutcome outcome;
        try
        {
            outcome = await useCase.ExecuteAsync(followerId, id, cancellationToken);
        }
        catch (ArgumentException e) // domain rule (self-follow): nothing was written
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { [e.ParamName ?? "id"] = [e.Message] });
        }

        return outcome switch
        {
            FollowOutcome.Followed or FollowOutcome.AlreadyFollowing => TypedResults.NoContent(),
            FollowOutcome.UserNotFound => TypedResults.Problem("User not found.", statusCode: StatusCodes.Status404NotFound),
            _ => throw new InvalidOperationException($"Unexpected outcome {outcome}."),
        };
    }

    // 204 whether or not an edge existed (unknown account included): idempotent, nothing to tell the client.
    private static async Task<Results<NoContent, ProblemHttpResult, ValidationProblem>> UnfollowAsync(
        Guid id, HttpRequest http, IUnfollowUser useCase, CancellationToken cancellationToken)
    {
        if (PhotoEndpoints.CurrentUser(http) is not { } followerId)
        {
            return TypedResults.Problem(
                $"Missing or invalid {PhotoEndpoints.UserIdHeader} header.", statusCode: StatusCodes.Status401Unauthorized);
        }

        try
        {
            await useCase.ExecuteAsync(followerId, id, cancellationToken);
        }
        catch (ArgumentException e) // domain rule (self-unfollow): nothing was written
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { [e.ParamName ?? "id"] = [e.Message] });
        }

        return TypedResults.NoContent();
    }
}
