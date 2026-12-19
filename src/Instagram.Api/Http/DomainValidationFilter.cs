namespace Instagram.Api.Http;

/// <summary>
/// Domain factories and use cases reject invalid input with <see cref="ArgumentException"/> BEFORE anything is written.
/// This filter turns that into a 400 validation problem naming the offending parameter, so endpoints need no try/catch.
/// </summary>
public sealed class DomainValidationFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        try
        {
            return await next(context);
        }
        catch (ArgumentException e)
        {
            return Problems.Invalid(e.ParamName ?? "request", e.Message);
        }
    }
}
