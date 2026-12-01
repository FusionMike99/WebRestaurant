using WebApplicationRestaurant.Application.Common;

namespace WebApplicationRestaurant.UnitTests.Common;

public sealed class CommonHelpersTests
{
    private sealed record TagItem(int Id, string Name);

    [Test]
    public async Task CollectionSyncHelper_SyncManyToMany_AddsNewRemovesMissingKeepsExisting()
    {
        var keep = new TagItem(2, "Keep");
        var current = new List<TagItem> { new(1, "Remove"), keep };
        var desired = new List<TagItem> { new(2, "KeepCopy"), new(3, "Add") };

        CollectionSyncHelper.SyncManyToMany(current, desired, x => x.Id);

        using (Assert.Multiple())
        {
            await Assert.That(current).Count().IsEqualTo(2);
            await Assert.That(current).Contains(x => x.Id == 2 && ReferenceEquals(x, keep));
            await Assert.That(current).Contains(x => x.Id == 3);
            await Assert.That(current).DoesNotContain(x => x.Id == 1);
        }
    }

    [Test]
    public async Task CollectionSyncHelper_SyncManyToMany_HandlesEmptyDesired()
    {
        var current = new List<TagItem> { new(1, "A"), new(2, "B") };

        CollectionSyncHelper.SyncManyToMany(current, [], x => x.Id);

        await Assert.That(current).IsEmpty();
    }

    [Test]
    [Arguments(0, 0, 1, PaginationHelper.DefaultPageSize)]
    [Arguments(-5, 500, 1, PaginationHelper.MaxPageSize)]
    [Arguments(3, 15, 3, 15)]
    public async Task PaginationHelper_Normalize_ClampsBounds(int page, int size, int expectedPage, int expectedSize)
    {
        var (normalizedPage, normalizedSize) = PaginationHelper.Normalize(page, size);

        using (Assert.Multiple())
        {
            await Assert.That(normalizedPage).IsEqualTo(expectedPage);
            await Assert.That(normalizedSize).IsEqualTo(expectedSize);
        }
    }

    [Test]
    [Arguments(1, 2, 5, 3, false, true)]
    [Arguments(3, 2, 5, 3, true, false)]
    [Arguments(1, 20, 0, 1, false, false)]
    public async Task PagedResult_ComputesTotalPagesAndNavigationFlags(
        int page,
        int pageSize,
        int totalCount,
        int expectedTotalPages,
        bool expectedHasPrevious,
        bool expectedHasNext)
    {
        var result = new PagedResult<int>([], Page: page, PageSize: pageSize, TotalCount: totalCount);

        using (Assert.Multiple())
        {
            await Assert.That(result.TotalPages).IsEqualTo(expectedTotalPages);
            await Assert.That(result.HasPreviousPage).IsEqualTo(expectedHasPrevious);
            await Assert.That(result.HasNextPage).IsEqualTo(expectedHasNext);
        }
    }
}
