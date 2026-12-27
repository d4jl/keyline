namespace AutoClicker.Core.Persistence;

/// <summary>Outcome of attempting to copy a legacy data folder into a new data folder.</summary>
public enum LegacyMigrationOutcome
{
    /// <summary>No legacy folder exists or it contains no files; nothing was copied.</summary>
    NoLegacyData,

    /// <summary>The new folder already contains files; nothing was copied so newer data is never overwritten.</summary>
    NewDirectoryHasFiles,

    /// <summary>Legacy files were copied into the new folder.</summary>
    Copied,

    /// <summary>Copying failed; any partial copy was rolled back and the legacy folder was left untouched.</summary>
    Failed,
}

/// <summary>Result of <see cref="AppDataStore.MigrateLegacyDataDirectory"/>.</summary>
public sealed record LegacyMigrationResult(LegacyMigrationOutcome Outcome, string? ErrorMessage = null)
{
    public bool IsSuccess => Outcome != LegacyMigrationOutcome.Failed;
}
