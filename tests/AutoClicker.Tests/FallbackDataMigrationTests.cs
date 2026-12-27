using System.Text;
using AutoClicker.Core.Persistence;

namespace AutoClicker.Tests;

public class FallbackDataMigrationTests
{
    private static void WriteFile(string root, string relativePath, string contents)
    {
        var fullPath = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(fullPath, contents, new UTF8Encoding(false));
    }

    [Fact]
    public void Migrate_CopiesNestedFilesWhenNewDirectoryIsMissing()
    {
        using var temp = new TempDirectory();
        var legacy = temp.Combine("appdata", "AutoClicker");
        var newDir = temp.Combine("appdata", "Keyline");
        WriteFile(legacy, "settings.json", "{\"theme\":\"dark\"}");
        WriteFile(legacy, "profiles/default.json", "{\"id\":\"default\"}");
        WriteFile(legacy, "macros/default/m1.acmacro", "{\"schemaVersion\":1}");
        WriteFile(legacy, "nested/deep/file.txt", "legacy payload");

        var result = AppDataStore.MigrateLegacyDataDirectory(legacy, newDir);

        Assert.Equal(LegacyMigrationOutcome.Copied, result.Outcome);
        Assert.True(result.IsSuccess);
        Assert.Null(result.ErrorMessage);
        Assert.Equal("{\"theme\":\"dark\"}", File.ReadAllText(Path.Combine(newDir, "settings.json")));
        Assert.Equal("{\"id\":\"default\"}", File.ReadAllText(Path.Combine(newDir, "profiles", "default.json")));
        Assert.Equal("{\"schemaVersion\":1}", File.ReadAllText(Path.Combine(newDir, "macros", "default", "m1.acmacro")));
        Assert.Equal("legacy payload", File.ReadAllText(Path.Combine(newDir, "nested", "deep", "file.txt")));

        // The legacy folder is removed after the verified copy.
        Assert.False(Directory.Exists(legacy));
    }

    [Fact]
    public void Migrate_CopiesWhenNewDirectoryExistsButHasNoFiles()
    {
        using var temp = new TempDirectory();
        var legacy = temp.Combine("appdata", "AutoClicker");
        var newDir = temp.Combine("appdata", "Keyline");
        WriteFile(legacy, "settings.json", "legacy settings");
        Directory.CreateDirectory(Path.Combine(newDir, "empty", "subfolder"));

        var result = AppDataStore.MigrateLegacyDataDirectory(legacy, newDir);

        Assert.Equal(LegacyMigrationOutcome.Copied, result.Outcome);
        Assert.Equal("legacy settings", File.ReadAllText(Path.Combine(newDir, "settings.json")));
        Assert.False(Directory.Exists(legacy));
    }

    [Fact]
    public void Migrate_DoesNothingWhenNewDirectoryAlreadyHasContent()
    {
        using var temp = new TempDirectory();
        var legacy = temp.Combine("appdata", "AutoClicker");
        var newDir = temp.Combine("appdata", "Keyline");
        WriteFile(legacy, "settings.json", "old settings");
        WriteFile(legacy, "legacy-only.json", "legacy only");
        WriteFile(legacy, "profiles/default.json", "old profile");
        WriteFile(newDir, "settings.json", "new settings");
        WriteFile(newDir, "profiles/default.json", "new profile");

        var result = AppDataStore.MigrateLegacyDataDirectory(legacy, newDir);

        Assert.Equal(LegacyMigrationOutcome.NewDirectoryHasFiles, result.Outcome);
        Assert.True(result.IsSuccess);
        Assert.Equal("new settings", File.ReadAllText(Path.Combine(newDir, "settings.json")));
        Assert.Equal("new profile", File.ReadAllText(Path.Combine(newDir, "profiles", "default.json")));
        Assert.False(File.Exists(Path.Combine(newDir, "legacy-only.json")));
        Assert.Equal("old settings", File.ReadAllText(Path.Combine(legacy, "settings.json")));
        Assert.Equal("legacy only", File.ReadAllText(Path.Combine(legacy, "legacy-only.json")));
    }

