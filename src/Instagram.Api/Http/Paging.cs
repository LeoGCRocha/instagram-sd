using Instagram.Application.Feeds;
using Instagram.Domain;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Instagram.Api.Http;

/// <summary>The <c>cursor</c> and <c>limit</c> query parameters shared by every paged endpoint.</summary>
public static class Paging
{
    public static bool TryParse(string? cursor, int? limit, out FeedCursor? after, out int pageSize, out ValidationProblem? problem)
    {
        after = null;
        pageSize = limit ?? FeedLimits.DefaultPageSize;
        problem = null;

        if (cursor is not null)
        {
            if (!FeedCursor.TryParse(cursor, out var parsed))
            {
                problem = Problems.Invalid(nameof(cursor), "The cursor is not valid.");
                return false;
            }

            after = parsed;
        }

        if (pageSize is < 1 or > FeedLimits.MaxPageSize)
        {
            problem = Problems.Invalid(nameof(limit), $"Must be between 1 and {FeedLimits.MaxPageSize}.");
            return false;
        }

        return true;
    }
}
