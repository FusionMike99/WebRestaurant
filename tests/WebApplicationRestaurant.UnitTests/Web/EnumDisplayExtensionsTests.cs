using WebApplicationRestaurant.Domain.Enums;
using WebApplicationRestaurant.Web.Extensions;

namespace WebApplicationRestaurant.UnitTests.Web;

public sealed class EnumDisplayExtensionsTests
{
    [Test]
    [Arguments(DishPreparationStatus.Awaiting, "Очікує", "bg-secondary", "Оновити статус")]
    [Arguments(DishPreparationStatus.Accepted, "Прийнято в роботу", "bg-warning text-dark", "Прийняти страву")]
    [Arguments(DishPreparationStatus.Ready, "Готово", "bg-success", "Страва приготовлена")]
    [Arguments((DishPreparationStatus)99, "99", "bg-light text-dark", "Оновити статус")]
    public async Task DishPreparationStatus_DisplayBadgeAndActionLabel_ReturnExpectedStrings(
        DishPreparationStatus status,
        string expectedDisplay,
        string expectedBadge,
        string expectedActionLabel)
    {
        using (Assert.Multiple())
        {
            await Assert.That(status.ToDisplayName()).IsEqualTo(expectedDisplay);
            await Assert.That(status.ToBadgeClass()).IsEqualTo(expectedBadge);
            await Assert.That(status.ToActionLabel()).IsEqualTo(expectedActionLabel);
        }
    }

    [Test]
    [Arguments(CustomerOrderStatus.Open, "Відкрито", "bg-primary")]
    [Arguments(CustomerOrderStatus.Closed, "Закрито", "bg-success")]
    [Arguments(CustomerOrderStatus.Cancelled, "Скасовано", "bg-danger")]
    [Arguments((CustomerOrderStatus)99, "99", "bg-secondary")]
    public async Task CustomerOrderStatus_DisplayAndBadge_ReturnExpectedStrings(
        CustomerOrderStatus status,
        string expectedDisplay,
        string expectedBadge)
    {
        using (Assert.Multiple())
        {
            await Assert.That(status.ToDisplayName()).IsEqualTo(expectedDisplay);
            await Assert.That(status.ToBadgeClass()).IsEqualTo(expectedBadge);
        }
    }

    [Test]
    [Arguments(IngredientOrderStatus.Open, "Відкрито", "bg-primary")]
    [Arguments(IngredientOrderStatus.Closed, "Закрито", "bg-success")]
    [Arguments((IngredientOrderStatus)99, "99", "bg-secondary")]
    public async Task IngredientOrderStatus_DisplayAndBadge_ReturnExpectedStrings(
        IngredientOrderStatus status,
        string expectedDisplay,
        string expectedBadge)
    {
        using (Assert.Multiple())
        {
            await Assert.That(status.ToDisplayName()).IsEqualTo(expectedDisplay);
            await Assert.That(status.ToBadgeClass()).IsEqualTo(expectedBadge);
        }
    }
}
