using System.ComponentModel.DataAnnotations;

namespace DemoMVC.Configuration;

public sealed class EmailOptions : IValidatableObject
{
    public const string SectionName = "Email";

    [Required]
    [EmailAddress]
    public string FromAddress { get; set; } = string.Empty;

    [Required]
    public string FromName { get; set; } = string.Empty;

    [Required]
    public SmtpOptions Smtp { get; set; } = new();

    public IEnumerable<ValidationResult> Validate(
        ValidationContext validationContext)
    {
        if (Smtp is null)
        {
            yield return new ValidationResult(
                "Email SMTP settings are required.",
                [nameof(Smtp)]);
            yield break;
        }

        var smtpResults = new List<ValidationResult>();
        Validator.TryValidateObject(
            Smtp,
            new ValidationContext(Smtp),
            smtpResults,
            validateAllProperties: true);

        foreach (var result in smtpResults)
        {
            yield return result;
        }
    }
}

public sealed class SmtpOptions
{
    [Required]
    public string Host { get; set; } = string.Empty;

    [Range(1, 65535)]
    public int Port { get; set; }

    [Required]
    public string Username { get; set; } = string.Empty;

    [Required]
    public string Password { get; set; } = string.Empty;

    [Required]
    [RegularExpression(
        "^(StartTls|SslOnConnect)$",
        MatchTimeoutInMilliseconds = 1000)]
    public string SecurityMode { get; set; } = string.Empty;
}
