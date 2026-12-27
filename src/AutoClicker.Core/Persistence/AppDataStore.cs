using System.Text;
using System.Text.Json;
using AutoClicker.Core.Models;
using AutoClicker.Core.Services;

namespace AutoClicker.Core.Persistence;

/// <summary>
/// File-backed store for settings, profiles, and individual .acmacro files.
/// Layout: data/settings.json, data/profiles/{profileId}.json, data/macros/{profileId}/{macroId}.acmacro.
/// Local files are encrypted at rest with Windows DPAPI (CurrentUser) and legacy plaintext JSON files are
/// read transparently and re-encrypted on load. User exports (.acmacro/.acprofile) remain readable JSON.
/// All writes are atomic; malformed files raise <see cref="DataStoreException"/> and are never overwritten.
/// </summary>
public sealed class AppDataStore
{
    private const int MacroSchemaVersion = 1;

    /// <summary>Folder name used beside the executable for portable data.</summary>
    public const string PortableDataFolderName = "data";

    /// <summary>Folder name under %APPDATA% for per-user data.</summary>
    public const string FallbackDataFolderName = "Keyline";

    /// <summary>Legacy per-user folder name that is migrated into <see cref="FallbackDataFolderName"/> on first use.</summary>
    public const string LegacyFallbackDataFolderName = "AutoClicker";

    // Profile files must persist explicit nulls for unbound hotkeys. Otherwise the global
    // WhenWritingNull option would omit them and model defaults (for example F6) would return on load.
    private static readonly JsonSerializerOptions ProfileFileJsonOptions = CreateProfileFileJsonOptions();

    private static JsonSerializerOptions CreateProfileFileJsonOptions()
    {
        var options = new JsonSerializerOptions(StorageJson.Options)
        {
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never,
        };
        return options;
    }

    private sealed class MacroFileEnvelope
    {
        public MacroFileEnvelope()
        {
        }

        public int SchemaVersion { get; set; }

        public MacroDefinition? Macro { get; set; }
    }

    public AppDataStore(string? dataDirectory = null)
    {
        DataDirectory = string.IsNullOrWhiteSpace(dataDirectory)
            ? ResolveDefaultDataDirectory()
            : dataDirectory;
    }

    public string DataDirectory { get; }

    public string ProfilesDirectory => Path.Combine(DataDirectory, "profiles");

    public string MacrosDirectory => Path.Combine(DataDirectory, "macros");

    public string SettingsPath => Path.Combine(DataDirectory, "settings.json");