    [Fact]
    public void Migrate_NoLegacyDirectoryOrEmptyLegacy_ReturnsNoLegacyData()
    {
        using var temp = new TempDirectory();
        var legacy = temp.Combine("appdata", "AutoClicker");
        var newDir = temp.Combine("appdata", "Keyline");

        var noLegacy = AppDataStore.MigrateLegacyDataDirectory(legacy, newDir);
        Assert.Equal(LegacyMigrationOutcome.NoLegacyData, noLegacy.Outcome);
        Assert.True(noLegacy.IsSuccess);
        Assert.False(Directory.Exists(newDir));

        Directory.CreateDirectory(Path.Combine(legacy, "empty-subfolder"));
        var emptyLegacy = AppDataStore.MigrateLegacyDataDirectory(legacy, newDir);
        Assert.Equal(LegacyMigrationOutcome.NoLegacyData, emptyLegacy.Outcome);
        Assert.False(Directory.Exists(newDir));
        Assert.True(Directory.Exists(legacy));
    }

    [Fact]
    public void Migrate_SameDirectory_ReturnsNoLegacyData()
    {
        using var temp = new TempDirectory();
        var dir = temp.Combine("same");
        WriteFile(dir, "settings.json", "data");

        var result = AppDataStore.MigrateLegacyDataDirectory(dir, dir);

        Assert.Equal(LegacyMigrationOutcome.NoLegacyData, result.Outcome);
        Assert.Equal("data", File.ReadAllText(Path.Combine(dir, "settings.json")));
    }

