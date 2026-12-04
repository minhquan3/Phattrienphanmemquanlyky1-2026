using System.ComponentModel.DataAnnotations;

namespace DemoMVC.Models.Account;

public sealed class ResendConfirmationViewModel
{
    [Required(ErrorMessage = "Email không được để trống.")]
    [EmailAddress(ErrorMessage = "Email không hợp lệ.")]
    [Display(Name = "Email")]
    public string Email { get; set; } = string.Empty;
}
