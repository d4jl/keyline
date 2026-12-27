using System.Text;
using System.Text.Json;

namespace AutoClicker.Core.Persistence;

/// <summary>Shared atomic file helpers for settings, profiles, macros, and profile bundles.</summary>
internal static class StorageIO
{
    public const long MaxImportFileBytes = 10L * 1024 * 1024;

    public static void EnsureImportFileSize(string path)
    {
        try
        {
            if (new FileInfo(path).Length > MaxImportFileBytes)
            {
                throw new DataStoreException("The selected file is too large to import (10 MB limit).", path);
            }
        }
        catch (DataStoreException)
        {
            throw;
        }
        catch (Exception ex) when (IsStorageException(ex))
        {
            throw new DataStoreException($"Could not read '{path}': {ex.Message}", path, ex);
        }
    }

    public static bool IsStorageException(Exception ex) =>
        ex is IOException
            or UnauthorizedAccessException
            or NotSupportedException
            or System.Security.SecurityException
            or JsonException
            or ArgumentException;

    public static void WriteJsonFile<T>(string path, T value, JsonSerializerOptions? options = null)
    {
        try
        {
            var json = JsonSerializer.Serialize(value, options ?? StorageJson.Options);
            WriteAllTextAtomic(path, json);
        }
        catch (DataStoreException)
        {
            throw;
        }
        catch (Exception ex) when (IsStorageException(ex))
        {
            throw new DataStoreException($"Could not save '{path}': {ex.Message}", path, ex);
        }
    }

    public static void WriteProtectedJsonFile<T>(string path, T value, JsonSerializerOptions? options = null)
    {
        try
        {
            var json = JsonSerializer.Serialize(value, options ?? StorageJson.Options);
            WriteProtectedTextAtomic(path, json);
        }
        catch (DataStoreException)
        {
            throw;
        }
        catch (Exception ex) when (IsStorageException(ex))
        {
            throw new DataStoreException($"Could not save '{path}': {ex.Message}", path, ex);
        }
    }

    public static void WriteProtectedTextAtomic(string path, string plaintextJson) =>
        WriteAllTextAtomic(path, LocalDataProtection.Protect(plaintextJson));

    public static void WriteAllTextAtomic(string path, string contents)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = Path.Combine(
            directory ?? string.Empty,
            $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");

        try
        {
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
            {
                writer.Write(contents);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, path, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch
            {
                // Best-effort cleanup of the temporary file.
            }

            throw;
        }
    }
}
