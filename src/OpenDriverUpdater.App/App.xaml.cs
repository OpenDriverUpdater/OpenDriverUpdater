using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using System.Text.Json;
using OpenDriverUpdater.Core.Interfaces;
using OpenDriverUpdater.Core.Services;
using OpenDriverUpdater.Infrastructure.Hardware;
using OpenDriverUpdater.Infrastructure.Logging;
using OpenDriverUpdater.Infrastructure.Networking;
using OpenDriverUpdater.Infrastructure.Presence;
using OpenDriverUpdater.Infrastructure.Software;
using OpenDriverUpdater.Infrastructure.Sources;
using OpenDriverUpdater.Infrastructure.Storage;

namespace OpenDriverUpdater.App;

public partial class App : Application
{
    private Window? _window;
    private static readonly HttpClient ThemeClient = new() { Timeout = TimeSpan.FromSeconds(8) };

    // ── Services (simple DI — Phase 2'de Microsoft.Extensions.DependencyInjection geçilecek) ──
    public static ILoggerService Logger { get; private set; } = null!;
    public static IHardwareScanner Scanner { get; private set; } = null!;
    public static IDriverResolver Resolver { get; private set; } = null!;
    public static IDownloadManager DownloadManager { get; private set; } = null!;
    public static IInstaller Installer { get; private set; } = null!;
    public static IMetadataStore MetadataStore { get; private set; } = null!;
    public static IReadOnlyList<IDriverSource> DriverSources { get; private set; } = null!;
    public static IDiscordPresence DiscordPresence { get; private set; } = null!;
    public static ISoftwareUpdateService SoftwareUpdates { get; private set; } = null!;
    public static IGitHubUpdateService AppUpdates { get; private set; } = null!;
    public static IRegistryHealthScanner RegistryScanner { get; private set; } = null!;
    // These static values must be initialized before UiSettings.Load() calls
    // IsSupportedTheme during application startup.
    public static readonly IReadOnlyList<string> Themes = ["Midnight", "Snow", "New Year", "Autumn", "Spring", "Summer"];
    public static UiSettings UiSettings { get; private set; } = null!;
    public static string? SiteAnnouncementTitle { get; private set; }
    public static string? SiteAnnouncementBody { get; private set; }

    /// <summary>
    /// Discord Developer Portal Application ID / Client ID.
    /// Bu uygulama kimliği, kullanıcı Discord Rich Presence'ı etkinleştirirse kullanılır.
    /// Gizli değildir; Discord bot/istemci kimliğidir.
    /// </summary>
    private const string DiscordApplicationId = "1568505926086955078";

    public App()
    {
        Environment.SetEnvironmentVariable("MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY", AppContext.BaseDirectory);
        this.InitializeComponent();
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        InitializeServices();
        UiSettings = OpenDriverUpdater.App.UiSettings.Load();
        ApplyTheme(UiSettings.Theme);
        DiscordPresence.IsEnabled = UiSettings.DiscordPresenceEnabled;
        await SyncSiteStateAsync();

        _window = new MainWindow();
        _window.Closed += OnMainWindowClosed;
        _window.Activate();
    }

    private void OnMainWindowClosed(object sender, WindowEventArgs args)
    {
        // Uygulama kapanınca Discord durumunu temizle ve bağlantıyı kapat.
        if (DiscordPresence is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }

    private static void InitializeServices()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var logDir = Path.Combine(appData, "OpenDriverUpdater", "logs");
        var dataDir = Path.Combine(appData, "OpenDriverUpdater", "data");

        Logger = new SerilogLoggerService(logDir);

        var httpClient = new HttpClient();

        var downloadClient = new HttpClient(new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
        })
        {
            Timeout = TimeSpan.FromMinutes(10),
        };

        Scanner = new WmiHardwareScanner(Logger);

        IDriverSource[] sources =
        [
            new MicrosoftCatalogSource(httpClient, Logger),
            new IntelDriverSource(Logger),
            new AmdDriverSource(Logger),
            new NvidiaDriverSource(Logger)
        ];

        DriverSources = sources;

        var versionComparer = new VersionComparerService();
        var trustEvaluator = new TrustEvaluatorService();

        Resolver = new DriverResolverService(sources, versionComparer, trustEvaluator, Logger);
        var dbPath = Path.Combine(dataDir, "metadata.db");
        MetadataStore = new OpenDriverUpdater.Infrastructure.Storage.SqliteMetadataStore(dbPath, Logger);
        DownloadManager = new HttpDownloadManager(downloadClient, Logger);
        Installer = new OpenDriverUpdater.Infrastructure.Install.PnpUtilInstaller(Logger);
        SoftwareUpdates = new WindowsSoftwareUpdateService(Logger);
        AppUpdates = new GitHubUpdateService(httpClient, Logger);
        RegistryScanner = new OpenDriverUpdater.Infrastructure.Registry.WindowsRegistryHealthScanner(Logger);

