using System.Net;
using HtmlAgilityPack;
using OpenDriverUpdater.Core.Enums;
using OpenDriverUpdater.Core.Interfaces;
using OpenDriverUpdater.Core.Models;

namespace OpenDriverUpdater.Infrastructure.Sources;

/// <summary>
/// Microsoft Update Catalog tabanlı sürücü kaynağı.
/// Phase 1 MVP: HTTP/scraping ile katalog sorgusu.
/// </summary>
public sealed class MicrosoftCatalogSource : IDriverSource
{
    private readonly HttpClient _httpClient;
    private readonly ILoggerService _logger;
    private readonly TimeSpan _requestDelay;
    private readonly TimeSpan _retryBaseDelay;
    private readonly SemaphoreSlim _throttleGate = new(1, 1);
    private DateTime _lastRequestUtc = DateTime.MinValue;

    private const string CatalogBaseUrl = "https://www.catalog.update.microsoft.com/Search.aspx";
    internal const int MaxQueriesPerDevice = 3;
    private const int MaxRetries = 2;

    public SourceType SourceType => SourceType.MicrosoftCatalog;

    public MicrosoftCatalogSource(HttpClient httpClient, ILoggerService logger)
        : this(httpClient, logger, TimeSpan.FromMilliseconds(450), TimeSpan.FromSeconds(1))
    {
    }

