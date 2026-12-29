using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media.Imaging;
using OpenDriverUpdater.Core.Models;

namespace OpenDriverUpdater.App.Converters;

/// <summary>Maps known hardware vendors to bundled official Simple Icons SVGs.</summary>
public sealed class VendorLogoConverter : IValueConverter
{
    private static readonly (string[] Names, string Slug, string Color)[] Vendors =
    [
        (new[] { "intel" }, "intel", "0071C5"),
        (new[] { "amd", "advanced micro devices" }, "amd", "ED1C24"),
        (new[] { "nvidia" }, "nvidia", "76B900"),
        (new[] { "microsoft" }, "microsoft", "5E5E5E"),
        (new[] { "qualcomm" }, "qualcomm", "3253DC"),
        (new[] { "realtek" }, "realtek", "C8102E"),
        (new[] { "broadcom" }, "broadcom", "CC092F"),
        (new[] { "mediatek" }, "mediatek", "EC9430"),
        (new[] { "asus" }, "asus", "000000"),
        (new[] { "acer" }, "acer", "83B81A"),
        (new[] { "dell" }, "dell", "007DB8"),
        (new[] { "hewlett-packard", "hp" }, "hp", "0096D6"),
        (new[] { "lenovo" }, "lenovo", "E2231A"),
        (new[] { "gigabyte" }, "gigabyte", "52A535"),
        (new[] { "micro-star", "msi" }, "msi", "FF0000"),
        (new[] { "samsung" }, "samsung", "1428A0"),
        (new[] { "logitech" }, "logitech", "00B8FC"),
        (new[] { "apple" }, "apple", "000000"),
    ];

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not DeviceInfo device)
            return string.Empty;

        var identity = $"{device.Manufacturer} {device.Name}".ToLowerInvariant();
        var vendor = Vendors.FirstOrDefault(v => v.Names.Any(identity.Contains));
        // Use the packaged SVG instead of a remote URL. This keeps vendor
        // logos visible in the offline desktop app and in portable releases.
        return vendor.Slug is null
            ? string.Empty
            : new SvgImageSource { UriSource = new Uri($"ms-appx:///Assets/vendor-icons/{vendor.Slug}.svg") };
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}
