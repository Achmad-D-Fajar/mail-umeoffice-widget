using Inbox.Core.Services;
using Xunit;

namespace Inbox.Tests;

public class ConfigServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly ConfigService _service;

    public ConfigServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "inbox-cfg-" + Guid.NewGuid().ToString("N"));
        _service = new ConfigService(new AppPaths(_tempDir));
    }

    [Fact]
    public void EnsureDefaults_SeedsConfigFiltersAndThemes()
    {
        _service.EnsureDefaults();

        Assert.True(File.Exists(_service.Paths.ConfigPath));
        Assert.True(File.Exists(_service.Paths.FiltersPath));

        var themes = _service.LoadAvailableThemes();
        Assert.True(themes.Count >= 5);
        Assert.Contains(themes, t => t.Name == "warm-win95");
        Assert.Contains(themes, t => t.Name == "classic-win95");
        Assert.Contains(themes, t => t.Name == "amber-crt");
        Assert.Contains(themes, t => t.Name == "throwback-ryb-aero");
        Assert.Contains(themes, t => t.Name == "throwback-ryb-contrast");

        var aero = _service.LoadTheme("throwback-ryb-aero");
        Assert.Equal("Throwback RYB 85 (Aero Dark)", aero.DisplayName);
        Assert.Equal("#282A30", aero.Chrome);
        Assert.Equal("#1E1F24", aero.Surface);
        Assert.Equal("#C8123B", aero.TitleBarStart);
        Assert.Equal("#FFD447", aero.Accent);
        Assert.Equal("#0031A7", aero.SelectionBg);

        var contrast = _service.LoadTheme("throwback-ryb-contrast");
        Assert.Equal("Throwback RYB 85 (Flat Contrast)", contrast.DisplayName);
        Assert.Equal("#0B1B4D", contrast.Chrome);
        Assert.Equal("#061030", contrast.Surface);
        Assert.Equal("#C8123B", contrast.TitleBarStart);
        Assert.Equal("#C8123B", contrast.TitleBarEnd);
        Assert.Equal("#F5C368", contrast.Accent);
        Assert.Equal("#0031A7", contrast.SelectionBg);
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
