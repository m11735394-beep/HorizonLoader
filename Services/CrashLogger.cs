using System.IO;
using System.Text;

namespace HorizonLoader.Services;

public static class CrashLogger
{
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

        var preferredDirectory = AppContext.BaseDirectory;
        var name = $"crash_log_{DateTime.Now:yyyy-MM-dd_HH-mm}.txt";

        foreach (var directory in new[]
        {
            preferredDirectory,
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
                var path = Path.Combine(directory, name);
                File.WriteAllText(path, report, new UTF8Encoding(false));
                return path;
            }
            catch
            {
            }
        }

        return name;
    }

    public static string FormatException(Exception exception)
    {
        var builder = new StringBuilder();
        var current = exception;
        var depth = 0;

        while (current is not null && depth < 16)
        {
            builder.AppendLine($"[{depth}] {current.GetType().FullName}");
            builder.AppendLine(current.Message);
            if (!string.IsNullOrWhiteSpace(current.StackTrace))
                builder.AppendLine(current.StackTrace);
            builder.AppendLine();

            current = current.InnerException;
            depth++;
        }

        return builder.ToString();
    }
}
