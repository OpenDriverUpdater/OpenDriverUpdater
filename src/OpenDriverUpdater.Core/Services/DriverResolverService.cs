using System.Collections.Concurrent;
using OpenDriverUpdater.Core.Enums;
using OpenDriverUpdater.Core.Interfaces;
using OpenDriverUpdater.Core.Models;

namespace OpenDriverUpdater.Core.Services;

public enum DeviceCheckOutcome
{
    Skipped,
    NoCandidates,
    UntrustedOnly,
    UpToDate,
    UpdateAvailable
}

/// <summary>
/// Birden fazla kaynaktan sürücü toplar, karşılaştırır ve en iyi adayı belirler.
/// </summary>
public sealed class DriverResolverService : IDriverResolver
{
    private readonly IEnumerable<IDriverSource> _sources;
    private readonly IVersionComparer _versionComparer;
    private readonly ITrustEvaluator _trustEvaluator;
    private readonly ILoggerService _logger;
    private readonly ConcurrentDictionary<string, DeviceCheckOutcome> _lastOutcomes = new(StringComparer.OrdinalIgnoreCase);

    public DriverResolverService(
        IEnumerable<IDriverSource> sources,
        IVersionComparer versionComparer,
        ITrustEvaluator trustEvaluator,
        ILoggerService logger)
    {
        _sources = sources ?? throw new ArgumentNullException(nameof(sources));
        _versionComparer = versionComparer ?? throw new ArgumentNullException(nameof(versionComparer));
        _trustEvaluator = trustEvaluator ?? throw new ArgumentNullException(nameof(trustEvaluator));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public DeviceCheckOutcome? GetLastOutcome(string deviceId) =>
        _lastOutcomes.TryGetValue(deviceId, out var outcome) ? outcome : null;

    // Sadece gerçek donanım aygıtları güncellenebilir — sanal/yazılım aygıtları
    // (ACPI, ROOT, SWD, STORAGE, BTHLE vb.) sürücü güncellemesi almaz ve
    // Catalog'un serbest metin araması bunlar için yanlış eşleşmeler döndürür.
    private static readonly string[] UpdatablePrefixes =
    [
        @"PCI\VEN_",
        @"USB\VID_",
        @"HDAUDIO\",
    ];

    private static bool IsUpdatableDevice(DeviceInfo device) =>
        device.HardwareIds.Any(id =>
            UpdatablePrefixes.Any(p => id.StartsWith(p, StringComparison.OrdinalIgnoreCase)));

    private static readonly string[] InboxGenericClassTokens =
    [
        "&CC_0600", @"\CC_0600", // PCI host bridge
        "&CC_0601", @"\CC_0601", // PCI ISA bridge
        "&CC_0604", @"\CC_0604", // PCI-to-PCI bridge (Root / Switch Ports)
        "&CC_0106", @"\CC_0106", // Standard SATA AHCI controller
        "&CC_0108", @"\CC_0108", // Standard NVM Express controller
        "&CC_0C03", @"\CC_0C03", // Standard USB xHCI / Host controller
        @"USB\COMPOSITE",
        @"USB\ROOT_HUB",
        @"USB\CLASS_09", // Generic USB Hub
        @"USB\CLASS_08", // USB Mass Storage
    ];

    private static readonly string[] InboxGenericNameFallbacks =
    [
        "Generic USB Hub",
        "Generic SuperSpeed USB Hub",
        "USB Composite Device",
        "USB Mass Storage Device",
        "PCI Express Root Port",
        "PCI Express Downstream Switch Port",
        "PCI Express Upstream Switch Port",
        "PCI standard host CPU bridge",
        "PCI standard ISA bridge",
    ];

    /// <summary>
    /// Identifies Microsoft inbox generic infrastructure devices (PCI bridges,
    /// generic USB hubs/composite/storage) using provider + hardware/compatible
    /// class codes (locale-independent), with English names only as fallback.
    /// </summary>
    public static bool IsInboxGenericDevice(DeviceInfo device)
    {
        if (!string.Equals(device.InstalledProvider?.Trim(), "Microsoft", StringComparison.OrdinalIgnoreCase))
            return false;

        var allIds = device.HardwareIds.Concat(device.CompatibleIds);
        if (allIds.Any(id => InboxGenericClassTokens.Any(tok =>
                id.Contains(tok, StringComparison.OrdinalIgnoreCase))))
        {
            return true;
        }

        return InboxGenericNameFallbacks.Any(name =>
            string.Equals(device.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase));
    }

    // WMI bazı aygıtlar için sürüm bildirmez. Bu iki durumu ayırmak gerekir:
    //   (a) hiç sürücü yok  → aday sürücü önerilmeli
    //   (b) sürücü var ama sürümü bildirilmemiş → karşılaştırılamaz, önerilmemeli
    // Ayrım için sağlayıcı/tarih alanları kullanılır: sürücüsüz aygıtta
    // hiçbiri dolu değildir.
    private static bool HasNoDriverInstalled(DeviceInfo device) =>
        string.IsNullOrWhiteSpace(device.InstalledDriverVersion) &&
        string.IsNullOrWhiteSpace(device.InstalledProvider) &&
        device.InstalledDriverDate is null;

    public async Task<IReadOnlyList<UpdateRecommendation>> ResolveAsync(
        IReadOnlyList<DeviceInfo> devices,
        CancellationToken cancellationToken = default)
    {
        var recommendations = new List<UpdateRecommendation>();
        _lastOutcomes.Clear();

        foreach (var device in devices)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!IsUpdatableDevice(device) || IsInboxGenericDevice(device))
            {
                _logger.Debug("Skipping non-updatable or inbox generic device {Device}", device.Name);
                _lastOutcomes[device.Id] = DeviceCheckOutcome.Skipped;
                continue;
            }

            _logger.Info("Resolving drivers for {DeviceName} ({DeviceId})", device.Name, device.Id);

            var allCandidates = new List<CandidateDriver>();

            foreach (var source in _sources)
            {
                try
                {
                    var candidates = await source.SearchAsync(device, cancellationToken);
                    allCandidates.AddRange(candidates);
                    _logger.Debug("Source {Source} returned {Count} candidates for {Device}",
                        source.SourceType, candidates.Count, device.Name);
                }
                catch (Exception ex)
                {
                    _logger.Error("Source {Source} failed for {Device}", ex, source.SourceType, device.Name);
                }
            }

            if (allCandidates.Count == 0)
            {
                _logger.Debug("No candidates found for {Device}", device.Name);
                _lastOutcomes[device.Id] = DeviceCheckOutcome.NoCandidates;
                continue;
            }

            var (best, hadOnlyUntrusted) = SelectBestCandidate(device, allCandidates);
            if (best is not null)
            {
                recommendations.Add(best);
                _lastOutcomes[device.Id] = DeviceCheckOutcome.UpdateAvailable;
            }
            else
            {
                _lastOutcomes[device.Id] = hadOnlyUntrusted
                    ? DeviceCheckOutcome.UntrustedOnly
                    : DeviceCheckOutcome.UpToDate;
            }
        }