    /// <summary>
    /// Returns a writable data folder beside the executable, or %APPDATA%\Keyline when the app folder is not writable.
    /// On first use of %APPDATA%\Keyline, existing data from the legacy %APPDATA%\AutoClicker folder is copied over
    /// and the legacy folder is removed after the copy is verified.
    /// </summary>
    public static string ResolveDefaultDataDirectory()
    {
        string appDataFolder = string.Empty;
        try
        {
            appDataFolder = Path.Combine(AppContext.BaseDirectory, PortableDataFolderName);
            if (!string.IsNullOrWhiteSpace(appDataFolder) && TryPrepareWritableDirectory(appDataFolder, out _))
            {
                return appDataFolder;
            }
        }
        catch (Exception ex) when (IsStorageException(ex))
        {
            // Fall through to the user's application data folder.
        }

        string fallbackRoot = string.Empty;
        try
        {
            fallbackRoot = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrWhiteSpace(fallbackRoot))
            {
                throw new DataStoreException(
                    $"Keyline could not create its data folder beside the application ('{appDataFolder}') or in the user application data folder.");
            }

            return ResolveFallbackDataDirectory(fallbackRoot);
        }
        catch (DataStoreException)
        {
            throw;
        }
        catch (Exception ex) when (IsStorageException(ex))
        {
            throw new DataStoreException(
                $"Keyline could not create a writable data folder. Tried '{appDataFolder}' and the user application data folder '{fallbackRoot}'.",
                string.IsNullOrWhiteSpace(fallbackRoot) ? null : fallbackRoot,
                ex);
        }
    }

    /// <summary>
    /// Resolves the per-user data folder (<c>{appDataRoot}\Keyline</c>) under an explicit application data root,
    /// migrating legacy data from <c>{appDataRoot}\AutoClicker</c> when the new folder does not exist or has no files.
    /// <para>
    /// Failure behavior is chosen so existing data is never lost:
    /// if migration/copying fails, the legacy folder is returned when it exists so the user's existing data is still found;
    /// if the legacy folder is absent/unusable, the new writable folder is returned instead.
    /// If the new folder cannot be created or written, the legacy folder is returned when it contains files,
    /// otherwise a <see cref="DataStoreException"/> is thrown.
    /// </para>
    /// </summary>
    public static string ResolveFallbackDataDirectory(string appDataRoot)
    {
        if (string.IsNullOrWhiteSpace(appDataRoot))
        {
            throw new DataStoreException("The user application data folder is unavailable, so Keyline could not create its data folder.");
        }

        var newDirectory = Path.Combine(appDataRoot, FallbackDataFolderName);
        var legacyDirectory = Path.Combine(appDataRoot, LegacyFallbackDataFolderName);

        if (!TryPrepareWritableDirectory(newDirectory, out var newDirectoryError))
        {
            if (DirectoryHasAnyFiles(legacyDirectory))
            {
                return legacyDirectory;
            }

            throw new DataStoreException(
                $"Keyline could not create a writable data folder at '{newDirectory}'.",
                newDirectory,
                newDirectoryError);
        }

        var migration = MigrateLegacyDataDirectory(legacyDirectory, newDirectory);
        if (migration.Outcome == LegacyMigrationOutcome.Failed)
        {
            // A partially copied new folder could be missing data, so prefer the intact legacy folder when it exists.
            if (Directory.Exists(legacyDirectory))
            {
                return legacyDirectory;
            }

            // No usable legacy folder exists; keep the new (writable) folder.
            return newDirectory;
        }

        return newDirectory;
    }

    /// <summary>
    /// Copies a legacy data folder into a new data folder, verifies the copy, and then deletes the legacy folder.
    /// <para>
    /// Copies only when <paramref name="newDir"/> does not exist yet or contains no files at all, so existing newer
    /// data is never overwritten. Individual destination files that already exist are skipped. If copying fails,
    /// any files copied during this call are removed again (best effort) and <see cref="LegacyMigrationOutcome.Failed"/>
    /// is returned, leaving the legacy folder intact for the caller to fall back to.
    /// </para>
    /// </summary>
    public static LegacyMigrationResult MigrateLegacyDataDirectory(string legacyDir, string newDir)
    {
        if (string.IsNullOrWhiteSpace(legacyDir))
        {
            throw new ArgumentException("Legacy data directory is required.", nameof(legacyDir));
        }

        if (string.IsNullOrWhiteSpace(newDir))
        {
            throw new ArgumentException("New data directory is required.", nameof(newDir));
        }

        try
        {
            if (string.Equals(
                    Path.GetFullPath(legacyDir),
                    Path.GetFullPath(newDir),
                    StringComparison.OrdinalIgnoreCase))
            {
                return new LegacyMigrationResult(LegacyMigrationOutcome.NoLegacyData);
            }

            if (!Directory.Exists(legacyDir))
            {
                return new LegacyMigrationResult(LegacyMigrationOutcome.NoLegacyData);
            }

            var legacyFiles = Directory.GetFiles(legacyDir, "*", SearchOption.AllDirectories);
            if (legacyFiles.Length == 0)
            {
                return new LegacyMigrationResult(LegacyMigrationOutcome.NoLegacyData);
            }

            if (Directory.Exists(newDir) &&
                Directory.GetFiles(newDir, "*", SearchOption.AllDirectories).Length > 0)
            {
                return new LegacyMigrationResult(LegacyMigrationOutcome.NewDirectoryHasFiles);
            }

            var createdFiles = new List<string>();
            try
            {
                Directory.CreateDirectory(newDir);

                foreach (var sourceDirectory in Directory.GetDirectories(legacyDir, "*", SearchOption.AllDirectories))
                {
                    var relative = Path.GetRelativePath(legacyDir, sourceDirectory);
                    Directory.CreateDirectory(Path.Combine(newDir, relative));
                }

                foreach (var sourceFile in legacyFiles)
                {
                    var relative = Path.GetRelativePath(legacyDir, sourceFile);
                    var destination = Path.Combine(newDir, relative);
                    var destinationDirectory = Path.GetDirectoryName(destination);
                    if (!string.IsNullOrEmpty(destinationDirectory))
                    {
                        Directory.CreateDirectory(destinationDirectory);
                    }

                    if (File.Exists(destination))
                    {
                        continue;
                    }

                    File.Copy(sourceFile, destination, overwrite: false);
                    createdFiles.Add(destination);
                }

                // Verify every legacy file exists in the new folder before deleting the source.
                foreach (var sourceFile in legacyFiles)
                {
                    var relative = Path.GetRelativePath(legacyDir, sourceFile);
                    var destination = Path.Combine(newDir, relative);
                    if (!File.Exists(destination) ||
                        new FileInfo(destination).Length != new FileInfo(sourceFile).Length)
                    {
                        throw new IOException($"Migration verification failed for '{relative}'.");
                    }
                }
            }
            catch (Exception ex) when (IsStorageException(ex))
            {
                RollbackPartialMigration(createdFiles);
                return new LegacyMigrationResult(LegacyMigrationOutcome.Failed, ex.Message);
            }

            // Legacy data has been copied and verified: remove it permanently.
            try
            {
                Directory.Delete(legacyDir, recursive: true);
            }
            catch (Exception ex) when (IsStorageException(ex))
            {
                // The new copy is valid; leave any locked legacy folder for manual cleanup.
                return new LegacyMigrationResult(LegacyMigrationOutcome.Copied, "Legacy folder could not be removed: " + ex.Message);
            }

            return new LegacyMigrationResult(LegacyMigrationOutcome.Copied);
        }
        catch (Exception ex) when (IsStorageException(ex))
        {
            return new LegacyMigrationResult(LegacyMigrationOutcome.Failed, ex.Message);
        }
    }

    private static bool DirectoryHasAnyFiles(string directory)
    {
        try
        {
            return Directory.Exists(directory) &&
                   Directory.GetFiles(directory, "*", SearchOption.AllDirectories).Length > 0;
        }
        catch (Exception ex) when (IsStorageException(ex))
        {
            // When in doubt, assume there is data so we never ignore or overwrite a legacy folder.
            return Directory.Exists(directory);
        }
    }

    private static void RollbackPartialMigration(List<string> createdFiles)
    {
        for (var i = createdFiles.Count - 1; i >= 0; i--)
        {
            try
            {
                if (File.Exists(createdFiles[i]))
                {
                    File.Delete(createdFiles[i]);
                }
            }
            catch
            {
                // Best-effort rollback of files copied during this failed migration attempt.
            }
        }
    }

    private static bool TryPrepareWritableDirectory(string path, out Exception? error)
    {
        try
        {
            Directory.CreateDirectory(path);
            var probePath = Path.Combine(path, $".write-probe-{Guid.NewGuid():N}.tmp");
            File.WriteAllText(probePath, "probe");
            File.Delete(probePath);
            error = null;
            return true;
        }
        catch (Exception ex) when (IsStorageException(ex))
        {
            error = ex;
            return false;
        }
    }

    /// <summary>Loads settings, returning defaults when the file does not exist. Throws DataStoreException if corrupt.</summary>
    public AppSettings LoadSettings()
    {
        var path = SettingsPath;
        if (!File.Exists(path))
        {
            return new AppSettings();
        }

        string json;
        bool wasPlaintext;
        try
        {
            var raw = File.ReadAllText(path);
            json = DecodeLocalText(raw, path, "settings", out wasPlaintext);
        }
        catch (DataStoreException)
        {
            throw;
        }
        catch (Exception ex) when (IsStorageException(ex))
        {
            throw new DataStoreException($"Could not read the settings file '{path}': {ex.Message}", path, ex);
        }

        AppSettings? settings;
        try
        {
            settings = JsonSerializer.Deserialize<AppSettings>(json, StorageJson.Options);
        }
        catch (JsonException ex)
        {
            throw new DataStoreException(
                $"The settings file '{path}' is damaged and could not be read. The file was left unchanged.",
                path,
                ex);
        }

        if (settings is null)
        {
            throw new DataStoreException(
                $"The settings file '{path}' is empty or damaged and could not be read. The file was left unchanged.",
                path);
        }

        // Older settings files may omit recentRuns or contain an explicit null; normalize to an empty list.
        settings.RecentRuns = settings.RecentRuns is null
            ? new List<RunHistoryEntry>()
            : settings.RecentRuns.Where(r => r is not null).ToList();

        // Retain only recent-run history from the last 7 days and migrate legacy plaintext to encrypted storage.
        var pruned = PruneExpiredRecentRuns(settings, DateTimeOffset.UtcNow);
        if (pruned || wasPlaintext)
        {
            try
            {
                SaveSettings(settings);
            }
            catch
            {
                // Loading still succeeds in memory even if rewriting fails (e.g. read-only directory).
            }
        }

        return settings;
    }

    /// <summary>Removes recent-run entries older than <see cref="HistoryLimits.RetentionDays"/> days. Returns true when anything was removed.</summary>
    internal static bool PruneExpiredRecentRuns(AppSettings settings, DateTimeOffset now)
    {
        if (settings.RecentRuns is null || settings.RecentRuns.Count == 0)
        {
            return false;
        }

        var cutoff = now.AddDays(-HistoryLimits.RetentionDays);
        var before = settings.RecentRuns.Count;
        settings.RecentRuns = settings.RecentRuns
            .Where(r => r is not null && r.EndedAt >= cutoff)
            .ToList();
        return settings.RecentRuns.Count != before;
    }

    public void SaveSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var copy = settings.Clone();
        PruneExpiredRecentRuns(copy, DateTimeOffset.UtcNow);
        StorageIO.WriteProtectedJsonFile(SettingsPath, copy);
    }

    /// <summary>
    /// Loads all profiles with their macro files. On a brand-new store, seeds the built-in Default profile
    /// and returns profiles sorted with built-ins first. Throws DataStoreException for corrupt files.
    /// </summary>
    public IReadOnlyList<AppProfile> LoadProfiles()
    {
        string[] files;
        try
        {
            files = Directory.Exists(ProfilesDirectory)
                ? Directory.GetFiles(ProfilesDirectory, "*.json")
                : Array.Empty<string>();
        }
        catch (Exception ex) when (IsStorageException(ex))
        {
            throw new DataStoreException(
                $"Could not read the profiles folder '{ProfilesDirectory}': {ex.Message}",
                ProfilesDirectory,
                ex);
        }

        if (files.Length == 0)
        {
            var seeded = ProfileFactory.CreateSeedProfiles().ToList();
            foreach (var profile in seeded)
            {
                SaveProfile(profile);
            }

            return SortProfiles(seeded);
        }

        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        var profiles = new List<AppProfile>(files.Length);
        foreach (var file in files)
        {
            var profile = ReadProfileFile(file);
            profile.Macros = LoadMacrosFor(profile.Id);
            profiles.Add(profile);
        }

        return SortProfiles(profiles);
    }

    public AppProfile? LoadProfile(string profileId)
    {
        EnsureSafeId(profileId, "Profile");
        var path = ProfilePathFor(profileId);
        if (!File.Exists(path))
        {
            return null;
        }

        var profile = ReadProfileFile(path);
        profile.Macros = LoadMacrosFor(profile.Id);
        return profile;
    }

    public void SaveProfile(AppProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        EnsureSafeId(profile.Id, "Profile");

        var profilePath = ProfilePathFor(profile.Id);
        var macros = profile.Macros ?? new List<MacroDefinition>();
        var macroIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var macro in macros)
        {
            if (macro is null)
            {
                throw new DataStoreException($"Profile '{profile.Name}' contains an empty macro entry.", profilePath);
            }

            EnsureSafeId(macro.Id, "Macro");
            if (!macroIds.Add(macro.Id))
            {
                throw new DataStoreException(
                    $"Profile '{profile.Name}' contains more than one macro with the ID '{macro.Id}'.",
                    profilePath);
            }
        }

        // The profile file holds metadata, clicker settings, and hotkeys only.
        var profileCopy = ModelCloner.CloneProfileWithoutMacros(profile);
        StorageIO.WriteProtectedJsonFile(profilePath, profileCopy, ProfileFileJsonOptions);

        var macroDirectory = MacroDirectoryFor(profile.Id);
        foreach (var macro in macros)
        {
            WriteMacroFile(MacroPathFor(profile.Id, macro.Id), macro, protect: true);
        }

        // Remove macro files that no longer belong to this profile.
        try
        {
            if (Directory.Exists(macroDirectory))
            {
                var expected = new HashSet<string>(
                    macros.Select(m => $"{m.Id}.acmacro"),
                    StringComparer.OrdinalIgnoreCase);
                foreach (var file in Directory.GetFiles(macroDirectory, "*.acmacro"))
                {
                    if (!expected.Contains(Path.GetFileName(file)))
                    {
                        File.Delete(file);
                    }
                }
            }
        }
        catch (Exception ex) when (IsStorageException(ex))
        {
            throw new DataStoreException(
                $"Could not remove old macro files from '{macroDirectory}': {ex.Message}",
                macroDirectory,
                ex);
        }
    }

    /// <summary>Deletes a non-built-in profile and its macro folder. Returns false when the profile is built-in or missing.</summary>
    public bool DeleteProfile(string profileId)
    {
        EnsureSafeId(profileId, "Profile");
        if (IsBuiltInProfileId(profileId))
        {
            return false;
        }

        var profilePath = ProfilePathFor(profileId);
        if (!File.Exists(profilePath))
        {
            return false;
        }

        var profile = ReadProfileFile(profilePath);
        if (profile.IsBuiltIn)
        {
            return false;
        }

        var macroDirectory = MacroDirectoryFor(profileId);
        try
        {
            File.Delete(profilePath);
            if (Directory.Exists(macroDirectory))
            {
                Directory.Delete(macroDirectory, recursive: true);
            }
        }
        catch (Exception ex) when (IsStorageException(ex))
        {
            throw new DataStoreException(
                $"Could not delete the profile '{profile.Name}': {ex.Message}",
                profilePath,
                ex);
        }

        return true;
    }

    /// <summary>Reads a .acmacro file and returns a clone with a fresh id and no trigger binding.</summary>
    public MacroDefinition ImportMacro(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new DataStoreException("Choose a macro file to import.");
        }

        if (!File.Exists(filePath))
        {
            throw new DataStoreException($"The macro file '{filePath}' was not found.", filePath);
        }

        StorageIO.EnsureImportFileSize(filePath);
        var macro = ReadMacroEnvelope(filePath, validateForImport: true, migratePlaintext: false);
        var imported = ModelCloner.CloneMacro(macro);
        var now = DateTimeOffset.UtcNow;
        imported.Id = Guid.NewGuid().ToString("N");
        imported.Trigger = null;
        imported.AdditionalTriggers = new List<HotkeyBinding?>();
        imported.CreatedAt = now;
        imported.UpdatedAt = now;
        imported.Name = macro.Name;
        return imported;
    }

    /// <summary>Writes a single macro as a .acmacro file at the chosen path.</summary>
    public void ExportMacro(MacroDefinition macro, string filePath)
    {
        ArgumentNullException.ThrowIfNull(macro);
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new DataStoreException("Choose a file path to export the macro to.");
        }

        var validation = MacroValidator.Validate(macro);
        if (!validation.IsValid)
        {
            throw new DataStoreException(
                $"The macro cannot be exported because it is not valid: {validation.ErrorSummary}",
                filePath);
        }

        WriteMacroFile(filePath, macro, protect: false);
    }

    public void SaveMacro(string profileId, MacroDefinition macro)
    {
        ArgumentNullException.ThrowIfNull(macro);
        EnsureSafeId(profileId, "Profile");
        EnsureSafeId(macro.Id, "Macro");
        WriteMacroFile(MacroPathFor(profileId, macro.Id), macro, protect: true);
    }

    public void DeleteMacro(string profileId, string macroId)
    {
        EnsureSafeId(profileId, "Profile");
        EnsureSafeId(macroId, "Macro");
        var path = MacroPathFor(profileId, macroId);
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (IsStorageException(ex))
        {
            throw new DataStoreException(
                $"Could not delete the macro file '{path}': {ex.Message}",
                path,
                ex);
        }
    }

    private string ProfilePathFor(string profileId) =>
        Path.Combine(ProfilesDirectory, profileId + ".json");

    private string MacroDirectoryFor(string profileId) =>
        Path.Combine(MacrosDirectory, profileId);

    private string MacroPathFor(string profileId, string macroId) =>
        Path.Combine(MacroDirectoryFor(profileId), macroId + ".acmacro");

    private static bool IsBuiltInProfileId(string profileId) =>
        string.Equals(profileId, ProfileFactory.DefaultProfileId, StringComparison.OrdinalIgnoreCase);

    private static void EnsureSafeId(string? id, string kind)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new DataStoreException($"{kind} ID is missing.");
        }

        if (!ValidationHelpers.IsValidId(id))
        {
            throw new DataStoreException(
                $"The {kind.ToLowerInvariant()} ID '{id}' contains characters that are not allowed. Use only letters, digits, '-' and '_'.");
        }
    }

    private AppProfile ReadProfileFile(string path)
    {
        string json;
        bool wasPlaintext;
        try
        {
            var raw = File.ReadAllText(path);
            json = DecodeLocalText(raw, path, "profile", out wasPlaintext);
        }
        catch (DataStoreException)
        {
            throw;
        }
        catch (Exception ex) when (IsStorageException(ex))
        {
            throw new DataStoreException($"Could not read the profile file '{path}': {ex.Message}", path, ex);
        }

        AppProfile? profile;
        try
        {
            profile = JsonSerializer.Deserialize<AppProfile>(json, StorageJson.Options);
        }
        catch (JsonException ex)
        {
            throw new DataStoreException(
                $"The profile file '{path}' is damaged and could not be read. The file was left unchanged.",
                path,
                ex);
        }

        if (profile is null)
        {
            throw new DataStoreException(
                $"The profile file '{path}' is empty or damaged. The file was left unchanged.",
                path);
        }

        if (!ValidationHelpers.IsValidId(profile.Id))
        {
            throw new DataStoreException(
                $"The profile file '{path}' has a missing or invalid profile ID.",
                path);
        }

        profile.Macros ??= new List<MacroDefinition>();
        if (wasPlaintext)
        {
            TryEncryptLegacyFile(path, json);
        }

        return profile;
    }

    private List<MacroDefinition> LoadMacrosFor(string profileId)
    {
        var macroDirectory = MacroDirectoryFor(profileId);
        var macros = new List<MacroDefinition>();
        if (!Directory.Exists(macroDirectory))
        {
            return macros;
        }

        string[] files;
        try
        {
            files = Directory.GetFiles(macroDirectory, "*.acmacro");
        }
        catch (Exception ex) when (IsStorageException(ex))
        {
            throw new DataStoreException(
                $"Could not read the macro folder '{macroDirectory}': {ex.Message}",
                macroDirectory,
                ex);
        }

        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            macros.Add(ReadMacroEnvelope(file, validateForImport: false, migratePlaintext: true));
        }

        return macros
            .OrderBy(m => m.CreatedAt)
            .ThenBy(m => m.Name ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ThenBy(m => m.Id, StringComparer.Ordinal)
            .ToList();
    }

    private static MacroDefinition ReadMacroEnvelope(string path, bool validateForImport, bool migratePlaintext)
    {
        string json;
        bool wasPlaintext;
        try
        {
            var raw = File.ReadAllText(path);
            json = DecodeLocalText(raw, path, "macro", out wasPlaintext);
        }
        catch (DataStoreException)
        {
            throw;
        }
        catch (Exception ex) when (IsStorageException(ex))
        {
            throw new DataStoreException($"Could not read the macro file '{path}': {ex.Message}", path, ex);
        }

        MacroFileEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<MacroFileEnvelope>(json, StorageJson.Options);
        }
        catch (JsonException ex)
        {
            throw new DataStoreException(
                $"The macro file '{path}' is damaged and could not be read. The file was left unchanged.",
                path,
                ex);
        }

        if (envelope is null)
        {
            throw new DataStoreException(
                $"The macro file '{path}' is empty or damaged. The file was left unchanged.",
                path);
        }

        if (envelope.SchemaVersion != MacroSchemaVersion)
        {
            throw new DataStoreException(
                $"The macro file '{path}' uses unsupported schema version {envelope.SchemaVersion}. This app supports version {MacroSchemaVersion}.",
                path);
        }

        if (envelope.Macro is null)
        {
            throw new DataStoreException($"The macro file '{path}' does not contain a macro.", path);
        }

        if (validateForImport)
        {
            var validation = MacroValidator.Validate(envelope.Macro);
            if (!validation.IsValid)
            {
                throw new DataStoreException(
                    $"The macro file '{path}' is not valid: {validation.ErrorSummary}",
                    path);
            }
        }

        if (wasPlaintext && migratePlaintext)
        {
            TryEncryptLegacyFile(path, json);
        }

        return envelope.Macro;
    }

    private static void WriteMacroFile(string path, MacroDefinition macro, bool protect)
    {
        var envelope = new MacroFileEnvelope
        {
            SchemaVersion = MacroSchemaVersion,
            Macro = ModelCloner.CloneMacro(macro),
        };
        if (protect)
        {
            StorageIO.WriteProtectedJsonFile(path, envelope);
        }
        else
        {
            WriteJsonFile(path, envelope);
        }
    }

    private static string DecodeLocalText(string raw, string path, string kind, out bool wasPlaintext)
    {
        wasPlaintext = !LocalDataProtection.IsProtected(raw);
        if (wasPlaintext)
        {
            return raw;
        }

        try
        {
            return LocalDataProtection.Unprotect(raw);
        }
        catch (DataStoreException ex)
        {
            throw new DataStoreException($"The {kind} file '{path}' could not be decrypted: {ex.Message}", path, ex);
        }
    }

    private static void TryEncryptLegacyFile(string path, string plaintextJson)
    {
        try
        {
            StorageIO.WriteProtectedTextAtomic(path, plaintextJson);
        }
        catch
        {
            // Best effort: the plaintext file is still readable and will be encrypted on the next save.
        }
    }

    private static void WriteJsonFile<T>(string path, T value, JsonSerializerOptions? options = null) =>
        StorageIO.WriteJsonFile(path, value, options);

    private static List<AppProfile> SortProfiles(IEnumerable<AppProfile> profiles) =>
        profiles
            .OrderBy(ProfileSortBucket)
            .ThenBy(p => p.Name ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Name ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(p => p.Id, StringComparer.Ordinal)
            .ToList();

    private static int ProfileSortBucket(AppProfile profile) =>
        profile.Id switch
        {
            ProfileFactory.DefaultProfileId => 0,
            _ => 1,
        };

    private static bool IsStorageException(Exception ex) => StorageIO.IsStorageException(ex);
}
