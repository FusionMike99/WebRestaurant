using Microsoft.Extensions.DependencyInjection;
using WebApplicationRestaurant.Application.Common;
using WebApplicationRestaurant.Application.Services.Catalog;
using WebApplicationRestaurant.Application.Services.Kitchen;
using WebApplicationRestaurant.Application.Services.MenuPlanning;
using WebApplicationRestaurant.Application.Services.Ordering;
using WebApplicationRestaurant.Application.Services.Procurement;
using WebApplicationRestaurant.Application.Services.Scheduling;
using WebApplicationRestaurant.Application.Services.Tables;
using WebApplicationRestaurant.Domain.Entities;

namespace WebApplicationRestaurant.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services, string? restaurantTimeZoneId = null)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IRestaurantClock>(sp =>
            new RestaurantClock(sp.GetRequiredService<TimeProvider>(), restaurantTimeZoneId));

        services.AddScoped<ILookupService<Category>, LookupService<Category>>();
        services.AddScoped<ILookupService<DishUnit>, LookupService<DishUnit>>();
        services.AddScoped<ILookupService<IngredientUnit>, LookupService<IngredientUnit>>();
        services.AddScoped<IDishService, DishService>();
        services.AddScoped<IIngredientService, IngredientService>();
        services.AddScoped<IMenuPlanService, MenuPlanService>();
        services.AddScoped<IScheduleService, ScheduleService>();
        services.AddScoped<ITableReservationService, TableReservationService>();
        services.AddScoped<ICartService, CartService>();
        services.AddScoped<IOrderService, OrderService>();
        services.AddScoped<IKitchenService, KitchenService>();
        services.AddScoped<IIngredientOrderService, IngredientOrderService>();

        return services;
    }
}
