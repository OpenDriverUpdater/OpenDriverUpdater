using System.CommandLine;
using OpenDriverUpdater.Cli.Commands;
using OpenDriverUpdater.Core.Interfaces;
using OpenDriverUpdater.Core.Services;
using OpenDriverUpdater.Infrastructure.Hardware;
using OpenDriverUpdater.Infrastructure.Logging;
using OpenDriverUpdater.Infrastructure.Networking;
using OpenDriverUpdater.Infrastructure.Sources;
using OpenDriverUpdater.Infrastructure.Storage;

namespace OpenDriverUpdater.Cli;

/// <summary>
/// OpenDriverUpdater CLI giriş noktası.
/// </summary>
public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var rootCommand = new RootCommand("OpenDriverUpdater — native read-only update discovery. " +
            "Legacy Windows driver-management commands require the Windows-target build running on Windows.");
#if WINDOWS
        if (OperatingSystem.IsWindows())
        {
            rootCommand.AddCommand(ScanCommand.Create());
            rootCommand.AddCommand(ListDevicesCommand.Create());
            rootCommand.AddCommand(CheckUpdatesCommand.Create());
            rootCommand.AddCommand(DownloadCommand.Create());
            rootCommand.AddCommand(InstallCommand.Create());
            rootCommand.AddCommand(ExportJsonCommand.Create());
        }
#endif
        rootCommand.AddCommand(DiscoverUpdatesCommand.Create());

        return await rootCommand.InvokeAsync(args);
    }

    /// <summary>
    /// Basit DI — servis oluşturucu.
    /// </summary>
    public static ServiceContainer BuildServices()
    {
        var logDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OpenDriverUpdater", "logs");

        var dataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OpenDriverUpdater", "data");

        var logger = new SerilogLoggerService(logDir);
        var httpClient = new HttpClient();

        var scanner = new WmiHardwareScanner(logger);
        var versionComparer = new VersionComparerService();
        var trustEvaluator = new TrustEvaluatorService();

        IDriverSource[] sources =
        [
            new MicrosoftCatalogSource(httpClient, logger),
            new IntelDriverSource(logger),
            new AmdDriverSource(logger),
            new NvidiaDriverSource(logger)
        ];

        var resolver = new DriverResolverService(sources, versionComparer, trustEvaluator, logger);
        var metadataStore = new JsonMetadataStore(dataDir, logger);
        var downloadManager = new HttpDownloadManager(httpClient, logger);

        return new ServiceContainer(logger, scanner, resolver, downloadManager, metadataStore);
    }
}

/// <summary>
/// Servis konteyneri — CLI komutlarına DI sağlar.
/// </summary>
public sealed record ServiceContainer(
    ILoggerService Logger,
    IHardwareScanner Scanner,
    IDriverResolver Resolver,
    IDownloadManager DownloadManager,
    IMetadataStore MetadataStore);
