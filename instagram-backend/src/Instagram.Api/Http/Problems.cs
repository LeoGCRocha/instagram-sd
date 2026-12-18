using Microsoft.AspNetCore.Http.HttpResults;

namespace Instagram.Api.Http;

public static class Problems
{
    public static ValidationProblem Invalid(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });
}
