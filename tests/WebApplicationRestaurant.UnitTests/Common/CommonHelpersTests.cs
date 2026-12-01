using TUnit.Assertions.Enums;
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
    [Arguments(2, -5, 2, PaginationHelper.DefaultPageSize)]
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
    [Arguments(1, 2, 4, 2, false, true)]
    [Arguments(1, 2, 5, 3, false, true)]
    [Arguments(3, 2, 5, 3, true, false)]
    [Arguments(1, 20, 0, 1, false, false)]
    [Arguments(1, 0, 5, 1, false, false)]
    [Arguments(1, -10, 5, 1, false, false)]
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

    [Test]
    public async Task Result_NotFound_HandlesDefaultAndCustomError()
    {
        var withoutMessage = Result.NotFound();
        var withMessage = Result.NotFound("Запис не знайдено.");

        using (Assert.Multiple())
        {
            await Assert.That(withoutMessage.Status).IsEqualTo(ResultStatus.NotFound);
            await Assert.That(withoutMessage.IsSuccess).IsFalse();
            await Assert.That(withoutMessage.Errors).IsEmpty();

            await Assert.That(withMessage.Status).IsEqualTo(ResultStatus.NotFound);
            await Assert.That(withMessage.IsSuccess).IsFalse();
            await Assert.That(withMessage.Errors).IsEquivalentTo(["Запис не знайдено."], CollectionOrdering.Matching);
        }
    }

    [Test]
    public async Task Result_Forbidden_HandlesDefaultAndCustomError()
    {
        var withoutMessage = Result.Forbidden();
        var withMessage = Result.Forbidden("Доступ заборонено.");

        using (Assert.Multiple())
        {
            await Assert.That(withoutMessage.Status).IsEqualTo(ResultStatus.Forbidden);
            await Assert.That(withoutMessage.IsSuccess).IsFalse();
            await Assert.That(withoutMessage.Errors).IsEmpty();

            await Assert.That(withMessage.Status).IsEqualTo(ResultStatus.Forbidden);
            await Assert.That(withMessage.IsSuccess).IsFalse();
            await Assert.That(withMessage.Errors).IsEquivalentTo(["Доступ заборонено."], CollectionOrdering.Matching);
        }
    }

    [Test]
    public async Task Result_ConflictAndValidationEnumerable_PreserveStatusAndErrors()
    {
        IEnumerable<string> validationMessages = ["Помилка 1", "Помилка 2"];

        var conflict = Result.Conflict("Конфлікт одночасного оновлення.");
        var validation = Result.ValidationError(validationMessages);

        using (Assert.Multiple())
        {
            await Assert.That(conflict.Status).IsEqualTo(ResultStatus.Conflict);
            await Assert.That(conflict.IsSuccess).IsFalse();
            await Assert.That(conflict.Errors).IsEquivalentTo(["Конфлікт одночасного оновлення."], CollectionOrdering.Matching);

            await Assert.That(validation.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(validation.IsSuccess).IsFalse();
            await Assert.That(validation.Errors).IsEquivalentTo(["Помилка 1", "Помилка 2"], CollectionOrdering.Matching);
        }
    }

    [Test]
    public async Task GenericResult_FactoryMethods_SetExpectedStatusValueAndErrors()
    {
        IEnumerable<string> validationMessages = ["Поле А", "Поле Б"];

        var ok = Result<int>.Ok(42);
        var notFoundDefault = Result<int>.NotFound();
        var notFoundCustom = Result<int>.NotFound("Не знайдено");
        var forbiddenDefault = Result<int>.Forbidden();
        var forbiddenCustom = Result<int>.Forbidden("Заборонено");
        var conflict = Result<int>.Conflict("Конфлікт");
        var validationParams = Result<int>.ValidationError("Один");
        var validationEnumerable = Result<int>.ValidationError(validationMessages);

        using (Assert.Multiple())
        {
            await Assert.That(ok.IsSuccess).IsTrue();
            await Assert.That(ok.Value).IsEqualTo(42);
            await Assert.That(ok.Errors).IsEmpty();

            await Assert.That(notFoundDefault.Status).IsEqualTo(ResultStatus.NotFound);
            await Assert.That(notFoundDefault.Value).IsEqualTo(0);
            await Assert.That(notFoundDefault.Errors).IsEmpty();

            await Assert.That(notFoundCustom.Status).IsEqualTo(ResultStatus.NotFound);
            await Assert.That(notFoundCustom.Errors).IsEquivalentTo(["Не знайдено"], CollectionOrdering.Matching);

            await Assert.That(forbiddenDefault.Status).IsEqualTo(ResultStatus.Forbidden);
            await Assert.That(forbiddenDefault.Errors).IsEmpty();

            await Assert.That(forbiddenCustom.Status).IsEqualTo(ResultStatus.Forbidden);
            await Assert.That(forbiddenCustom.Errors).IsEquivalentTo(["Заборонено"], CollectionOrdering.Matching);

            await Assert.That(conflict.Status).IsEqualTo(ResultStatus.Conflict);
            await Assert.That(conflict.Value).IsEqualTo(0);
            await Assert.That(conflict.Errors).IsEquivalentTo(["Конфлікт"], CollectionOrdering.Matching);

            await Assert.That(validationParams.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(validationParams.Errors).IsEquivalentTo(["Один"], CollectionOrdering.Matching);

            await Assert.That(validationEnumerable.Status).IsEqualTo(ResultStatus.ValidationError);
            await Assert.That(validationEnumerable.Errors).IsEquivalentTo(["Поле А", "Поле Б"], CollectionOrdering.Matching);
        }
    }
}
