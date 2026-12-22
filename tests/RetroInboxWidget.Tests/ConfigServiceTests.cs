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
