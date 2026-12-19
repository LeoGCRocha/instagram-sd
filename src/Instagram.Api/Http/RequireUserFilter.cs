namespace Instagram.Api.Http;

/// <summary>Answers 401 when the identity header is missing or not a guid; otherwise the endpoint reads <see cref="CurrentUser.UserId"/>.</summary>
public sealed class RequireUserFilter : IEndpointFilter
{
    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        return CurrentUser.TryRead(context.HttpContext, out _)
            ? next(context)
            : ValueTask.FromResult<object?>(Results.Problem(
                $"Missing or invalid {CurrentUser.HeaderName} header.", statusCode: StatusCodes.Status401Unauthorized));
    }
}
