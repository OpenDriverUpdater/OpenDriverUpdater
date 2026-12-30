using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenDriverUpdater.Core.Interfaces;
using System.Diagnostics;

namespace OpenDriverUpdater.App.ViewModels;

public partial class SettingsViewModel : ObservableObject
{
    [ObservableProperty] private bool _microsoftCatalogEnabled = true;
    [ObservableProperty] private bool _intelEnabled = true;
    [ObservableProperty] private bool _amdEnabled = true;
    [ObservableProperty] private bool _nvidiaEnabled = true;

    /// <summary>
    /// Discord Rich Presence (varlık durumu) etkin mi?
    /// Varsayılan kapalı; kullanıcının seçimi ui.json içinde saklanır.
    /// </summary>
    [ObservableProperty]
    private bool _discordRpcEnabled;

    [ObservableProperty]
    private bool _onlineContentEnabled = true;

    [ObservableProperty]
    private string _theme = "Midnight";

    [ObservableProperty]
    private string _updateStatus = "Not checked yet";

    [ObservableProperty]
    private string? _latestReleaseUrl;

    public IReadOnlyList<string> Themes => App.Themes;

    public SettingsViewModel()
    {
        // Uygulama başlangıcındaki durumu yansıt.
        _discordRpcEnabled = App.UiSettings.DiscordPresenceEnabled;
        _onlineContentEnabled = App.UiSettings.OnlineContentEnabled;
        _theme = App.UiSettings.Theme;
        OnPropertyChanged(nameof(DiscordRpcEnabled));
    }

    partial void OnDiscordRpcEnabledChanged(bool value)
    {
        if (!value) App.DiscordPresence.ClearPresence();
        App.DiscordPresence.IsEnabled = value;
        App.UiSettings.DiscordPresenceEnabled = value;
        App.UiSettings.Save();
    }

    partial void OnOnlineContentEnabledChanged(bool value)
    {
        App.UiSettings.OnlineContentEnabled = value;
        App.UiSettings.Save();
    }

    partial void OnThemeChanged(string value)
    {
        if (!App.IsSupportedTheme(value)) return;
        App.UiSettings.Theme = value;
        App.ApplyTheme(value);
        App.UiSettings.Save();
    }

    [RelayCommand]
    private async Task CheckForAppUpdateAsync()
    {
        UpdateStatus = "Checking the latest release…";
        try
        {
            var release = await App.AppUpdates.GetLatestReleaseAsync();
            if (release is null)
            {
                UpdateStatus = "Could not reach the update server.";
                return;
            }

            var asset = release.Assets.FirstOrDefault(a => a.Name.EndsWith("-win-x64-setup.exe", StringComparison.OrdinalIgnoreCase))
                ?? release.Assets.FirstOrDefault(a => a.Name.EndsWith("-win-x64-portable.zip", StringComparison.OrdinalIgnoreCase))
                ?? release.Assets.FirstOrDefault(a => a.Name.EndsWith("win-x64.exe", StringComparison.OrdinalIgnoreCase))
                ?? release.Assets.FirstOrDefault(a => a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                ?? release.Assets.FirstOrDefault(a => a.Name.Contains("Windows", StringComparison.OrdinalIgnoreCase) && a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
            LatestReleaseUrl = asset?.DownloadUrl;
            UpdateStatus = IsNewerVersion(release.Version, AppInfo.Version)
                ? $"New version available: {release.Version}."
                : $"You are up to date ({AppInfo.Version}).";
            OpenLatestUpdateCommand.NotifyCanExecuteChanged();
        }
        catch (Exception ex)
        {
            UpdateStatus = "Update check failed.";
            App.Logger.Error("OpenDriverUpdater update check failed", ex);
        }
    }

    private bool CanOpenLatestUpdate() => !string.IsNullOrWhiteSpace(LatestReleaseUrl);

    private static bool IsNewerVersion(string candidate, string current)
    {
        static Version Parse(string value)
        {
            var clean = value.Trim().TrimStart('v');
            var dash = clean.IndexOf('-');
            if (dash >= 0) clean = clean[..dash];
            return Version.TryParse(clean, out var version) ? version : new Version(0, 0);
        }

        return Parse(candidate) > Parse(current);
    }

    [RelayCommand(CanExecute = nameof(CanOpenLatestUpdate))]
    private void OpenLatestUpdate()
    {
        if (string.IsNullOrWhiteSpace(LatestReleaseUrl)) return;
        Process.Start(new ProcessStartInfo(LatestReleaseUrl) { UseShellExecute = true });
    }

    [RelayCommand]
    private async Task ClearCacheAsync()
    {
        try
        {
            await App.MetadataStore.ClearCacheAsync();
            App.Logger.Info("Cache cleared from settings");
        }
        catch (Exception ex)
        {
            App.Logger.Error("Cache clear failed", ex);
        }
    }
}
