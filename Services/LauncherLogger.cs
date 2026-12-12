using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using HorizonLoader.Models;

namespace HorizonLoader.Services;

public static class LauncherLogger
{
    private static readonly object Sync = new();

    public static void Info(string message) => Write("INFO", message);

    public static void Warning(string message, Exception? exception = null) =>
        Write("WARN", AppendException(message, exception));

    public static void Error(string message, Exception? exception = null) =>
        Write("ERROR", AppendException(message, exception));

    private static string AppendException(string message, Exception? exception) =>
        exception is null ? message : message + Environment.NewLine + exception;

    private static void Write(string level, string message)
    {
        var line = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz}] [{level}] {message}";
        Trace.WriteLine(line);

        try
        {
            var logDirectory = Path.Combine(AppConfig.AppDirectory, "logs");
            Directory.CreateDirectory(logDirectory);
            var path = Path.Combine(logDirectory, "launcher.log");
            lock (Sync)
            {
                File.AppendAllText(path, line + Environment.NewLine, new UTF8Encoding(false));
            }
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("HorizonLoader: could not write launcher.log: " + ex.Message);
        }
    }
}