    internal MicrosoftCatalogSource(
        HttpClient httpClient,
        ILoggerService logger,
        TimeSpan requestDelay,
        TimeSpan retryBaseDelay)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _requestDelay = requestDelay;
        _retryBaseDelay = retryBaseDelay;
    }

    public async Task<IReadOnlyList<CandidateDriver>> SearchAsync(
        DeviceInfo device, CancellationToken cancellationToken = default)
    {
        // Sorgular en özgülden en genele sıralı: tam donanım kimliği, sonra
        // &REV / &MI / &SUBSYS soyulmuş varyantlar. İlk sonuç veren sorguda dur —
        // daha özgül eşleşme her zaman daha iyi sürücüdür ve Catalog'a
        // gereksiz istek atmayı önler.
        foreach (var query in BuildSearchQueries(device.HardwareIds))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var searchUrl = $"{CatalogBaseUrl}?q={Uri.EscapeDataString(query)}";
                var response = await FetchWithThrottleAndRetryAsync(searchUrl, cancellationToken);

                var parsed = ParseCatalogResponse(response, query);
                if (parsed.Count > 0)
                {
                    _logger.Debug("Microsoft Catalog returned {Count} candidates for {Device} via {HwId}",
                        parsed.Count, device.Name, query);
                    return parsed;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.Error("Microsoft Catalog search failed for HW ID: {HwId}", ex, query);
            }
        }

        _logger.Debug("Microsoft Catalog returned 0 candidates for {Device}", device.Name);
        return Array.Empty<CandidateDriver>();
    }

    private async Task<string> FetchWithThrottleAndRetryAsync(string searchUrl, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            await WaitForRateLimitSlotAsync(cancellationToken);

            using var response = await _httpClient.GetAsync(searchUrl, cancellationToken);
            if (response.IsSuccessStatusCode)
                return await response.Content.ReadAsStringAsync(cancellationToken);

            var isTransient = response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable;
            if (!isTransient || attempt >= MaxRetries)
            {
                response.EnsureSuccessStatusCode();
            }

            var backoff = ResolveBackoffDelay(response, attempt);
            _logger.Warn("Microsoft Catalog returned HTTP {Status}; retrying in {DelayMs} ms (attempt {Attempt}/{MaxRetries})",
                (int)response.StatusCode, (int)backoff.TotalMilliseconds, attempt + 1, MaxRetries);

            if (backoff > TimeSpan.Zero)
                await Task.Delay(backoff, cancellationToken);
        }
    }

    private async Task WaitForRateLimitSlotAsync(CancellationToken cancellationToken)
    {
        if (_requestDelay <= TimeSpan.Zero)
            return;

        await _throttleGate.WaitAsync(cancellationToken);
        try
        {
            if (_lastRequestUtc != DateTime.MinValue)
            {
                var elapsed = DateTime.UtcNow - _lastRequestUtc;
                if (elapsed < _requestDelay)
                    await Task.Delay(_requestDelay - elapsed, cancellationToken);
            }

            _lastRequestUtc = DateTime.UtcNow;
        }
        finally
        {
            _throttleGate.Release();
        }
    }

    private TimeSpan ResolveBackoffDelay(HttpResponseMessage response, int attempt)
    {
        var retryAfter = response.Headers.RetryAfter?.Delta;
        if (retryAfter is { TotalMilliseconds: > 0 })
        {
            var capped = TimeSpan.FromMilliseconds(Math.Min(retryAfter.Value.TotalMilliseconds, 10_000));
            return capped;
        }

        return TimeSpan.FromMilliseconds(_retryBaseDelay.TotalMilliseconds * (1 << attempt));
    }

    /// <summary>
    /// Donanım kimliklerinden arama sorguları üretir: tam kimlik (örnek son eki olmadan),
    /// ardından giderek kısalan varyantlar (&REV, &MI, &SUBSYS soyularak).
    /// Katalog kota/hız sınırını korumak için cihaz başına en fazla 3 sorgu üretir.
    /// </summary>
    internal static IReadOnlyList<string> BuildSearchQueries(IReadOnlyList<string> hardwareIds)
    {
        var queries = new List<string>();

        void Add(string q)
        {
            if (queries.Count >= MaxQueriesPerDevice)
                return;

            if (!string.IsNullOrWhiteSpace(q) &&
                !queries.Contains(q, StringComparer.OrdinalIgnoreCase))
            {
                queries.Add(q);
            }
        }

        foreach (var rawId in hardwareIds)
        {
            if (string.IsNullOrWhiteSpace(rawId))
                continue;

            // CC_ / Class_ / generic USB hub or composite IDs are too broad — skip.
            if (rawId.Contains("&CC_", StringComparison.OrdinalIgnoreCase) ||
                rawId.Contains("\\CC_", StringComparison.OrdinalIgnoreCase) ||
                rawId.Contains("\\Class_", StringComparison.OrdinalIgnoreCase) ||
                rawId.Equals(@"USB\COMPOSITE", StringComparison.OrdinalIgnoreCase) ||
                rawId.StartsWith(@"USB\ROOT_HUB", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // Strip instance suffix if a full PnP DeviceID slipped through (e.g. PCI\VEN_...&DEV_...\3&1158&0)
            var firstSlash = rawId.IndexOf('\\');
            var lastSlash = rawId.LastIndexOf('\\');
            var id = (firstSlash > 0 && lastSlash > firstSlash)
                ? rawId[..lastSlash]
                : rawId;

            Add(id);

            var revIdx = id.IndexOf("&REV_", StringComparison.OrdinalIgnoreCase);
            if (revIdx > 0) Add(id[..revIdx]);

            var miIdx = id.IndexOf("&MI_", StringComparison.OrdinalIgnoreCase);
            if (miIdx > 0)
            {
                var withoutMi = id[..miIdx];
                Add(withoutMi);
                var revBeforeMi = withoutMi.IndexOf("&REV_", StringComparison.OrdinalIgnoreCase);
                if (revBeforeMi > 0) Add(withoutMi[..revBeforeMi]);
            }

            var subsysIdx = id.IndexOf("&SUBSYS_", StringComparison.OrdinalIgnoreCase);
            if (subsysIdx > 0) Add(id[..subsysIdx]);
        }

        return queries;
    }

    /// <summary>
    /// Catalog update GUID'inden gerçek indirme URL'sini çözümler.
    /// DownloadDialog.aspx'e POST atar ve yanıttaki dosya URL'lerini ayıklar.
    /// </summary>
    public async Task<string?> ResolveDownloadUrlAsync(
        string updateId, CancellationToken cancellationToken = default)
    {
        const string dialogUrl = "https://www.catalog.update.microsoft.com/DownloadDialog.aspx";

        // The dialog endpoint expects a form field "updateIDs" containing a JSON array.
        var payload = $"[{{\"size\":0,\"languages\":\"\",\"uidInfo\":\"{updateId}\",\"updateID\":\"{updateId}\"}}]";
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["updateIDs"] = payload,
        });

        try
        {
            using var response = await _httpClient.PostAsync(dialogUrl, content, cancellationToken);
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            // Response is JS containing lines like:
            //   downloadInformation[0].files[0].url = 'https://catalog.s.download.windowsupdate.com/...cab';
            var match = System.Text.RegularExpressions.Regex.Match(
                body, @"https?://[^'""\s]+\.(?:cab|msu|exe)",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            if (match.Success)
            {
                _logger.Debug("Resolved download URL for update {UpdateId}", updateId);
                return match.Value;
            }

            _logger.Warn("No download URL found in Catalog dialog response for {UpdateId}", updateId);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.Error("Download URL resolution failed for update {UpdateId}", ex, updateId);
            return null;
        }
    }

    private List<CandidateDriver> ParseCatalogResponse(string html, string searchQuery)
    {
        var drivers = new List<CandidateDriver>();

        var doc = new HtmlDocument();
        doc.LoadHtml(html);

        // "We did not find any results" page has no results table.
        var table = doc.GetElementbyId("ctl00_catalogBody_updateMatches");
        if (table is null)
            return drivers;

        var rows = table.SelectNodes(".//tr[@id]");
        if (rows is null)
            return drivers;

        foreach (var row in rows)
        {
            if (row.Id == "headerRow")
                continue;

            var cells = row.SelectNodes("./td");
            if (cells is null || cells.Count < 7)
                continue;

            // Title cell contains <a id="{updateGuid}_link">Title</a>.
            var titleLink = cells[1].SelectSingleNode(".//a[contains(@id, '_link')]");
            if (titleLink is null)
                continue;

            var updateId = titleLink.Id.Replace("_link", "").Trim();
            var title = HtmlEntity.DeEntitize(titleLink.InnerText).Trim();
            var products = HtmlEntity.DeEntitize(cells[2].InnerText).Trim();
            var classification = HtmlEntity.DeEntitize(cells[3].InnerText).Trim();
            var lastUpdatedText = cells[4].InnerText.Trim();
            var version = cells[5].InnerText.Trim();

            // Catalog'un Version sütunu sürücüler için çoğunlukla "n/a" —
            // gerçek sürüm başlıkta yer alır ("Intel - System - 10.1.18836.8283").
            if (version.Equals("n/a", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(version))
            {
                var titleVersion = System.Text.RegularExpressions.Regex.Match(
                    title, @"\d+(?:\.\d+){1,3}\s*$");
                if (titleVersion.Success)
                    version = titleVersion.Value.Trim();
            }

            // Only driver updates — the Catalog can also return security
            // updates etc. for broad queries.
            if (!classification.Contains("Driver", StringComparison.OrdinalIgnoreCase))
                continue;

            // Size cell: first span is display text ("24.4 MB"), a hidden
            // second span holds the exact byte count.
            long sizeBytes = 0;
            var sizeSpans = cells[6].SelectNodes(".//span");
            if (sizeSpans is { Count: >= 2 })
                long.TryParse(sizeSpans[1].InnerText.Trim(), out sizeBytes);

            DateTime.TryParse(lastUpdatedText,
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None,
                out var lastUpdated);

            drivers.Add(new CandidateDriver
            {
                Title = title,
                Version = version,
                ReleaseDate = lastUpdated == default ? null : lastUpdated,
                Provider = products,
                SourceType = SourceType.MicrosoftCatalog,
                SourceReference = updateId,
                SizeBytes = sizeBytes > 0 ? sizeBytes : null,
                SourceReportsSigned = true,
                MatchBasis = HardwareIdMatchBasis.QueryOnly,
                SupportedHardwareIds = new[] { searchQuery },
            });
        }

        return drivers;
    }
}