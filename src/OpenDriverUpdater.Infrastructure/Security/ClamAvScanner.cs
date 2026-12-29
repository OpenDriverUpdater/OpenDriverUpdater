using System.Diagnostics;
using OpenDriverUpdater.Core.Interfaces;

namespace OpenDriverUpdater.Infrastructure.Security;

/// <summary>
/// Optional ClamAV scan for downloaded driver packages. ClamAV is never
/// installed or updated by ODU; when it is unavailable, the built-in hash and
/// Authenticode checks remain in force and the absence is logged.
/// </summary>
public sealed class ClamAvScanner
{
    private static readonly string[] CandidatePaths =
    [
        "clamscan.exe",
        "clamdscan.exe",
        @"C:\Program Files\ClamAV\clamscan.exe",
        @"C:\Program Files\ClamAV\clamdscan.exe",
        @"C:\Program Files (x86)\ClamAV\clamscan.exe",
        @"C:\Program Files (x86)\ClamAV\clamdscan.exe",
    ];

    private readonly ILoggerService _logger;

    public ClamAvScanner(ILoggerService logger) => _logger = logger;

    public async Task<ClamAvScanResult> ScanAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows())
            return new(false, true, "ClamAV scan is only enabled on Windows.");
        if (!File.Exists(filePath))
            return new(true, false, "Downloaded package was not found.");

        var executable = FindExecutable();
        if (executable is null)
        {
            _logger.Warn("ClamAV is not installed; continuing with built-in package checks.");
            return new(false, true, "ClamAV is not installed.");
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = executable,
                WorkingDirectory = Path.GetDirectoryName(filePath) ?? AppContext.BaseDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            startInfo.ArgumentList.Add("--no-summary");
            startInfo.ArgumentList.Add("--infected");
            startInfo.ArgumentList.Add(filePath);

            using var process = new Process { StartInfo = startInfo };
            process.Start();
            var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            var output = (await outputTask + "\n" + await errorTask).Trim();

            // clamscan: 0 = clean, 1 = virus found, 2+ = scan error.
            if (process.ExitCode == 0)
            {
                _logger.Info("ClamAV scan passed for {Path}", filePath);
                return new(true, true, "ClamAV scan passed.");
            }

            if (process.ExitCode == 1)
            {
                _logger.Error("ClamAV detected a threat in {Path}: {Output}", null, filePath, output);
                return new(true, false, string.IsNullOrWhiteSpace(output)
                    ? "ClamAV detected a threat."
                    : $"ClamAV detected a threat: {output}");
            }

            _logger.Error("ClamAV scan failed for {Path}: {Output}", null, filePath, output);
            return new(true, false, $"ClamAV could not complete the scan (exit code {process.ExitCode}).");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Error("ClamAV scan error for {Path}", ex, filePath);
            return new(true, false, $"ClamAV scan failed: {ex.Message}");
        }
    }

    private static string? FindExecutable()
    {
        foreach (var candidate in CandidatePaths)
        {
            if (Path.IsPathRooted(candidate))
            {
                if (File.Exists(candidate)) return candidate;
                continue;
            }

            var path = Environment.GetEnvironmentVariable("PATH")?
                .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                .Select(directory => Path.Combine(directory, candidate))
                .FirstOrDefault(File.Exists);
            if (path is not null) return path;
        }

        return null;
    }
}

public sealed record ClamAvScanResult(bool Available, bool Clean, string Message);
