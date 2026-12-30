using System.ComponentModel.DataAnnotations;

namespace WebApplicationRestaurant.Application.DTOs;

public sealed record UserListItemDto(
    string Id,
    string UserName,
    string Email,
    string Name,
    string Surname,
    IReadOnlyList<string> Roles,
    bool IsLockedOut = false,
    bool IsActive = true);

public sealed record WaiterOptionDto(string Id, string FullName);

public sealed class CreateUserDto
{
    [Required(ErrorMessage = "Логін є обов'язковим.")]
    [StringLength(64, MinimumLength = 3, ErrorMessage = "Логін має містити від 3 до 64 символів.")]
    [Display(Name = "Логін")]
    public string UserName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Email є обов'язковим.")]
    [StringLength(256, ErrorMessage = "Довжина email не може перевищувати 256 символів.")]
    [EmailAddress(ErrorMessage = "Некоректна адреса електронної пошти.")]
    [Display(Name = "Email")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Пароль є обов'язковим.")]
    [StringLength(100, MinimumLength = 8, ErrorMessage = "Пароль має містити щонайменше 8 символів.")]
    [DataType(DataType.Password)]
    [Display(Name = "Пароль")]
    public string Password { get; set; } = string.Empty;

    [Required(ErrorMessage = "Ім'я є обов'язковим.")]
    [StringLength(100, MinimumLength = 1, ErrorMessage = "Довжина імені має бути від 1 до 100 символів.")]
    [Display(Name = "Ім'я")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "Прізвище є обов'язковим.")]
    [StringLength(100, MinimumLength = 1, ErrorMessage = "Довжина прізвища має бути від 1 до 100 символів.")]
    [Display(Name = "Прізвище")]
    public string Surname { get; set; } = string.Empty;
}

public sealed class UserEditDto
{
    [Required]
    public string Id { get; set; } = string.Empty;

    public string? ConcurrencyStamp { get; set; }

    [Required(ErrorMessage = "Логін є обов'язковим.")]
    [StringLength(64, MinimumLength = 3, ErrorMessage = "Логін має містити від 3 до 64 символів.")]
    [Display(Name = "Логін")]
    public string UserName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Email є обов'язковим.")]
    [StringLength(256, ErrorMessage = "Довжина email не може перевищувати 256 символів.")]
    [EmailAddress(ErrorMessage = "Некоректна адреса електронної пошти.")]
    [Display(Name = "Email")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Ім'я є обов'язковим.")]
    [StringLength(100, MinimumLength = 1, ErrorMessage = "Довжина імені має бути від 1 до 100 символів.")]
    [Display(Name = "Ім'я")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "Прізвище є обов'язковим.")]
    [StringLength(100, MinimumLength = 1, ErrorMessage = "Довжина прізвища має бути від 1 до 100 символів.")]
    [Display(Name = "Прізвище")]
    public string Surname { get; set; } = string.Empty;
}

public sealed class AdminResetPasswordDto
{
    [Required]
    public string Id { get; set; } = string.Empty;

    public string UserName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Новий пароль є обов'язковим.")]
    [StringLength(100, MinimumLength = 8, ErrorMessage = "Пароль має містити щонайменше 8 символів.")]
    [DataType(DataType.Password)]
    [Display(Name = "Новий пароль")]
    public string NewPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "Підтвердження пароля є обов'язковим.")]
    [Compare(nameof(NewPassword), ErrorMessage = "Паролі не співпадають.")]
    [DataType(DataType.Password)]
    [Display(Name = "Підтвердити пароль")]
    public string ConfirmPassword { get; set; } = string.Empty;
}

public sealed record RoleListItemDto(string Id, string Name);

public sealed class CreateRoleDto
{
    [Required(ErrorMessage = "Назва ролі є обов'язковою.")]
    [StringLength(64, MinimumLength = 2, ErrorMessage = "Назва ролі має містити від 2 до 64 символів.")]
    [Display(Name = "Нова роль")]
    public string Name { get; set; } = string.Empty;
}

public sealed class UserRolesEditDto
{
    public string UserId { get; set; } = string.Empty;
    public string? ConcurrencyStamp { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string UserEmail { get; set; } = string.Empty;
    public IReadOnlyList<string> AllRoles { get; set; } = [];
    public List<string> SelectedRoles { get; set; } = [];
}
