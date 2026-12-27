using System.Text;
using AutoClicker.Core.Models;
using AutoClicker.Core.Persistence;

namespace AutoClicker.Tests;

public class SettingsHistoryTests
{
    [Fact]
    public void MissingSettingsFile_UsesDefaultsForMiniHudAndRecentRuns()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);

        var settings = store.LoadSettings();

        Assert.False(settings.ShowMiniHud);
        Assert.NotNull(settings.RecentRuns);
        Assert.Empty(settings.RecentRuns);
        Assert.Equal(0, settings.RecordingPreRollSeconds);
        Assert.Null(settings.MiniHudLeft);
        Assert.Null(settings.MiniHudTop);
        Assert.False(settings.MiniHudCompact);
        Assert.Null(settings.AccentColorOverride);
    }

    [Fact]
    public void DefaultAppSettings_HasExpectedNewFieldDefaults()
    {
        var settings = new AppSettings();

        Assert.Equal(RecordingLimits.MinPreRollSeconds, settings.RecordingPreRollSeconds);
        Assert.Equal(0, settings.RecordingPreRollSeconds);
        Assert.Null(settings.MiniHudLeft);
        Assert.Null(settings.MiniHudTop);
        Assert.False(settings.MiniHudCompact);
        Assert.Null(settings.AccentColorOverride);
        Assert.False(settings.ShowMiniHud);
    }

    [Fact]
    public void SaveAndLoadSettings_RoundTripsNewUxFields()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);
        var settings = new AppSettings
        {
            RecordingPreRollSeconds = 3,
            MiniHudLeft = -200.5,
            MiniHudTop = 40,
            MiniHudCompact = true,
            AccentColorOverride = "#7C5CFF",
            ShowMiniHud = true,
        };

        store.SaveSettings(settings);
        var loaded = store.LoadSettings();

        Assert.Equal(3, loaded.RecordingPreRollSeconds);
        Assert.Equal(-200.5, loaded.MiniHudLeft);
        Assert.Equal(40, loaded.MiniHudTop);
        Assert.True(loaded.MiniHudCompact);
        Assert.Equal("#7C5CFF", loaded.AccentColorOverride);
        Assert.True(loaded.ShowMiniHud);
        Assert.NotNull(loaded.RecentRuns);
        Assert.Empty(loaded.RecentRuns);

        var json = LocalDataProtection.Unprotect(File.ReadAllText(temp.Combine("settings.json")));
        Assert.Contains("\"recordingPreRollSeconds\": 3", json);
        Assert.Contains("\"miniHudLeft\": -200.5", json);
        Assert.Contains("\"miniHudTop\": 40", json);
        Assert.Contains("\"miniHudCompact\": true", json);
        Assert.Contains("\"accentColorOverride\": \"#7C5CFF\"", json);

        // Null values round-trip as null rather than reverting or corrupting.
        var cleared = new AppSettings
        {
            RecordingPreRollSeconds = 0,
            MiniHudLeft = null,
            MiniHudTop = null,
            MiniHudCompact = false,
            AccentColorOverride = null,
        };
        store.SaveSettings(cleared);
        var reloaded = store.LoadSettings();
        Assert.Equal(0, reloaded.RecordingPreRollSeconds);
        Assert.Null(reloaded.MiniHudLeft);
        Assert.Null(reloaded.MiniHudTop);
        Assert.False(reloaded.MiniHudCompact);
        Assert.Null(reloaded.AccentColorOverride);
    }

    [Fact]
    public void ExplicitNullAccentAndHudCoordinates_LoadAsNull()
    {
        using var temp = new TempDirectory();
        var settingsPath = temp.Combine("settings.json");
        File.WriteAllText(
            settingsPath,
            "{ \"recordingPreRollSeconds\": 5, \"miniHudLeft\": null, \"miniHudTop\": null, \"miniHudCompact\": true, \"accentColorOverride\": null }",
            new UTF8Encoding(false));

        var store = new AppDataStore(temp.Path);
        var loaded = store.LoadSettings();

        Assert.Equal(5, loaded.RecordingPreRollSeconds);
        Assert.Null(loaded.MiniHudLeft);
        Assert.Null(loaded.MiniHudTop);
        Assert.True(loaded.MiniHudCompact);
        Assert.Null(loaded.AccentColorOverride);
    }

    [Fact]
    public void Clone_CopiesNewFieldsIndependently()
    {
        var original = new AppSettings
        {
            RecordingPreRollSeconds = 3,
            MiniHudLeft = -200.5,
            MiniHudTop = 40,
            MiniHudCompact = true,
            AccentColorOverride = "#7C5CFF",
        };

        var clone = original.Clone();

        Assert.Equal(3, clone.RecordingPreRollSeconds);
        Assert.Equal(-200.5, clone.MiniHudLeft);
        Assert.Equal(40, clone.MiniHudTop);
        Assert.True(clone.MiniHudCompact);
        Assert.Equal("#7C5CFF", clone.AccentColorOverride);

        clone.RecordingPreRollSeconds = 1;
        clone.MiniHudLeft = 10;
        clone.MiniHudTop = null;
        clone.MiniHudCompact = false;
        clone.AccentColorOverride = "#000000";

        Assert.Equal(3, original.RecordingPreRollSeconds);
        Assert.Equal(-200.5, original.MiniHudLeft);
        Assert.Equal(40, original.MiniHudTop);
        Assert.True(original.MiniHudCompact);
        Assert.Equal("#7C5CFF", original.AccentColorOverride);

        // Clone of default values keeps null/0/false.
        var defaultsClone = new AppSettings().Clone();
        Assert.Equal(0, defaultsClone.RecordingPreRollSeconds);
        Assert.Null(defaultsClone.MiniHudLeft);
        Assert.Null(defaultsClone.MiniHudTop);
        Assert.False(defaultsClone.MiniHudCompact);
        Assert.Null(defaultsClone.AccentColorOverride);
    }

    [Fact]
    public void SaveAndLoadSettings_RoundTripsMiniHudAndRecentRuns()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);
        var started = DateTimeOffset.UtcNow.AddMinutes(-10);
        var settings = new AppSettings
        {
            ActiveProfileId = "default",
            Theme = ThemePreference.Dracula,
            ShowMiniHud = true,
            UseTrayIcon = false,
            LastSelectedTab = "workbench",
            RecentRuns = new List<RunHistoryEntry>
            {
                new()
                {
                    Id = "run-1",
                    StartedAt = started,
                    EndedAt = started.AddSeconds(12.5),
                    Mode = "Auto Clicker",
                    ProfileName = "Default",
                    TargetName = null,
                    ClickCount = 250,
                    DurationMs = 12_500,
                    AverageCps = 20.0,
                    PeakCps = 20.4,
                    Outcome = "Completed",
                },
                new()
                {
                    Id = "run-2",
                    StartedAt = started.AddMinutes(1),
                    EndedAt = started.AddMinutes(1).AddMilliseconds(800),
                    Mode = "Macro",
                    ProfileName = "Default",
                    TargetName = "Tap F",
                    ClickCount = 1,
                    DurationMs = 800,
                    AverageCps = 1.25,
                    PeakCps = 2.5,
                    Outcome = "Stopped",
                },
                new()
                {
                    Id = "run-3",
                    StartedAt = started.AddMinutes(2),
                    EndedAt = started.AddMinutes(2).AddMilliseconds(300),
                    Mode = "Hold-to-Repeat",
                    ProfileName = "Studio",
                    TargetName = "Hold to Repeat",
                    ClickCount = 4,
                    DurationMs = 300,
                    AverageCps = 13.33,
                    PeakCps = 15.0,
                    Outcome = "Error",
                },
            },
        };

        store.SaveSettings(settings);
        var loaded = store.LoadSettings();

        Assert.True(loaded.ShowMiniHud);
        Assert.Equal("default", loaded.ActiveProfileId);
        Assert.Equal(ThemePreference.Dracula, loaded.Theme);
        Assert.Equal("workbench", loaded.LastSelectedTab);
        Assert.Equal(3, loaded.RecentRuns.Count);

        for (var i = 0; i < settings.RecentRuns.Count; i++)
        {
            var expected = settings.RecentRuns[i];
            var actual = loaded.RecentRuns[i];
            Assert.Equal(expected.Id, actual.Id);
            Assert.Equal(expected.StartedAt, actual.StartedAt);
            Assert.Equal(expected.EndedAt, actual.EndedAt);
            Assert.Equal(expected.Mode, actual.Mode);
            Assert.Equal(expected.ProfileName, actual.ProfileName);
            Assert.Equal(expected.TargetName, actual.TargetName);
            Assert.Equal(expected.ClickCount, actual.ClickCount);
            Assert.Equal(expected.DurationMs, actual.DurationMs);
            Assert.Equal(expected.AverageCps, actual.AverageCps);
            Assert.Equal(expected.PeakCps, actual.PeakCps);
            Assert.Equal(expected.Outcome, actual.Outcome);
        }

        var json = LocalDataProtection.Unprotect(File.ReadAllText(temp.Combine("settings.json")));
        Assert.Contains("\"showMiniHud\": true", json);
        Assert.Contains("\"recentRuns\"", json);
    }

    [Fact]
    public void OldSettingsJsonWithoutNewFields_LoadsWithDefaults()
    {
        using var temp = new TempDirectory();
        var settingsPath = temp.Combine("settings.json");
        File.WriteAllText(
            settingsPath,
            "{\n  \"activeProfileId\": \"default\",\n  \"theme\": \"dark\",\n  \"useTrayIcon\": false,\n  \"minimizeToTrayOnClose\": false,\n  \"lastSelectedTab\": \"macro\"\n}",
            new UTF8Encoding(false));

        var store = new AppDataStore(temp.Path);
        var loaded = store.LoadSettings();

        Assert.Equal("default", loaded.ActiveProfileId);
        Assert.Equal(ThemePreference.Dark, loaded.Theme);
        Assert.False(loaded.UseTrayIcon);
        Assert.False(loaded.MinimizeToTrayOnClose);
        Assert.Equal("macro", loaded.LastSelectedTab);
        Assert.False(loaded.ShowMiniHud);
        Assert.NotNull(loaded.RecentRuns);
        Assert.Empty(loaded.RecentRuns);
        Assert.Equal(0, loaded.RecordingPreRollSeconds);
        Assert.Null(loaded.MiniHudLeft);
        Assert.Null(loaded.MiniHudTop);
        Assert.False(loaded.MiniHudCompact);
        Assert.Null(loaded.AccentColorOverride);
    }

    [Fact]
    public void ExplicitNullRecentRuns_IsNormalizedToEmptyList()
    {
        using var temp = new TempDirectory();
        var settingsPath = temp.Combine("settings.json");
        File.WriteAllText(
            settingsPath,
            "{ \"activeProfileId\": \"default\", \"showMiniHud\": true, \"recentRuns\": null }",
            new UTF8Encoding(false));

        var store = new AppDataStore(temp.Path);
        var loaded = store.LoadSettings();

        Assert.True(loaded.ShowMiniHud);
        Assert.NotNull(loaded.RecentRuns);
        Assert.Empty(loaded.RecentRuns);
    }

    [Fact]
    public void RecentRunsContainingNullEntry_IsNormalizedSafely()
    {
        using var temp = new TempDirectory();
        var settingsPath = temp.Combine("settings.json");
        File.WriteAllText(
            settingsPath,
            "{ \"recentRuns\": [ null, { \"id\": \"kept\", \"mode\": \"Macro\", \"clickCount\": 7 } ] }",
            new UTF8Encoding(false));

        var store = new AppDataStore(temp.Path);
        var loaded = store.LoadSettings();

        var entry = Assert.Single(loaded.RecentRuns);
        Assert.Equal("kept", entry.Id);
        Assert.Equal(7, entry.ClickCount);
    }

    [Fact]
    public void Clone_DeepCopiesRecentRuns()
    {
        var started = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        var original = new AppSettings
        {
            ShowMiniHud = true,
            RecentRuns = new List<RunHistoryEntry>
            {
                new()
                {
                    Id = "original-run",
                    StartedAt = started,
                    EndedAt = started.AddSeconds(1),
                    Mode = "Macro",
                    TargetName = "Combo",
                    ClickCount = 5,
                    Outcome = "Completed",
                },
            },
        };

        var clone = original.Clone();

        Assert.True(clone.ShowMiniHud);
        Assert.NotSame(original.RecentRuns, clone.RecentRuns);
        Assert.Equal(original.RecentRuns.Count, clone.RecentRuns.Count);
        Assert.NotSame(original.RecentRuns[0], clone.RecentRuns[0]);
        Assert.Equal(original.RecentRuns[0].Id, clone.RecentRuns[0].Id);
        Assert.Equal(original.RecentRuns[0].ClickCount, clone.RecentRuns[0].ClickCount);

        clone.RecentRuns[0].ClickCount = 999;
        clone.RecentRuns[0].Outcome = "Error";
        clone.RecentRuns.Add(new RunHistoryEntry { Id = "clone-run" });
        clone.ShowMiniHud = false;

        Assert.Single(original.RecentRuns);
        Assert.Equal(5, original.RecentRuns[0].ClickCount);
        Assert.Equal("Completed", original.RecentRuns[0].Outcome);
        Assert.True(original.ShowMiniHud);
    }
}