        // Discord Rich Presence: varsayılan kapalı, Settings sayfasından açılır.
        // İsteğe bağlı override: ODU_DISCORD_APP_ID ortam değişkeni.
        var discordAppId = Environment.GetEnvironmentVariable("ODU_DISCORD_APP_ID")
            ?? DiscordApplicationId;
        DiscordPresence = new DiscordPresenceService(discordAppId, enabled: false);
    }

    public static async Task SyncSiteStateAsync()
    {
        if (!UiSettings.OnlineContentEnabled) return;

        try
        {
            using var response = await ThemeClient.GetAsync("https://odu.crty-dev.com/api/site-settings");
            if (response.IsSuccessStatusCode)
            {
                using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
                var theme = CanonicalTheme(document.RootElement.TryGetProperty("theme", out var themeElement)
                    ? themeElement.GetString()
                    : null);
                if (theme is not null && !string.Equals(theme, UiSettings.Theme, StringComparison.Ordinal))
                {
                    UiSettings.Theme = theme;
                    UiSettings.Save();
                    ApplyTheme(theme);
                }
            }

            using var announcementResponse = await ThemeClient.GetAsync("https://odu.crty-dev.com/api/announcements");
            if (announcementResponse.IsSuccessStatusCode)
            {
                using var announcementDocument = JsonDocument.Parse(await announcementResponse.Content.ReadAsStringAsync());
                var announcements = announcementDocument.RootElement.TryGetProperty("announcements", out var list)
                    ? list : default;
                var first = announcements.ValueKind == JsonValueKind.Array && announcements.GetArrayLength() > 0
                    ? announcements[0] : default;
                SiteAnnouncementTitle = first.ValueKind == JsonValueKind.Object && first.TryGetProperty("title", out var title)
                    ? title.GetString() : null;
                SiteAnnouncementBody = first.ValueKind == JsonValueKind.Object && first.TryGetProperty("body", out var body)
                    ? body.GetString() : null;
            }
        }
        catch (Exception ex)
        {
            Logger?.Debug("Could not sync site appearance: {Error}", ex.Message);
        }
    }

    private static string? CanonicalTheme(string? theme) =>
        Themes.FirstOrDefault(t => string.Equals(t, theme, StringComparison.OrdinalIgnoreCase));

    public static bool IsSupportedTheme(string? theme) => CanonicalTheme(theme) is not null;

    public static void ApplyTheme(string? theme)
    {
        var palette = theme switch
        {
            "Snow" => new ThemePalette("#CBE7FF", "#75C8FF", "#0E1B2A", "#1F3A56", "#F2FAFF", "#B5F3D3", "#B7E6FF"),
            "New Year" => new ThemePalette("#11213D", "#2E7DFF", "#74D7FF", "#1B315A", "#EAF6FF", "#6BE3B4", "#FFD166"),
            "Autumn" => new ThemePalette("#281A16", "#C65D2E", "#F0A35B", "#4A2A1D", "#FFE6D1", "#87C98A", "#F4C95D"),
            "Spring" => new ThemePalette("#10231D", "#2EA66F", "#79D9A4", "#174133", "#E6FFF0", "#8FE388", "#F4D35E"),
            "Summer" => new ThemePalette("#0A2028", "#159AAB", "#56D9C4", "#104653", "#E3FFFF", "#81E6A8", "#FFD166"),
            _ => new ThemePalette("#0863D5", "#2C8BCD", "#0D1625", "#0A376C", "#B6D7F0", "#81BA6C", "#35B2CD")
        };

        SetBrushColor("PrimaryBrush", palette.Primary);
        SetBrushColor("AccentBrush", palette.Accent);
        SetBrushColor("SurfaceBrush", palette.Surface);
        SetBrushColor("SurfaceAltBrush", palette.SurfaceAlt);
        SetBrushColor("TextBrush", palette.Text);
        SetBrushColor("SuccessBrush", palette.Success);
        SetBrushColor("WarningBrush", palette.Warning);
    }

    private static void SetBrushColor(string key, string hex)
    {
        if (Current.Resources[key] is SolidColorBrush brush)
            brush.Color = Microsoft.UI.ColorHelper.FromArgb(255, Convert.ToByte(hex[1..3], 16), Convert.ToByte(hex[3..5], 16), Convert.ToByte(hex[5..7], 16));
    }

    private sealed record ThemePalette(string Primary, string Accent, string Surface, string SurfaceAlt, string Text, string Success, string Warning);
}
