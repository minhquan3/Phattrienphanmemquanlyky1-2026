namespace DemoMVC.Configuration;

public sealed class CanonicalOriginOptions
{
    public const string SectionName = "EmailLinks";

    public string CanonicalOrigin { get; set; } = string.Empty;

    public bool TryGetOrigin(bool isProduction, out Uri? origin)
    {
        origin = null;
        if (!Uri.TryCreate(
                CanonicalOrigin,
                UriKind.Absolute,
                out var candidate) ||
            candidate.Scheme != Uri.UriSchemeHttps ||
            candidate.UserInfo.Length != 0 ||
            candidate.Query.Length != 0 ||
            candidate.Fragment.Length != 0 ||
            candidate.AbsolutePath != "/" ||
            candidate.Port is < 1 or > 65535 ||
            (isProduction && candidate.IsLoopback))
        {
            return false;
        }

        origin = candidate;
        return true;
    }

    public const string ValidationMessage =
        "EmailLinks:CanonicalOrigin must be an absolute HTTPS origin without user info, path, query, or fragment; production origins must not use loopback.";
}
