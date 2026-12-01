namespace WebApplicationRestaurant.Domain.Constants;

public static class AppRoles
{
    public const string AdminIS = "adminIS";
    public const string AdminRes = "adminRes";
    public const string Waiter = "waiter";
    public const string Cooker = "cooker";

    public static readonly IReadOnlyList<string> All =
    [
        AdminIS,
        AdminRes,
        Waiter,
        Cooker
    ];
}

public static class AppPolicies
{
    public const string AdminIS = "RequireAdminIS";
    public const string AdminRes = "RequireAdminRes";
    public const string Waiter = "RequireWaiter";
    public const string Cooker = "RequireCooker";
}