        return recommendations;
    }

    private (UpdateRecommendation? Recommendation, bool HadOnlyUntrusted) SelectBestCandidate(
        DeviceInfo device, List<CandidateDriver> candidates)
    {
        // Kabul edilebilir tüm adayları topla, güven puanı + sürüm + tarihe göre sırala:
        // en iyisi öneri olur, kalanlar indirme çözümlemesi başarısız olursa
        // denenecek yedeklerdir (Catalog'da aynı sürücünün indirilebilir ve
        // indirilemez kopyaları bir arada bulunabiliyor).
        var acceptable = new List<(CandidateDriver Candidate, TrustScore Trust, string? Delta)>();
        var anyNewerRejectedByTrust = false;

        foreach (var candidate in candidates)
        {
            var noDriver = HasNoDriverInstalled(device);

            string? delta;
            if (noDriver)
            {
                delta = "No driver installed";
            }
            else
            {
                var versionResult = _versionComparer.Compare(device.InstalledDriverVersion, candidate.Version);
                if (!versionResult.IsNewer)
                    continue;

                // Prevent cross-branch version downgrades (e.g. 2017 Audigy Fx 6.0.103.34 over 2022 Z SE 6.0.102.78)
                if (device.InstalledDriverDate.HasValue &&
                    candidate.ReleaseDate.HasValue &&
                    candidate.ReleaseDate.Value.Date < device.InstalledDriverDate.Value.Date.AddDays(-7))
                {
                    _logger.Debug(
                        "Rejecting candidate {Candidate} ({CandidateDate:yyyy-MM-dd}) for {Device}: older than installed driver ({InstalledDate:yyyy-MM-dd})",
                        candidate.Title, candidate.ReleaseDate.Value, device.Name, device.InstalledDriverDate.Value);
                    continue;
                }

                delta = versionResult.Delta;
            }

            var trust = _trustEvaluator.Evaluate(candidate, device);
            if (trust.Level <= TrustLevel.Untrusted)
            {
                anyNewerRejectedByTrust = true;
                continue;
            }

            acceptable.Add((candidate, trust, delta));
        }

        if (acceptable.Count == 0)
            return (null, anyNewerRejectedByTrust);

        // Sıralama kriterleri: Güven puanı > Sürüm > Yayın tarihi.
        // Güven puanı aynı olduğunda sürüm daha yeni olan öne çıkar.
        // Sürüm de eşit olduğunca ise yayın tarihi daha yeni olan öncelikli.
        var ordered = acceptable
            .OrderByDescending(a => a.Trust.Points)
            .ThenByDescending(a => ParseVersionOrDefault(a.Candidate.Version))
            .ThenByDescending(a => a.Candidate.ReleaseDate ?? DateTime.MinValue)
            .ToList();

        var best = ordered[0];

        return (new UpdateRecommendation
        {
            DeviceId = device.Id,
            InstalledVersion = device.InstalledDriverVersion,
            CandidateVersion = best.Candidate.Version,
            RecommendationType = ClassifyRecommendation(best.Trust, best.Candidate),
            TrustScore = best.Trust,
            Reason = $"{best.Candidate.SourceType}: {best.Delta}",
            Candidate = best.Candidate,
            Alternates = ordered.Skip(1).Select(a => a.Candidate).ToList()
        }, false);
    }

    private static Version ParseVersionOrDefault(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
            return new Version(0, 0);

        var clean = version.TrimStart('v', 'V').Trim();
        return Version.TryParse(clean, out var parsed) ? parsed : new Version(0, 0);
    }

    private static RecommendationType ClassifyRecommendation(TrustScore trust, CandidateDriver candidate)
    {
        // Verified + stable → recommended (actively managed through catalog)
        if (trust.Level >= TrustLevel.Verified && !candidate.IsBeta)
            return RecommendationType.Recommended;

        // Trusted + stable → optional (available but not top-priority)
        if (trust.Level >= TrustLevel.Trusted && !candidate.IsBeta)
            return RecommendationType.Optional;

        // Untrusted, beta, or blacklisted → critical (requires user attention)
        return RecommendationType.Critical;
    }
}