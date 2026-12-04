using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace HorizonCore;

internal static class HorizonCorePatchCache
{
    private const string CacheVersion = "1";

    public static byte[] GetOrCreate(
        string gameRoot,
        byte[] originalAssembly,
        string gameVersion,
        string sourcePath,
        Func<byte[]> patchFactory,
        out bool cacheHit)
    {
        cacheHit = false;
        if (originalAssembly is null || originalAssembly.Length == 0)
            throw new InvalidDataException("Legacy mod assembly is empty: " + sourcePath);

        var originalHash = ComputeSha256(originalAssembly);
        var normalizedGameVersion = Sanitize(gameVersion);
        var cacheDirectory = Path.Combine(gameRoot, "HorizonCore", "Cache");
        var cacheFile = Path.Combine(
            cacheDirectory,
            originalHash + "_" + normalizedGameVersion + "_v" + CacheVersion + ".dll");

        Directory.CreateDirectory(cacheDirectory);

        if (TryReadValid(cacheFile, out var cached))
        {
            cacheHit = true;
            return cached;
        }

        var translated = patchFactory();
        if (translated is null || translated.Length == 0)
            throw new InvalidDataException("The legacy compatibility translator returned an empty assembly.");

        WriteAtomically(cacheFile, translated);
        return translated;
    }

    private static bool TryReadValid(string path, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        try
        {
            if (!File.Exists(path))
                return false;

            var info = new FileInfo(path);
            if (info.Length < 64)
                return false;

            bytes = File.ReadAllBytes(path);
            return bytes.Length >= 64 &&
                   bytes[0] == (byte)'M' &&
                   bytes[1] == (byte)'Z';
        }
        catch
        {
            bytes = Array.Empty<byte>();
            return false;
        }
    }

    private static void WriteAtomically(string destination, byte[] bytes)
    {
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, bytes);
            try
            {
                File.Move(temporary, destination);
            }
            catch (IOException)
            {
                if (File.Exists(destination))
                    File.Delete(destination);
                File.Move(temporary, destination);
            }
        }
        finally
        {
            try
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
            catch
            {
            }
        }
    }

    private static string ComputeSha256(byte[] bytes)
    {
        using var sha = SHA256.Create();
        var hash = sha.ComputeHash(bytes);
        var builder = new StringBuilder(hash.Length * 2);
        for (var i = 0; i < hash.Length; i++)
            builder.Append(hash[i].ToString("x2", System.Globalization.CultureInfo.InvariantCulture));
        return builder.ToString();
    }

    private static string Sanitize(string value)
    {
        var text = string.IsNullOrWhiteSpace(value) ? "unknown" : value.Trim();
        var builder = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            if (char.IsLetterOrDigit(character) || character is '.' or '-' or '_')
                builder.Append(character);
            else
                builder.Append('_');
        }

        return builder.Length == 0 ? "unknown" : builder.ToString();
    }
}
