using System.CommandLine;
using System.CommandLine.Invocation;
using OpenDriverUpdater.Core.Discovery;
using OpenDriverUpdater.Infrastructure.Discovery;

namespace OpenDriverUpdater.Cli.Commands;

public static class DiscoverUpdatesCommand
{
    public static Command Create()
    {
        var command = new Command("discover-updates", "Report native OS/driver update discovery without installing or downloading packages");
        var firmware = new Option<bool>("--firmware", "Also query existing Linux fwupd firmware metadata when available");
        var providersOnly = new Option<bool>("--providers", "Show selected providers and macOS Homebrew presence without running any native command");
        command.AddOption(firmware);
        command.AddOption(providersOnly);
        command.SetHandler(async (InvocationContext context) =>
        {
            var providers = NativeDiscoveryProvider.Create(context.ParseResult.GetValueForOption(firmware));
            if (context.ParseResult.GetValueForOption(providersOnly))
            {
                foreach (var provider in providers) Console.WriteLine($"{provider.Name} [{provider.Kind}] — {(provider.IsAvailable ? "available" : "unavailable")}");
                if (MacHomebrewCapability.Describe() is { } homebrew)
                    Console.WriteLine(homebrew);
                return;
            }
            Console.WriteLine("Read-only native discovery. No package installation, download or driver modification.");
            var exitCode = 0;
            foreach (var provider in providers)
            {
                var result = await provider.DiscoverAsync(context.GetCancellationToken()).ConfigureAwait(false);
                Console.WriteLine($"\n{result.Provider} [{result.Kind}] — {result.Status}");
                Console.WriteLine(result.Note);
                if (!string.IsNullOrWhiteSpace(result.Output)) Console.WriteLine(result.Output);
                if (result.Status != UpdateDiscoveryStatus.Completed) exitCode = 1;
            }
            context.ExitCode = exitCode;
        });
        return command;
    }
}
