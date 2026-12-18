namespace Instagram.Api.Http;

/// <summary>
/// The identity of the caller. Study project: no authentication, the caller names itself in the <c>X-User-Id</c> header
/// (ADR 0008). Real auth would replace <see cref="RequireUserFilter"/> only; endpoints keep reading <see cref="UserId"/>.
/// </summary>
public static class CurrentUser
{
    public const string HeaderName = "X-User-Id";

    private const string ItemKey = "instagram.user-id";

    /// <summary>The caller's id. Only valid on an endpoint that uses <see cref="RequireUserFilter"/>.</summary>
    public static Guid UserId(this HttpContext http) =>
        http.Items[ItemKey] is Guid id ? id : throw new InvalidOperationException("The endpoint does not use RequireUserFilter.");

    internal static bool TryRead(HttpContext http, out Guid id)
    {
        if (Guid.TryParse(http.Request.Headers[HeaderName], out id) && id != Guid.Empty)
        {
            http.Items[ItemKey] = id;
            return true;
        }

        return false;
    }
}
