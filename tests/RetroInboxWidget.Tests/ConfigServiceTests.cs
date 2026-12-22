using RetroInboxWidget.Core.Services;
using Xunit;

namespace RetroInboxWidget.Tests;

public class ConfigServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly ConfigService _service;

    public ConfigServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "retro-inbox-cfg-" + Guid.NewGuid().ToString("N"));
        _service = new ConfigService(new AppPaths(_tempDir));
    }

    [Fact]
    public void EnsureDefaults_SeedsConfigFiltersAndThemes()
    {
        _service.EnsureDefaults();

        Assert.True(File.Exists(_service.Paths.ConfigPath));
        Assert.True(File.Exists(_service.Paths.FiltersPath));

        var themes = _service.LoadAvailableThemes();
        Assert.True(themes.Count >= 3);
        Assert.Contains(themes, t => t.Name == "warm-win95");
        Assert.Contains(themes, t => t.Name == "classic-win95");
        Assert.Contains(themes, t => t.Name == "amber-crt");
    }

    [Fact]
    public void SenderOverrides_RoundTripAndReplaceOpposingList()
    {
        _service.AddSenderPriorityOverride("alerts@example.com");
        var afterPriority = _service.LoadFilters();
        Assert.Contains("alerts@example.com", afterPriority.AlwaysImportantSenders);

        _service.AddSenderIgnoreOverride("alerts@example.com");
        var afterIgnore = _service.LoadFilters();
        Assert.DoesNotContain("alerts@example.com", afterIgnore.AlwaysImportantSenders);
        Assert.Contains("alerts@example.com", afterIgnore.AlwaysIgnoreSenders);
    }

    [Fact]
    public void AddAndRemovePersonalAccounts_PreservePrimaryKeysAndRenumberLabels()
    {
        var config = _service.LoadConfig();
        Assert.Equal("Campus Email", config.GmailAccounts[0].DisplayLabel);
        Assert.Equal("Personal Email 1", config.GmailAccounts[1].DisplayLabel);

        var p2 = _service.AddPersonalAccount(config);
        var p3 = _service.AddPersonalAccount(config);
        Assert.Equal("personal-2", p2.Key);
        Assert.Equal("Personal Email 2", p2.DisplayLabel);
        Assert.Equal("personal-3", p3.Key);
        Assert.Equal("Personal Email 3", p3.DisplayLabel);

        Assert.False(_service.RemovePersonalAccount(config, "campus"));
        Assert.False(_service.RemovePersonalAccount(config, "personal"));
        Assert.True(_service.RemovePersonalAccount(config, p2.Key));

        Assert.Equal("personal", config.GmailAccounts[1].Key);
        Assert.Equal("Personal Email 1", config.GmailAccounts[1].DisplayLabel);
        Assert.Equal("personal-3", config.GmailAccounts[2].Key);
        Assert.Equal("Personal Email 2", config.GmailAccounts[2].DisplayLabel);
    }

    [Fact]
    public void LoadConfig_NormalizesLegacyLabelsWithoutChangingKeys()
    {
        _service.Paths.EnsureDirectories();
        File.WriteAllText(_service.Paths.ConfigPath, """
            {
              "GmailAccounts": [
                { "Key": "campus", "DisplayLabel": "Campus", "AccountType": "campus", "Email": "", "Enabled": true },
                { "Key": "personal", "DisplayLabel": "Personal", "AccountType": "personal", "Email": "", "Enabled": true }
              ]
            }
            """);

        var loaded = _service.LoadConfig();
        Assert.Equal("campus", loaded.GmailAccounts[0].Key);
        Assert.Equal("Campus Email", loaded.GmailAccounts[0].DisplayLabel);
        Assert.Equal("personal", loaded.GmailAccounts[1].Key);
        Assert.Equal("Personal Email 1", loaded.GmailAccounts[1].DisplayLabel);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Ignore temp cleanup locks.
        }
    }
}