    [Fact]
    public void Migrate_WhenNewDirectoryPathIsBlockedByFile_ReturnsFailedAndTouchesNothing()
    {
        using var temp = new TempDirectory();
        var legacy = temp.Combine("appdata", "AutoClicker");
        var newDir = temp.Combine("appdata", "Keyline");
        WriteFile(legacy, "settings.json", "legacy settings");
        Directory.CreateDirectory(temp.Combine("appdata"));
        File.WriteAllText(newDir, "blocking file");

        var result = AppDataStore.MigrateLegacyDataDirectory(legacy, newDir);

        Assert.Equal(LegacyMigrationOutcome.Failed, result.Outcome);
        Assert.False(result.IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
        Assert.Equal("blocking file", File.ReadAllText(newDir));
        Assert.Equal("legacy settings", File.ReadAllText(Path.Combine(legacy, "settings.json")));
    }

    [Fact]
    public void Migrate_CopyFailure_RollsBackPartialCopyAndLeavesLegacyIntact()
    {
        using var temp = new TempDirectory();
        var legacy = temp.Combine("appdata", "AutoClicker");
        var newDir = temp.Combine("appdata", "Keyline");
        WriteFile(legacy, "a.txt", "alpha");
        WriteFile(legacy, "b.txt", "beta");

        LegacyMigrationResult result;
        using (var lockStream = new FileStream(Path.Combine(legacy, "a.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            result = AppDataStore.MigrateLegacyDataDirectory(legacy, newDir);
        }

        Assert.Equal(LegacyMigrationOutcome.Failed, result.Outcome);
        Assert.False(result.IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));

        // Any files copied before the failure were rolled back.
        if (Directory.Exists(newDir))
        {
            Assert.Empty(Directory.GetFiles(newDir, "*", SearchOption.AllDirectories));
        }

        Assert.Equal("alpha", File.ReadAllText(Path.Combine(legacy, "a.txt")));
        Assert.Equal("beta", File.ReadAllText(Path.Combine(legacy, "b.txt")));
    }

    [Fact]
    public void ResolveFallback_NoLegacy_ReturnsAndCreatesKeylineDirectory()
    {
        using var temp = new TempDirectory();
        var appDataRoot = temp.Combine("appdata");
        Directory.CreateDirectory(appDataRoot);

        var resolved = AppDataStore.ResolveFallbackDataDirectory(appDataRoot);

        Assert.Equal(Path.Combine(appDataRoot, "Keyline"), resolved);
        Assert.True(Directory.Exists(resolved));
        Assert.False(Directory.Exists(Path.Combine(appDataRoot, "AutoClicker")));
        Assert.Empty(Directory.GetFiles(resolved, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void ResolveFallback_MigratesLegacyDataIntoKeyline()
    {
        using var temp = new TempDirectory();
        var appDataRoot = temp.Combine("appdata");
        var legacy = Path.Combine(appDataRoot, "AutoClicker");
        WriteFile(legacy, "settings.json", "legacy settings");
        WriteFile(legacy, "profiles\\default.json", "legacy profile");

        var resolved = AppDataStore.ResolveFallbackDataDirectory(appDataRoot);

        var keyline = Path.Combine(appDataRoot, "Keyline");
        Assert.Equal(keyline, resolved);
        Assert.Equal("legacy settings", File.ReadAllText(Path.Combine(keyline, "settings.json")));
        Assert.Equal("legacy profile", File.ReadAllText(Path.Combine(keyline, "profiles", "default.json")));

        // Legacy folder is deleted after verified migration.
        Assert.False(Directory.Exists(legacy));

        // Calling again is stable and does not overwrite newer data in Keyline.
        File.WriteAllText(Path.Combine(keyline, "settings.json"), "newer settings");
        var again = AppDataStore.ResolveFallbackDataDirectory(appDataRoot);
        Assert.Equal(keyline, again);
        Assert.Equal("newer settings", File.ReadAllText(Path.Combine(keyline, "settings.json")));
    }

    [Fact]
    public void ResolveFallback_ExistingKeylineContentWinsOverLegacy()
    {
        using var temp = new TempDirectory();
        var appDataRoot = temp.Combine("appdata");
        var legacy = Path.Combine(appDataRoot, "AutoClicker");
        var keyline = Path.Combine(appDataRoot, "Keyline");
        WriteFile(legacy, "settings.json", "legacy settings");
        WriteFile(legacy, "legacy-only.json", "legacy only");
        WriteFile(keyline, "settings.json", "current settings");

        var resolved = AppDataStore.ResolveFallbackDataDirectory(appDataRoot);

        Assert.Equal(keyline, resolved);
        Assert.Equal("current settings", File.ReadAllText(Path.Combine(keyline, "settings.json")));
        Assert.False(File.Exists(Path.Combine(keyline, "legacy-only.json")));
        Assert.Equal("legacy settings", File.ReadAllText(Path.Combine(legacy, "settings.json")));
    }

    [Fact]
    public void ResolveFallback_KeylineBlocked_UsesLegacyWhenItHasFilesOtherwiseThrows()
    {
        using var temp = new TempDirectory();
        var appDataRoot = temp.Combine("appdata");
        var legacy = Path.Combine(appDataRoot, "AutoClicker");
        var keylinePath = Path.Combine(appDataRoot, "Keyline");
        WriteFile(legacy, "settings.json", "legacy settings");
        Directory.CreateDirectory(appDataRoot);
        File.WriteAllText(keylinePath, "blocking file");

        var resolved = AppDataStore.ResolveFallbackDataDirectory(appDataRoot);
        Assert.Equal(legacy, resolved);
        Assert.Equal("legacy settings", File.ReadAllText(Path.Combine(legacy, "settings.json")));
        Assert.Equal("blocking file", File.ReadAllText(keylinePath));

        // Without any legacy files there is no usable fallback, so resolution fails clearly.
        using var temp2 = new TempDirectory();
        var appDataRoot2 = temp2.Combine("appdata");
        Directory.CreateDirectory(appDataRoot2);
        File.WriteAllText(Path.Combine(appDataRoot2, "Keyline"), "blocking file");
        Assert.Throws<DataStoreException>(() => AppDataStore.ResolveFallbackDataDirectory(appDataRoot2));
        Assert.Throws<DataStoreException>(() => AppDataStore.ResolveFallbackDataDirectory("   "));
    }

    [Fact]
    public void ResolveFallback_MigrationFailure_FallsBackToLegacySoExistingDataIsFound()
    {
        using var temp = new TempDirectory();
        var appDataRoot = temp.Combine("appdata");
        var legacy = Path.Combine(appDataRoot, "AutoClicker");
        var keyline = Path.Combine(appDataRoot, "Keyline");
        WriteFile(legacy, "settings.json", "legacy settings");
        WriteFile(legacy, "locked.txt", "locked legacy");

        string resolved;
        using (var lockStream = new FileStream(Path.Combine(legacy, "locked.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            resolved = AppDataStore.ResolveFallbackDataDirectory(appDataRoot);
        }

        Assert.Equal(legacy, resolved);
        Assert.Equal("legacy settings", File.ReadAllText(Path.Combine(legacy, "settings.json")));
        Assert.Equal("locked legacy", File.ReadAllText(Path.Combine(legacy, "locked.txt")));

        // The partially populated Keyline folder was rolled back so it cannot masquerade as complete.
        if (Directory.Exists(keyline))
        {
            Assert.Empty(Directory.GetFiles(keyline, "*", SearchOption.AllDirectories));
        }

        // After the blocker is gone, a later launch migrates successfully and removes the legacy folder.
        var resolvedAgain = AppDataStore.ResolveFallbackDataDirectory(appDataRoot);
        Assert.Equal(keyline, resolvedAgain);
        Assert.Equal("legacy settings", File.ReadAllText(Path.Combine(keyline, "settings.json")));
        Assert.False(Directory.Exists(legacy));
    }
}
