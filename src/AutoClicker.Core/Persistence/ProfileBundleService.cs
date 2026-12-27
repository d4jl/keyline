using System.Text.Json;
using System.Text.Json.Serialization;
using AutoClicker.Core.Models;
using AutoClicker.Core.Services;

namespace AutoClicker.Core.Persistence;

/// <summary>
/// Exports and imports a complete profile (clicker settings, global hotkeys, macros, and macro triggers)
/// as a single <c>.acprofile</c> JSON bundle. File format:
/// { "schemaVersion": 1, "exportedAtUtc": "...", "profile": { ...AppProfile... } }.
/// </summary>
public static class ProfileBundleService
{
    public const int SchemaVersion = 1;
    public const string FileExtension = ".acprofile";

    // Bundles must preserve explicit nulls for unbound hotkeys and optional macro settings; otherwise
    // model defaults (for example the default F6 clicker hotkey) would reappear when importing the file.
    private static readonly JsonSerializerOptions BundleWriteOptions = CreateBundleWriteOptions();

    private sealed class ProfileBundle
    {
        public ProfileBundle()
        {
        }

        public int SchemaVersion { get; set; }

        public DateTimeOffset ExportedAtUtc { get; set; }

        public AppProfile? Profile { get; set; }
    }

    private static JsonSerializerOptions CreateBundleWriteOptions()
    {
        var options = new JsonSerializerOptions(StorageJson.Options)
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        };
        return options;
    }

    /// <summary>
    /// Validates the profile, then atomically writes it to <paramref name="filePath"/>.
    /// Throws <see cref="DataStoreException"/> when the profile is invalid or the file cannot be written.
    /// </summary>
    public static void Export(AppProfile profile, string filePath)
    {
        ArgumentNullException.ThrowIfNull(profile);

        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new DataStoreException("Choose a file path to export the profile to.");
        }

        var validation = ProfileValidator.Validate(profile);
        if (!validation.IsValid)
        {
            throw new DataStoreException("Cannot export profile: " + validation.ErrorSummary, filePath);
        }

        var bundle = new ProfileBundle
        {
            SchemaVersion = SchemaVersion,
            ExportedAtUtc = DateTimeOffset.UtcNow,
            Profile = ModelCloner.CloneProfileWithMacros(profile),
        };

        StorageIO.WriteJsonFile(filePath, bundle, BundleWriteOptions);
    }

    /// <summary>
    /// Reads and validates a bundle, and returns it as a new non-built-in profile with a fresh profile id
    /// and fresh macro ids, timestamps updated, everything else (name, clicker settings, hotkeys, triggers,
    /// macro actions and playback settings) preserved. Corrupt files, unsupported schema versions, and invalid
    /// profiles raise <see cref="DataStoreException"/> with a readable message; the source file is never modified.
    /// </summary>
    public static AppProfile Import(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new DataStoreException("Choose a profile bundle file to import.");
        }

        if (!File.Exists(filePath))
        {
            throw new DataStoreException($"The profile bundle file '{filePath}' was not found.", filePath);
        }

        StorageIO.EnsureImportFileSize(filePath);

        string json;
        try
        {
            json = File.ReadAllText(filePath);
        }
        catch (Exception ex) when (StorageIO.IsStorageException(ex))
        {
            throw new DataStoreException(
                $"Could not read the profile bundle file '{filePath}': {ex.Message}",
                filePath,
                ex);
        }

        ProfileBundle? bundle;
        try
        {
            bundle = JsonSerializer.Deserialize<ProfileBundle>(json, StorageJson.Options);
        }
        catch (JsonException ex)
        {
            throw new DataStoreException(
                $"The profile bundle file '{filePath}' is damaged and could not be read. The file was left unchanged.",
                filePath,
                ex);
        }

        if (bundle is null)
        {
            throw new DataStoreException(
                $"The profile bundle file '{filePath}' is empty or damaged. The file was left unchanged.",
                filePath);
        }

        if (bundle.SchemaVersion != SchemaVersion)
        {
            throw new DataStoreException(
                $"The profile bundle file '{filePath}' uses unsupported schema version {bundle.SchemaVersion}. This app supports version {SchemaVersion}.",
                filePath);
        }

        if (bundle.Profile is null)
        {
            throw new DataStoreException(
                $"The profile bundle file '{filePath}' does not contain a profile.",
                filePath);
        }

        var validation = ProfileValidator.Validate(bundle.Profile);
        if (!validation.IsValid)
        {
            throw new DataStoreException(
                $"The profile bundle file '{filePath}' is not valid: {validation.ErrorSummary}",
                filePath);
        }

        var now = DateTimeOffset.UtcNow;
        var imported = ModelCloner.CloneProfileWithMacros(bundle.Profile);
        imported.Id = Guid.NewGuid().ToString("N");
        imported.IsBuiltIn = false;
        imported.UpdatedAt = now;
        foreach (var macro in imported.Macros)
        {
            macro.Id = Guid.NewGuid().ToString("N");
            macro.CreatedAt = now;
            macro.UpdatedAt = now;
        }

        return imported;
    }
}
