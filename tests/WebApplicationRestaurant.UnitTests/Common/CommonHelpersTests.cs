using WebApplicationRestaurant.Application.Common;
using Xunit;

namespace WebApplicationRestaurant.UnitTests.Common;

public sealed class CommonHelpersTests
{
    private sealed record TagItem(int Id, string Name);

    [Fact]
    public void CollectionSyncHelper_SyncManyToMany_AddsNewRemovesMissingKeepsExisting()
    {
        var keep = new TagItem(2, "Keep");
        var current = new List<TagItem> { new(1, "Remove"), keep };
        var desired = new List<TagItem> { new(2, "KeepCopy"), new(3, "Add") };

        CollectionSyncHelper.SyncManyToMany(current, desired, x => x.Id);

        Assert.Equal(2, current.Count);
        Assert.Contains(current, x => x.Id == 2 && ReferenceEquals(x, keep));
        Assert.Contains(current, x => x.Id == 3);
        Assert.DoesNotContain(current, x => x.Id == 1);
    }

    [Fact]
    public void CollectionSyncHelper_SyncManyToMany_HandlesEmptyDesired()
    {
        var current = new List<TagItem> { new(1, "A"), new(2, "B") };

        CollectionSyncHelper.SyncManyToMany(current, [], x => x.Id);

        Assert.Empty(current);
    }

    [Theory]
    [InlineData(0, 0, 1, PaginationHelper.DefaultPageSize)]
    [InlineData(-5, 500, 1, PaginationHelper.MaxPageSize)]
    [InlineData(3, 15, 3, 15)]
    public void PaginationHelper_Normalize_ClampsBounds(int page, int size, int expectedPage, int expectedSize)
    {
        var (normalizedPage, normalizedSize) = PaginationHelper.Normalize(page, size);

        Assert.Equal(expectedPage, normalizedPage);
        Assert.Equal(expectedSize, normalizedSize);
    }

    [Fact]
    public void PagedResult_ComputesTotalPagesAndNavigationFlags()
    {
        var page1 = new PagedResult<int>([1, 2], Page: 1, PageSize: 2, TotalCount: 5);
        Assert.Equal(3, page1.TotalPages);
        Assert.False(page1.HasPreviousPage);
        Assert.True(page1.HasNextPage);

        var page3 = new PagedResult<int>([5], Page: 3, PageSize: 2, TotalCount: 5);
        Assert.True(page3.HasPreviousPage);
        Assert.False(page3.HasNextPage);

        var empty = new PagedResult<int>([], Page: 1, PageSize: 20, TotalCount: 0);
        Assert.Equal(1, empty.TotalPages);
        Assert.False(empty.HasPreviousPage);
        Assert.False(empty.HasNextPage);
    }
}
