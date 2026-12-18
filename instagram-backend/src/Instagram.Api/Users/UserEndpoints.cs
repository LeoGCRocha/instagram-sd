using Instagram.Application.Users;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Instagram.Api.Users;

public sealed record CreateUserBody(string Name, string Email);

public sealed record UserResponse(Guid Id, string Name, string Email);

public static class UserEndpoints
{
    public static IEndpointRouteBuilder MapUserEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/users", CreateAsync);
        return app;
    }

    private static async Task<Results<Created<UserResponse>, ProblemHttpResult, ValidationProblem>> CreateAsync(
        CreateUserBody body, IRegisterUser useCase, CancellationToken cancellationToken)
    {
        try
        {
            var user = await useCase.ExecuteAsync(body.Name, body.Email, cancellationToken);

            return user is null
                ? TypedResults.Problem("A user with this email already exists.", statusCode: StatusCodes.Status409Conflict)
                : TypedResults.Created($"/users/{user.Id}", new UserResponse(user.Id, user.Name, user.Email));
        }
        catch (ArgumentException e) // domain validation (User.Create): nothing was written
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { [e.ParamName ?? "request"] = [e.Message] });
        }
    }
}
