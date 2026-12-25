using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using OpenDriverUpdater.Core.Models;
using OpenDriverUpdater.Core.Services;

namespace OpenDriverUpdater.App.ViewModels;

/// <summary>
/// One tile on the Devices page: the scanned device plus its update state.
/// </summary>
public partial class DeviceItemViewModel : ObservableObject
{
    public DeviceInfo Device { get; }

    public DeviceItemViewModel(DeviceInfo device)
    {
        Device = device;
    }

    /// <summary>True once "Check for Updates" has run for this device.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpdateStatusText))]
    [NotifyPropertyChangedFor(nameof(UpdateStatusBrush))]
    [NotifyPropertyChangedFor(nameof(UpdateStatusTooltip))]
    [NotifyPropertyChangedFor(nameof(HasUpdateStatus))]
    private bool _isChecked;

    /// <summary>Resolver outcome from the latest check, used to avoid reporting unverified devices as "Up to date".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpdateStatusText))]
    [NotifyPropertyChangedFor(nameof(UpdateStatusBrush))]
    [NotifyPropertyChangedFor(nameof(UpdateStatusTooltip))]
    private DeviceCheckOutcome? _checkOutcome;

    /// <summary>The pending update for this device, or null if no update was recommended.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsUpdate))]
    [NotifyPropertyChangedFor(nameof(UpdateStatusText))]
    [NotifyPropertyChangedFor(nameof(UpdateStatusBrush))]
    [NotifyPropertyChangedFor(nameof(UpdateStatusTooltip))]
    private RecommendationViewModel? _update;

    public bool HasUpdateStatus => IsChecked;

    /// <summary>Raised when an install on this tile starts or finishes.</summary>
    public event EventHandler? BusyChanged;

    /// <summary>An update was found and has not been installed yet.</summary>
    public bool NeedsUpdate => Update is { IsCompleted: false };

    public string UpdateStatusText => !IsChecked
        ? string.Empty
        : Update switch
        {
            null => "No suitable driver found",
            { IsCompleted: true, Status: "Restart Required" } => "Restart required",
            { IsCompleted: true } => "Up to date",
            not null => "Needs updating",
            _ => CheckOutcome switch
            {
                DeviceCheckOutcome.UpToDate => "Up to date",
                DeviceCheckOutcome.Skipped => "Windows Update",
                _ => "Not tracked",
            },
        };

    public string UpdateStatusBrush => UpdateStatusText switch
    {
        "Needs updating" => "WarningBrush",
        "Restart required" => "WarningBrush",
        "Up to date" => "SuccessBrush",
        _ => "TextBrush",
    };

    public string UpdateStatusTooltip => UpdateStatusText switch
    {
        "Windows Update" => "System or inbox Microsoft driver — managed by Windows Update.",
        "Not tracked" => CheckOutcome == DeviceCheckOutcome.UntrustedOnly
            ? "Candidate drivers were found, but none matched this device's exact hardware IDs."
            : "No driver candidates were found for this device in the configured sources, so its update status is unknown.",
        _ => UpdateStatusText,
    };

    partial void OnUpdateChanging(RecommendationViewModel? value)
    {
        if (Update is not null)
            Update.PropertyChanged -= OnUpdatePropertyChanged;
    }

    partial void OnUpdateChanged(RecommendationViewModel? value)
    {
        if (value is not null)
            value.PropertyChanged += OnUpdatePropertyChanged;
    }

    private void OnUpdatePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RecommendationViewModel.IsBusy))
            BusyChanged?.Invoke(this, EventArgs.Empty);

        if (e.PropertyName is nameof(RecommendationViewModel.IsCompleted) or nameof(RecommendationViewModel.Status))
        {
            OnPropertyChanged(nameof(NeedsUpdate));
            OnPropertyChanged(nameof(UpdateStatusText));
            OnPropertyChanged(nameof(UpdateStatusBrush));
            OnPropertyChanged(nameof(UpdateStatusTooltip));
        }
    }
}
