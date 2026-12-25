namespace OpenDriverUpdater.Core.Models;

/// <summary>Helpers for text produced by winget's table output.</summary>
public static class WingetTextUtil
{
    public const char Ellipsis = '…';

    public static bool IsTruncated(string? value) =>
        !string.IsNullOrEmpty(value) &&
        (value.EndsWith(Ellipsis) || value.EndsWith("...", StringComparison.Ordinal));

    /// <summary>Removes winget's trailing truncation marker, leaving the known prefix.</summary>
    public static string StripEllipsis(string value)
    {
        if (value.EndsWith(Ellipsis)) return value[..^1];
        if (value.EndsWith("...", StringComparison.Ordinal)) return value[..^3];
        return value;
    }

    /// <summary>True when a winget ID identifies a Microsoft / Store MSIX package.</summary>
    public static bool IsMicrosoftMsix(string? appId) =>
        !string.IsNullOrWhiteSpace(appId) &&
        appId.StartsWith(@"MSIX\", StringComparison.OrdinalIgnoreCase) &&
        (appId.StartsWith(@"MSIX\Microsoft.", StringComparison.OrdinalIgnoreCase) ||
         appId.StartsWith(@"MSIX\MicrosoftWindows.", StringComparison.OrdinalIgnoreCase) ||
         appId.Contains("_8wekyb3d8bbwe", StringComparison.OrdinalIgnoreCase) ||
         appId.Contains("_cw5n1h2txyewy", StringComparison.OrdinalIgnoreCase));

    /// <summary>True when a winget ID identifies a third-party MSIX package.</summary>
    public static bool IsThirdPartyMsix(string? appId) =>
        !string.IsNullOrWhiteSpace(appId) &&
        appId.StartsWith(@"MSIX\", StringComparison.OrdinalIgnoreCase) &&
        !IsMicrosoftMsix(appId);
}
