using Instagram.Domain;

namespace Instagram.Domain.Tests;

/// <summary>FeedMerge: merging windows into one ordered page, and when a merged page can be trusted.</summary>
public sealed class FeedMergeTests
{
    private static FeedEntry E(int n) => new(Guid.CreateVersion7(), n);

    private static IReadOnlyList<FeedEntry> Newest(params FeedEntry[] e) => [.. e.OrderByDescending(x => x.Score).ThenByDescending(x => x.PhotoId)];

    [Fact]
    public void Merges_sources_newest_first_and_cuts_at_the_limit()
    {
        var a = Newest(E(9), E(5), E(1));
        var b = Newest(E(8), E(4));

        var page = FeedMerge.Page([a, b], after: null, limit: 4);

        Assert.Equal([9L, 8, 5, 4], page.Select(x => x.Score));
    }

    [Fact]
    public void The_same_photo_in_two_sources_appears_once()
    {
        var shared = E(7);

        var page = FeedMerge.Page([Newest(shared, E(3)), Newest(shared)], after: null, limit: 10);

        Assert.Equal(2, page.Count);
        Assert.Single(page, x => x.PhotoId == shared.PhotoId);
    }

    [Fact]
    public void Only_entries_strictly_older_than_the_cursor_are_returned()
    {
        var seen = E(5);
        var page = FeedMerge.Page([Newest(E(9), seen, E(2))], FeedCursor.After(seen), limit: 10);

        Assert.Equal([2L], page.Select(x => x.Score));
    }

    [Fact]
    public void Entries_with_equal_scores_are_ordered_and_cut_by_photo_id()
    {
        var first = new FeedEntry(Guid.Parse("00000000-0000-0000-0000-000000000009"), 5);
        var second = new FeedEntry(Guid.Parse("00000000-0000-0000-0000-000000000001"), 5);

        var page1 = FeedMerge.Page([Newest(second, first)], after: null, limit: 1);
        var page2 = FeedMerge.Page([Newest(second, first)], FeedCursor.After(page1[0]), limit: 1);

        Assert.Equal(first, page1[0]);
        Assert.Equal(second, page2[0]);
    }

    [Fact]
    public void Empty_sources_and_zero_candidates_give_an_empty_page()
    {
        Assert.Empty(FeedMerge.Page([], after: null, limit: 10));
        Assert.Empty(FeedMerge.Page([[], []], after: null, limit: 10));
    }

    [Fact]
    public void A_page_is_complete_when_no_window_hides_older_photos()
    {
        Assert.True(FeedMerge.IsComplete([E(9)], limit: 3, floors: []));
    }

    [Fact]
    public void A_short_page_is_not_complete_while_a_full_window_was_read_to_its_end()
    {
        var floor = FeedCursor.After(E(5));

        Assert.False(FeedMerge.IsComplete([E(9), E(7)], limit: 3, floors: [floor]));
    }

    [Fact]
    public void A_full_page_is_complete_when_its_last_entry_is_not_older_than_every_floor()
    {
        var floor = FeedCursor.After(E(5));

        Assert.True(FeedMerge.IsComplete([E(9), E(7), E(6)], limit: 3, floors: [floor]));
    }

    [Fact]
    public void A_full_page_that_reaches_below_a_floor_is_not_complete()
    {
        // The window ends at 5, so a photo scored 4.5 could exist in Postgres yet be missing from the merge, which
        // already holds three entries because another source filled the page below the floor.
        var floor = FeedCursor.After(E(5));

        Assert.False(FeedMerge.IsComplete([E(9), E(4), E(3)], limit: 3, floors: [floor]));
    }

    [Fact]
    public void A_floor_that_is_unknown_never_completes_the_page()
    {
        Assert.False(FeedMerge.IsComplete([E(9), E(8), E(7)], limit: 3, floors: [null]));
    }
}
