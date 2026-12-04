using System.Text;
using DemoMVC.Models;
using DemoMVC.Models.Account;
using DemoMVC.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;

namespace DemoMVC.Controllers;

public class AccountController : Controller
{
    private const string UserRole = "User";
    private const string GenericRegistrationError =
        "Không thể tạo tài khoản với thông tin đã cung cấp. Vui lòng kiểm tra lại.";
    private const string GenericLoginError =
        "Không thể đăng nhập. Hãy kiểm tra thông tin, xác nhận email hoặc thử lại sau.";

    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly RoleManager<IdentityRole> _roleManager;
    private readonly IAccountEmailSender _emailSender;
    private readonly ConfirmationEmailResendLimiter _resendLimiter;
    private readonly ILogger<AccountController> _logger;
    private readonly Uri _canonicalOrigin;

    public AccountController(
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        RoleManager<IdentityRole> roleManager,
        IAccountEmailSender emailSender,
        ConfirmationEmailResendLimiter resendLimiter,
        ILogger<AccountController> logger,
        Uri canonicalOrigin)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _roleManager = roleManager;
        _emailSender = emailSender;
        _resendLimiter = resendLimiter;
        _logger = logger;
        _canonicalOrigin = canonicalOrigin;
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult Register()
    {
        return View(new RegisterViewModel());
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult ForgotPassword()
    {
        return View(new ForgotPasswordViewModel());
    }

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ForgotPassword(
        ForgotPasswordViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var email = model.Email.Trim();
        var user = await _userManager.FindByEmailAsync(email);
        if (user is not null &&
            await _userManager.IsEmailConfirmedAsync(user))
        {
            var token = await _userManager.GeneratePasswordResetTokenAsync(user);
            var encodedToken = WebEncoders.Base64UrlEncode(
                Encoding.UTF8.GetBytes(token));
            var passwordResetUrl = BuildCanonicalEmailUrl(
                nameof(ResetPassword),
                new { email, code = encodedToken });

            if (passwordResetUrl is null)
            {
                _logger.LogError(
                    "A password reset URL could not be generated for a password reset request.");
            }
            else
            {
                var deliveryStatus = await _emailSender.SendPasswordResetAsync(
                    email,
                    passwordResetUrl,
                    HttpContext.RequestAborted);
                if (deliveryStatus != AccountEmailDeliveryStatus.Sent)
                {
                    _logger.LogWarning(
                        "Password reset email delivery did not complete.");
                }
            }
        }

        return RedirectToAction(nameof(ForgotPasswordConfirmation));
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult ForgotPasswordConfirmation()
    {
        return View();
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult ResetPassword(string? email, string? code)
    {
        if (string.IsNullOrWhiteSpace(email) ||
            string.IsNullOrWhiteSpace(code))
        {
            return View("ResetPasswordConfirmation", false);
        }

        return View(new ResetPasswordViewModel
        {
            Email = email,
            Code = code
        });
    }

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetPassword(
        ResetPasswordViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        string token;
        try
        {
            token = Encoding.UTF8.GetString(
                WebEncoders.Base64UrlDecode(model.Code));
        }
        catch (FormatException)
        {
            return View("ResetPasswordConfirmation", false);
        }

        var user = await _userManager.FindByEmailAsync(model.Email.Trim());
        if (user is null || !await _userManager.IsEmailConfirmedAsync(user))
        {
            return View("ResetPasswordConfirmation", false);
        }

        var result = await _userManager.ResetPasswordAsync(
            user,
            token,
            model.Password);
        if (result.Succeeded)
        {
            return View("ResetPasswordConfirmation", true);
        }

        if (result.Errors.Any(error => error.Code == "InvalidToken"))
        {
            return View("ResetPasswordConfirmation", false);
        }

        foreach (var error in result.Errors)
        {
            ModelState.AddModelError(nameof(model.Password), error.Description);
        }

        return View(model);
    }

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        if (!await _roleManager.RoleExistsAsync(UserRole))
        {
            _logger.LogError(
                "Public registration is unavailable because the required {Role} role does not exist.",
                UserRole);
            ModelState.AddModelError(
                string.Empty,
                "Đăng ký hiện chưa khả dụng. Vui lòng thử lại sau.");
            return View(model);
        }

        var email = model.Email.Trim();
        if (await _userManager.FindByEmailAsync(email) is not null)
        {
            return View("RegisterConfirmation");
        }

        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = false
        };

        var createResult = await _userManager.CreateAsync(user, model.Password);
        if (!createResult.Succeeded)
        {
            if (createResult.Errors.Any(error =>
                    error.Code is "DuplicateEmail" or "DuplicateUserName"))
            {
                return View("RegisterConfirmation");
            }
            else
            {
                foreach (var error in createResult.Errors)
                {
                    ModelState.AddModelError(nameof(model.Password), error.Description);
                }
            }

            return View(model);
        }

        var roleResult = await _userManager.AddToRoleAsync(user, UserRole);
        if (!roleResult.Succeeded)
        {
            var deleteResult = await _userManager.DeleteAsync(user);
            if (!deleteResult.Succeeded)
            {
                _logger.LogCritical(
                    "A newly registered account could not be assigned the {Role} role or removed.",
                    UserRole);
            }
            else
            {
                _logger.LogError(
                    "A newly registered account could not be assigned the required {Role} role and was removed.",
                    UserRole);
            }

            ModelState.AddModelError(string.Empty, GenericRegistrationError);
            return View(model);
        }

        var token = await _userManager.GenerateEmailConfirmationTokenAsync(user);
        var encodedToken = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
        var confirmationUrl = BuildCanonicalEmailUrl(
            nameof(ConfirmEmail),
            new { userId = user.Id, code = encodedToken });

        if (confirmationUrl is null)
        {
            _logger.LogError("A confirmation URL could not be generated for a new account.");
            return View("RegisterConfirmation");
        }

        var deliveryStatus = await _emailSender.SendConfirmationAsync(
            email,
            confirmationUrl,
            HttpContext.RequestAborted);
        if (deliveryStatus != AccountEmailDeliveryStatus.Sent)
        {
            _logger.LogWarning(
                "Confirmation email delivery did not complete for a newly registered account.");
        }

        return View("RegisterConfirmation");
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult ResendConfirmation()
    {
        return View(new ResendConfirmationViewModel());
    }

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResendConfirmation(
        ResendConfirmationViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var email = model.Email.Trim();
        if (_resendLimiter.TryAcquire(email))
        {
            var user = await _userManager.FindByEmailAsync(email);
            if (user is not null && !await _userManager.IsEmailConfirmedAsync(user))
            {
                var token = await _userManager.GenerateEmailConfirmationTokenAsync(user);
                var encodedToken = WebEncoders.Base64UrlEncode(
                    Encoding.UTF8.GetBytes(token));
                var confirmationUrl = BuildCanonicalEmailUrl(
                    nameof(ConfirmEmail),
                    new { userId = user.Id, code = encodedToken });

                if (confirmationUrl is not null)
                {
                    var deliveryStatus = await _emailSender.SendConfirmationAsync(
                        email,
                        confirmationUrl,
                        HttpContext.RequestAborted);
                    if (deliveryStatus != AccountEmailDeliveryStatus.Sent)
                    {
                        _logger.LogWarning(
                            "Confirmation email resend did not complete.");
                    }
                }
                else
                {
                    _logger.LogError(
                        "A confirmation URL could not be generated for an email resend request.");
                }
            }
        }

        return View("RegisterConfirmation");
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult Login(string? returnUrl = null)
    {
        return View(new LoginViewModel { ReturnUrl = returnUrl });
    }

    private string? BuildCanonicalEmailUrl(
        string actionName,
        object routeValues)
    {
        var relativeUrl = Url.Action(actionName, "Account", routeValues);
        if (relativeUrl is null ||
            !relativeUrl.StartsWith("/", StringComparison.Ordinal) ||
            relativeUrl.StartsWith("//", StringComparison.Ordinal))
        {
            return null;
        }

        return new Uri(_canonicalOrigin, relativeUrl).AbsoluteUri;
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult AccessDenied()
    {
        return View();
    }

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var user = await _userManager.FindByEmailAsync(model.Email.Trim());
        if (user is null)
        {
            ModelState.AddModelError(string.Empty, GenericLoginError);
            return View(model);
        }

        var result = await _signInManager.PasswordSignInAsync(
            user,
            model.Password,
            isPersistent: false,
            lockoutOnFailure: true);

        if (result.Succeeded)
        {
            if (!string.IsNullOrWhiteSpace(model.ReturnUrl) &&
                Url.IsLocalUrl(model.ReturnUrl))
            {
                return LocalRedirect(model.ReturnUrl);
            }

            return RedirectToAction("Index", "Home");
        }

        ModelState.AddModelError(string.Empty, GenericLoginError);
        return View(model);
    }

    [HttpPost]
    [Authorize]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout(string? returnUrl = null)
    {
        await _signInManager.SignOutAsync();

        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            return LocalRedirect(returnUrl);
        }

        return RedirectToAction("Index", "Home");
    }

    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> ConfirmEmail(string? userId, string? code)
    {
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(code))
        {
            return View(false);
        }

        var user = await _userManager.FindByIdAsync(userId);
        if (user is null)
        {
            return View(false);
        }

        string token;
        try
        {
            token = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(code));
        }
        catch (FormatException)
        {
            return View(false);
        }

        var result = await _userManager.ConfirmEmailAsync(user, token);
        return View(result.Succeeded);
    }
}
