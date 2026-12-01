using Microsoft.AspNetCore.Mvc.ModelBinding;
using TUnit.Assertions.Enums;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Web.Extensions;

namespace WebApplicationRestaurant.UnitTests.Web;

public sealed class ModelStateResultExtensionsTests
{
    [Test]
    public async Task AddResultErrors_SuccessResults_LeaveModelStateValidAndEmpty()
    {
        var modelState = new ModelStateDictionary();

        modelState.AddResultErrors(Result.Ok());
        modelState.AddResultErrors(Result<int>.Ok(42));

        using (Assert.Multiple())
        {
            await Assert.That(modelState.IsValid).IsTrue();
            await Assert.That(modelState.ErrorCount).IsEqualTo(0);
        }
    }

    [Test]
    public async Task AddResultErrors_FailuresWithoutMessages_LeaveModelStateValid()
    {
        var modelState = new ModelStateDictionary();

        modelState.AddResultErrors(Result.NotFound());
        modelState.AddResultErrors(Result.Forbidden());

        using (Assert.Multiple())
        {
            await Assert.That(modelState.IsValid).IsTrue();
            await Assert.That(modelState.ErrorCount).IsEqualTo(0);
        }
    }

    [Test]
    public async Task AddResultErrors_SingleErrorResult_AddsModelLevelErrorUnderEmptyKey()
    {
        var modelState = new ModelStateDictionary();

        modelState.AddResultErrors(Result.Conflict("Конфлікт версій."));

        var entry = modelState[string.Empty];
        await Assert.That(entry).IsNotNull();
        using (Assert.Multiple())
        {
            await Assert.That(modelState.IsValid).IsFalse();
            await Assert.That(entry!.Errors.Select(e => e.ErrorMessage).ToArray())
                .IsEquivalentTo(["Конфлікт версій."], CollectionOrdering.Matching);
        }
    }

    [Test]
    public async Task AddResultErrors_MultipleValidationErrors_AddsAllErrorsInOrderForResultAndGenericResult()
    {
        var modelState = new ModelStateDictionary();

        modelState.AddResultErrors(Result.ValidationError(["Помилка 1", "Помилка 2"]));
        modelState.AddResultErrors(Result<string>.ValidationError(["Помилка 3"]));

        var entry = modelState[string.Empty];
        await Assert.That(entry).IsNotNull();
        using (Assert.Multiple())
        {
            await Assert.That(modelState.IsValid).IsFalse();
            await Assert.That(modelState.ErrorCount).IsEqualTo(3);
            await Assert.That(entry!.Errors.Select(e => e.ErrorMessage).ToArray())
                .IsEquivalentTo(["Помилка 1", "Помилка 2", "Помилка 3"], CollectionOrdering.Matching);
        }
    }

    [Test]
    public async Task AddResultErrors_WithExistingFieldError_PreservesFieldErrorAndAppendsModelErrors()
    {
        var modelState = new ModelStateDictionary();
        modelState.AddModelError("Name", "Поле обов'язкове.");

        modelState.AddResultErrors(Result.Forbidden("Доступ заборонено."));

        using (Assert.Multiple())
        {
            await Assert.That(modelState.IsValid).IsFalse();
            await Assert.That(modelState["Name"]!.Errors.Select(e => e.ErrorMessage).ToArray())
                .IsEquivalentTo(["Поле обов'язкове."], CollectionOrdering.Matching);
            await Assert.That(modelState[string.Empty]!.Errors.Select(e => e.ErrorMessage).ToArray())
                .IsEquivalentTo(["Доступ заборонено."], CollectionOrdering.Matching);
        }
    }
}
