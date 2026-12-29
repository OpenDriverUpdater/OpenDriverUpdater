using System.Security.Cryptography;
using System.Text.Json;
using OpenDriverUpdater.Core.Interfaces;
using OpenDriverUpdater.Core.Models;

namespace OpenDriverUpdater.Infrastructure.Networking;

public sealed class GitHubUpdateService : IGitHubUpdateService
{
    private readonly HttpClient _httpClient;
    private readonly ILoggerService _logger;
    // The Worker endpoint is our update server. It normalizes GitHub release data
    // and gives the desktop app one stable URL even if the hosting layout changes.
    private const string UpdateServerUrl = "https://odu.crty-dev.com/api/releases/latest";
    private const string GitHubApiUrl = "https://api.github.com/repos/OpenDriverUpdater/OpenDriverUpdater/releases/latest";

    public GitHubUpdateService(HttpClient httpClient, ILoggerService logger)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        
        // GitHub API requires a User-Agent
        if (!_httpClient.DefaultRequestHeaders.Contains("User-Agent"))
        {
            _httpClient.DefaultRequestHeaders.Add("User-Agent", "OpenDriverUpdater-App");
        }
    }

    public async Task<ReleaseInfo?> GetLatestReleaseAsync(CancellationToken ct = default)
    {
        try
        {
            _logger.Info("Checking for updates from GitHub...");
            var response = await _httpClient.GetAsync(UpdateServerUrl, ct);
            if (!response.IsSuccessStatusCode)
            {
                _logger.Warn("Update server returned {Status}; falling back to GitHub", response.StatusCode);
                response.Dispose();
                response = await _httpClient.GetAsync(GitHubApiUrl, ct);
            }
            response.EnsureSuccessStatusCode();

            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            var root = doc.RootElement;

            var version = root.GetProperty("tag_name").GetString() ?? "unknown";
            var notes = root.GetProperty("body").GetString() ?? "";
            
            var assets = new List<ReleaseAsset>();
            foreach (var assetNode in root.GetProperty("assets").EnumerateArray())
            {
                var name = assetNode.GetProperty("name").GetString() ?? "";
                var url = assetNode.GetProperty("browser_download_url").GetString() ?? "";
                var size = assetNode.GetProperty("size").GetInt64();
                
                var expectedSha256 = ExtractSha256FromNotes(notes, name);

                assets.Add(new ReleaseAsset(name, url, size, expectedSha256));
            }

            return new ReleaseInfo(version, notes, assets);
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to check for updates", ex);
            return null;
        }
    }

    public async Task<bool> DownloadAndVerifyAsync(ReleaseAsset asset, string destinationPath, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        try
        {
            _logger.Info("Downloading update: {Name} ({Size} bytes)", asset.Name, asset.Size);
            
            using var response = await _httpClient.GetAsync(asset.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();

            var totalBytes = response.Content.Headers.ContentLength ?? asset.Size;
            using var source = await response.Content.ReadAsStreamAsync(ct);
            using var destination = File.Create(destinationPath);

            var buffer = new byte[81920];
            long totalRead = 0;
            int bytesRead;

            while ((bytesRead = await source.ReadAsync(buffer, 0, buffer.Length, ct)) > 0)
            {
                await destination.WriteAsync(buffer.AsMemory(0, bytesRead), ct);
                totalRead += bytesRead;
                progress?.Report((double)totalRead / totalBytes);
            }

            destination.Close();

            // Verify SHA-256 when the release notes provide a checksum.
            if (!string.IsNullOrEmpty(asset.ExpectedSha256))
            {
                _logger.Info("Verifying SHA-256 integrity...");
                var actualSha256 = await CalculateSha256Async(destinationPath, ct);
                if (!string.Equals(actualSha256, asset.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    _logger.Error("SHA-256 verification failed for {Name}. Expected: {Expected}, Actual: {Actual}", null, asset.Name, asset.ExpectedSha256, actualSha256);
                    File.Delete(destinationPath);
                    return false;
                }
                _logger.Info("SHA-256 verification successful.");
            }
            else
            {
                _logger.Warn("No SHA-256 hash provided for verification. Proceeding with caution.");
            }

            return true;
        }
        catch (Exception ex)
        {
            _logger.Error("Update download failed", ex);
            return false;
        }
    }

    private static string? ExtractSha256FromNotes(string notes, string assetName)
    {
        // Supports the workflow's SHA256SUMS.txt-style lines in release notes.
        var lines = notes.Split('\n');
        foreach (var line in lines)
        {
            if (line.Contains(assetName, StringComparison.OrdinalIgnoreCase))
            {
                var match = System.Text.RegularExpressions.Regex.Match(line, @"\b[a-fA-F0-9]{64}\b");
                if (match.Success) return match.Value;
            }
        }
        return null;
    }

    private static async Task<string> CalculateSha256Async(string filePath, CancellationToken ct)
    {
        using var sha256 = SHA256.Create();
        using var stream = File.OpenRead(filePath);
        var hash = await sha256.ComputeHashAsync(stream, ct);
        return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
    }
}
