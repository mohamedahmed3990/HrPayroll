using System.ComponentModel.DataAnnotations;
using HrPayroll.BLL.Dtos;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace HrPayroll.Web.ViewModels;

public class LoginViewModel
{
    [Required(ErrorMessage = "Err_Required"), EmailAddress(ErrorMessage = "Err_Email")]
    [Display(Name = "Username")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Err_Required"), DataType(DataType.Password)]
    [Display(Name = "Password")]
    public string Password { get; set; } = string.Empty;

    [Display(Name = "RememberMe")]
    public bool RememberMe { get; set; }

    public string? ReturnUrl { get; set; }
}

public class ChangePasswordViewModel
{
    [Required(ErrorMessage = "Err_Required"), DataType(DataType.Password)]
    [Display(Name = "CurrentPassword")]
    public string CurrentPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "Err_Required"), DataType(DataType.Password)]
    [Display(Name = "NewPassword")]
    public string NewPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "Err_Required"), DataType(DataType.Password)]
    [Compare(nameof(NewPassword), ErrorMessage = "Err_PasswordMatch")]
    [Display(Name = "ConfirmPassword")]
    public string ConfirmPassword { get; set; } = string.Empty;
}

public class UserFormViewModel
{
    public string? Id { get; set; }
    public bool IsCreate => string.IsNullOrEmpty(Id);

    [Required(ErrorMessage = "Err_Required"), EmailAddress(ErrorMessage = "Err_Email")]
    [Display(Name = "Email")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Err_Required")]
    [Display(Name = "FullName")]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Err_Required")]
    [Display(Name = "Role")]
    public string Role { get; set; } = string.Empty;

    [Display(Name = "Active")]
    public bool IsActive { get; set; } = true;

    [Display(Name = "LinkedEmployee")]
    public int? EmployeeId { get; set; }

    // Only used on create
    [DataType(DataType.Password)]
    [Display(Name = "Password")]
    public string? Password { get; set; }

    [DataType(DataType.Password)]
    [Compare(nameof(Password), ErrorMessage = "Err_PasswordMatch")]
    [Display(Name = "ConfirmPassword")]
    public string? ConfirmPassword { get; set; }

    public List<SelectListItem> RoleOptions { get; set; } = new();
    public List<SelectListItem> EmployeeOptions { get; set; } = new();

    public UserFormDto ToDto() => new()
    {
        Id = Id, Email = Email, FullName = FullName, Role = Role, IsActive = IsActive,
        EmployeeId = EmployeeId, Password = Password
    };
}

public class ResetPasswordViewModel
{
    public string Id { get; set; } = string.Empty;
    public string UserText { get; set; } = string.Empty;

    [Required(ErrorMessage = "Err_Required"), DataType(DataType.Password)]
    [Display(Name = "NewPassword")]
    public string NewPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "Err_Required"), DataType(DataType.Password)]
    [Compare(nameof(NewPassword), ErrorMessage = "Err_PasswordMatch")]
    [Display(Name = "ConfirmPassword")]
    public string ConfirmPassword { get; set; } = string.Empty;
}
