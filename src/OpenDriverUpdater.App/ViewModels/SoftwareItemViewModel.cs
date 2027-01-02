using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenDriverUpdater.Core.Models;

namespace OpenDriverUpdater.App.ViewModels;

/// <summary>
/// One tile on the Software page: an installed app, its update status and its Update button.
/// </summary>
public partial class SoftwareItemViewModel : ObservableObject
{
    public InstalledApp App { get; }

    public SoftwareItemViewModel(InstalledApp app)
    {
        App = app;
    }

    /// <summary>True once "Check for Updates" has run.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdateStatus), nameof(NeedsUpdate), nameof(CanUpdate), nameof(UpdateStatusText), nameof(UpdateStatusBrush), nameof(UpdateStatusTooltip))]
    [NotifyCanExecuteChangedFor(nameof(UpdateCommand))]
    private bool _isChecked;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUpdate))]
    [NotifyCanExecuteChangedFor(nameof(UpdateCommand))]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsUpdate), nameof(CanUpdate), nameof(UpdateStatusText), nameof(UpdateStatusBrush), nameof(UpdateStatusTooltip))]
    [NotifyCanExecuteChangedFor(nameof(UpdateCommand))]
    private bool _isCompleted;

    [ObservableProperty]
    private bool _hasError;

    /// <summary>Set while "Update All" runs, so this tile's own Update button can't start a parallel update.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUpdate))]
    [NotifyCanExecuteChangedFor(nameof(UpdateCommand))]
    private bool _isLocked;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    private string _status = string.Empty;

    /// <summary>Raised when an update on this tile starts or finishes.</summary>
    public event EventHandler? BusyChanged;

    public bool HasUpdateStatus => IsChecked;
    public bool HasStatus => !string.IsNullOrEmpty(Status);

    /// <summary>Checked, a newer version exists, and it hasn't been installed yet.</summary>
    public bool NeedsUpdate => IsChecked && App?.HasUpdate == true && !IsCompleted;

    public bool CanUpdate => NeedsUpdate && App?.IsTracked == true && !IsBusy && !IsLocked;

    public string SourceText => App?.InventoryOnly == true ? "Registry" : App?.IsTracked == true ? App.Source! : "—";

    public string DisplayId => App.InventoryOnly ? "Registry entry" : App.Id;

    public string UpdateStatusText
    {
        get
        {
            if (!IsChecked) return string.Empty;
            // App might be null during initialization or disposal
            if (App is null) return "Not tracked";
            if (App.InventoryOnly) return "Update unknown";
            if (IsCompleted) return "Up to date";
            if (App.HasUpdate) return "Needs updating";
            if (App.IsTracked) return "Up to date";
            if (WingetTextUtil.IsMicrosoftMsix(App.Id)) return "Windows / Store";
            if (WingetTextUtil.IsThirdPartyMsix(App.Id)) return "MSIX";
            return "Not tracked";
        }
    }

    public string UpdateStatusBrush => UpdateStatusText switch
    {
        "Needs updating" => "WarningBrush",
        "Up to date" => "SuccessBrush",
        _ => "TextBrush",
    };

    public string UpdateStatusTooltip => UpdateStatusText switch
    {
        "Windows / Store" => "Windows or Microsoft Store package — updated through Microsoft Store or Windows Update.",
        "MSIX" => "Third-party MSIX package not matched to a winget source.",
        "Not tracked" => "winget can't match this app to a package source, so it can't tell whether a newer version exists.",
        "Update unknown" => "Registry inventory only. No verified update source or installation operation is available.",
        _ => UpdateStatusText,
    };

    partial void OnIsBusyChanged(bool value) => BusyChanged?.Invoke(this, EventArgs.Empty);

    private bool CanRunUpdate() => CanUpdate;

    [RelayCommand(CanExecute = nameof(CanRunUpdate))]
    private async Task UpdateAsync()
    {
        if (App is null) return;

        try
        {
            IsBusy = true;
            HasError = false;
            Status = $"Updating to {App.AvailableVersion}... (installers may open or close the app)";

            var result = await global::OpenDriverUpdater.App.App.SoftwareUpdates.UpdateAsync(App);

            if (result.Success)
            {
                if (!string.IsNullOrWhiteSpace(App.AvailableVersion))
                {
                    App.InstalledVersion = App.AvailableVersion;
                    App.AvailableVersion = null;
                    OnPropertyChanged(nameof(App));
                }
                Status = result.Message;
                IsCompleted = true;
            }
            else
            {
                Status = $"Failed: {result.Message}";
                HasError = true;
            }
        }
        catch (Exception ex)
        {
            Status = $"Failed: {ex.Message}";
            HasError = true;
            global::OpenDriverUpdater.App.App.Logger.Error("Software update failed", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }
}
