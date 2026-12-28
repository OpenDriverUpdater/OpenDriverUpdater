using OpenDriverUpdater.Core.Interfaces;
using Serilog;

namespace OpenDriverUpdater.Infrastructure.Logging;

public sealed class SerilogLoggerService : ILoggerService
{
    private readonly ILogger _logger;

    public SerilogLoggerService(string logDirectory)
    {
        Directory.CreateDirectory(logDirectory);

        _logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .WriteTo.Console()
            .WriteTo.File(
                Path.Combine(logDirectory, "odu-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 30,
                outputTemplate: "[{Timestamp:yyyy-MM-dd HH:mm:ss.fff} {Level:u3}] {Message:lj}{NewLine}{Exception}")
            .CreateLogger();
    }

    public void Info(string message, params object?[] args) => _logger.Information(message, SanitizeArgs(args));
    public void Warn(string message, params object?[] args) => _logger.Warning(message, SanitizeArgs(args));
    public void Error(string message, Exception? ex = null, params object?[] args)
    {
        var sanitizedArgs = SanitizeArgs(args);
        if (ex is not null)
            _logger.Error(ex, message, sanitizedArgs);
        else
            _logger.Error(message, sanitizedArgs);
    }
    public void Debug(string message, params object?[] args) => _logger.Debug(message, SanitizeArgs(args));

    private static object?[] SanitizeArgs(object?[] args)
    {
        if (args is null || args.Length == 0)
            return Array.Empty<object?>();

        return args.Select(SanitizeArg).ToArray();
    }

    private static object? SanitizeArg(object? arg)
    {
        if (arg is not string)
            return arg;

        // String values may originate from signed binaries, paths, package
        // metadata, or user-controlled input. Never pass the original value
        // to Serilog; CodeQL correctly treats that as cleartext storage.
        return "[REDACTED]";
    }
}
