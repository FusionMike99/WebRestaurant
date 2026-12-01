using Microsoft.Extensions.Logging.Abstractions;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.DTOs;
using WebApplicationRestaurant.Application.Services.Catalog;
using WebApplicationRestaurant.Domain.Entities;
using WebApplicationRestaurant.UnitTests.TestInfrastructure;

namespace WebApplicationRestaurant.UnitTests.Services;

[ClassDataSource<SqliteTestDb>(Shared = SharedType.None)]
public sealed class IngredientServiceTests(SqliteTestDb db)
{
    private IngredientService CreateService() =>
        new(db.Context, NullLogger<IngredientService>.Instance);

    private async Task<IngredientUnit> SeedUnitAsync()
    {
        var unit = new IngredientUnit { Name = "кілограм" };
        db.Context.IngredientUnits.Add(unit);
        await db.Context.SaveChangesAsync();
        return unit;
    }

    [Test]
    public async Task CreateAsync_RejectsNegativeCount()
    {
        var unit = await SeedUnitAsync();
        var service = CreateService();

        var result = await service.CreateAsync(new IngredientEditDto
        {
            Name = "Борошно",
            Count = -1m,
            DeliveryDate = new DateOnly(2026, 11, 25),
            IngredientUnitId = unit.Id
        });

        await Assert.That(result.Status).IsEqualTo(ResultStatus.ValidationError);
    }

    [Test]
    public async Task CreateAsync_CreatesValidIngredientAndRejectsCaseInsensitiveDuplicate()
    {
        var unit = await SeedUnitAsync();
        var service = CreateService();

        var created = await service.CreateAsync(new IngredientEditDto
        {
            Name = "Борошно",
            Count = 12.5m,
            DeliveryDate = new DateOnly(2026, 11, 25),
            IngredientUnitId = unit.Id
        });
        var duplicate = await service.CreateAsync(new IngredientEditDto
        {
            Name = "борошно",
            Count = 3m,
            DeliveryDate = new DateOnly(2026, 11, 26),
            IngredientUnitId = unit.Id
        });

        using (Assert.Multiple())
        {
            await Assert.That(created.IsSuccess).IsTrue();
            await Assert.That(duplicate.Status).IsEqualTo(ResultStatus.ValidationError);
        }
    }
}
