using System.IO;
using System.Text;
using System.Threading;

namespace HorizonLoader.Services;

public static class CrashLogger
{
    private static int _writeSequence;

    public static string Write(Exception exception, string source, string? additionalContext = null)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var report =
            $"HorizonLoader crash report{Environment.NewLine}" +
            $"UTC: {DateTimeOffset.UtcNow:O}{Environment.NewLine}" +
            $"Source: {source}{Environment.NewLine}" +
            $"Process: {Environment.ProcessPath}{Environment.NewLine}" +
            $"BaseDirectory: {AppContext.BaseDirectory}{Environment.NewLine}" +
            $"CurrentDirectory: {Environment.CurrentDirectory}{Environment.NewLine}" +
            $"OS: {Environment.OSVersion}{Environment.NewLine}" +
            $"Runtime: {Environment.Version}{Environment.NewLine}" +
            $"64-bit: {Environment.Is64BitProcess}{Environment.NewLine}" +
            $"CommandLine: {Environment.CommandLine}{Environment.NewLine}" +
            $"Additional context: {additionalContext ?? "(none)"}{Environment.NewLine}{Environment.NewLine}" +
            FormatException(exception);

        var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm");
        var sequence = Interlocked.Increment(ref _writeSequence);
        var baseName = $"crash_log_{timestamp}.txt";

        foreach (var directory in new[]
        {
            AppContext.BaseDirectory,
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "HorizonLoader",
                "crashes"),
            Path.GetTempPath()
        }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                Directory.CreateDirectory(directory);

                var primaryPath = Path.Combine(directory, baseName);
                var path = primaryPath;

                // Never overwrite the first crash from the same minute.
                if (File.Exists(primaryPath))
                {
                    path = Path.Combine(
                        directory,
                        $"crash_log_{timestamp}_{sequence:D2}.txt");
                }

                File.WriteAllText(path, report, new UTF8Encoding(false));
                return path;
            }
            catch
            {
            }
        }

        return baseName;
    }

    public static string FormatException(Exception exception)
    {
        var builder = new StringBuilder();
        var current = exception;
        var depth = 0;

        while (current is not null && depth < 32)
        {
            builder.AppendLine($"[{depth}] {current.GetType().FullName}");
            builder.AppendLine(current.Message);

            if (!string.IsNullOrWhiteSpace(current.StackTrace))
                builder.AppendLine(current.StackTrace);

            if (current is AggregateException aggregate)
            {
                foreach (var inner in aggregate.Flatten().InnerExceptions)
                {
                    builder.AppendLine("Aggregate inner exception:");
                    builder.AppendLine(inner.ToString());
                }
            }

            builder.AppendLine();
            current = current.InnerException;
            depth++;
        }

        return builder.ToString();
    }
}
