using System.Diagnostics;
using System.Text;

namespace OpenDriverUpdater.Infrastructure.Install;

/// <summary>
/// <see cref="IProcessRunner"/> üretim uygulaması.
///
/// Komut satırı tek bir string olarak birleştirilmez; her argüman
/// <see cref="ProcessStartInfo.ArgumentList"/>'e ayrı ayrı eklenir. Böylece
/// boşluk, tırnak ve Unicode içeren yollar kabuk tarafından yeniden
/// yorumlanmaz. Kabuk (cmd.exe/PowerShell) kullanılmaz.
/// </summary>
public sealed class SystemProcessRunner : IProcessRunner
{
    private readonly Encoding? _outputEncoding;
    private readonly IReadOnlyDictionary<string, string>? _environment;
    private readonly int? _maxOutputChars;
    private readonly bool _closeInput;
    private readonly IReadOnlyCollection<string>? _unsetEnvironment;

    /// <param name="outputEncoding">
    /// Encoding of the child's stdout/stderr. Null keeps the console default
    /// (pnputil/expand); winget writes UTF-8.
    /// </param>
    public SystemProcessRunner(Encoding? outputEncoding = null,
        IReadOnlyDictionary<string, string>? environment = null,
        int? maxOutputChars = null, bool closeInput = false, IReadOnlyCollection<string>? unsetEnvironment = null)
    {
        if (maxOutputChars is <= 0) throw new ArgumentOutOfRangeException(nameof(maxOutputChars));
        _outputEncoding = outputEncoding;
        _environment = environment;
        _maxOutputChars = maxOutputChars;
        _closeInput = closeInput;
        _unsetEnvironment = unsetEnvironment;
    }

    public async Task<ProcessRunResult> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        TimeSpan? timeout,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new ArgumentException("Executable path must not be empty.", nameof(fileName));
        }

        ArgumentNullException.ThrowIfNull(arguments);

        var startInfo = CreateStartInfo(fileName, arguments, _outputEncoding);
        startInfo.RedirectStandardInput = _closeInput;
        if (_environment is not null)
            foreach (var entry in _environment) startInfo.Environment[entry.Key] = entry.Value;
        if (_unsetEnvironment is not null)
            foreach (var key in _unsetEnvironment) startInfo.Environment.Remove(key);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Failed to start process: {fileName}");

        if (_closeInput) process.StandardInput.Close();
        if (_maxOutputChars is not null)
        {
            // Discovery mode bounds both native execution and pipe draining. An
            // exited parent may leave a descendant holding the redirected pipes.
            return await RunBoundedAsync(process, timeout, cancellationToken).ConfigureAwait(false);
        }
        var stdoutTask = ReadOutputAsync(process.StandardOutput, _maxOutputChars, cancellationToken);
        var stderrTask = ReadOutputAsync(process.StandardError, _maxOutputChars, cancellationToken);

        if (timeout is { } timeoutValue)
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeoutValue);

            try
            {
                await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                TryKill(process);

                if (!cancellationToken.IsCancellationRequested)
                {
                    throw new TimeoutException(
                        $"Process '{fileName}' timed out after {timeoutValue}.");
                }

                throw;
            }
        }
        else
        {
            try
            {
                await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                TryKill(process);
                throw;
            }
        }

        var stdOut = await stdoutTask.ConfigureAwait(false);
        var stdErr = await stderrTask.ConfigureAwait(false);

        return new ProcessRunResult(process.ExitCode, stdOut.Text, stdErr.Text)
        {
            OutputTruncated = stdOut.Truncated || stdErr.Truncated
        };
    }

    /// <summary>
    /// Testlerde ArgumentList kullanımını gerçek süreç başlatmadan doğrulamak
    /// için ayrılmıştır.
    /// </summary>
    internal static ProcessStartInfo CreateStartInfo(
        string fileName,
        IReadOnlyList<string> arguments,
        Encoding? outputEncoding = null)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        if (outputEncoding is not null)
        {
            startInfo.StandardOutputEncoding = outputEncoding;
            startInfo.StandardErrorEncoding = outputEncoding;
        }

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        return startInfo;
    }

    private async Task<ProcessRunResult> RunBoundedAsync(
        Process process, TimeSpan? timeout, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (timeout is { } limit) deadline.CancelAfter(limit);

        var stdout = ReadOutputAsync(process.StandardOutput, _maxOutputChars, deadline.Token);
        var stderr = ReadOutputAsync(process.StandardError, _maxOutputChars, deadline.Token);
        var completion = Task.WhenAll(process.WaitForExitAsync(deadline.Token), stdout, stderr);
        try
        {
            // WaitAsync also bounds waiting if a descendant still owns a pipe
            // and a particular stream does not promptly respect cancellation.
            await completion.WaitAsync(deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            TryClose(process.StandardOutput);
            TryClose(process.StandardError);
            // Observe eventual faults without waiting indefinitely for a pipe.
            _ = completion.ContinueWith(t => { _ = t.Exception; },
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            if (!cancellationToken.IsCancellationRequested && timeout is { } timeoutValue)
                throw new TimeoutException($"Native discovery process timed out after {timeoutValue}.");
            throw;
        }
        var stdOut = await stdout.ConfigureAwait(false);
        var stdErr = await stderr.ConfigureAwait(false);
        return new ProcessRunResult(process.ExitCode, stdOut.Text, stdErr.Text)
        {
            OutputTruncated = stdOut.Truncated || stdErr.Truncated
        };
    }

    private static void TryClose(StreamReader reader)
    {
        try { reader.Dispose(); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException) { }
    }

    internal static async Task<(string Text, bool Truncated)> ReadOutputAsync(
        StreamReader reader, int? maxChars, CancellationToken cancellationToken)
    {
        if (maxChars is null) return (await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false), false);
        var buffer = new char[4096];
        var output = new StringBuilder(Math.Min(maxChars.Value, buffer.Length));
        var truncated = false;
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false)) != 0)
        {
            var keep = Math.Min(count, maxChars.Value - output.Length);
            output.Append(buffer, 0, keep);
            if (keep < count) truncated = true;
        }
        return (output.ToString(), truncated);
    }

    private static void TryKill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch
        {
            // Süreç zaten çıkmış veya erişim reddedilmiş olabilir. Asıl hata
            // çağırana iletilir; temizlik hatası onu gölgelememeli.
        }
    }
}
