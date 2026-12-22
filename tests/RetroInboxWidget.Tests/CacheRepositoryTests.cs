using RetroInboxWidget.Core.Data;
using RetroInboxWidget.Core.Models;
using Xunit;

namespace RetroInboxWidget.Tests;

public class CacheRepositoryTests : IDisposable
{
    private readonly string _tempDir;
    private readonly CacheRepository _repo;

    public CacheRepositoryTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "retro-inbox-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _repo = new CacheRepository(Path.Combine(_tempDir, "cache.db"));
    }

    [Fact]
    public void GmailUpsertAndReadState_WorkCorrectly()
    {
        var first = new GmailItem
        {
            AccountKey = "campus",
            MessageId = "m1",
            ThreadId = "t1",
            AccountEmail = "student@students.um.ac.id",
            SourceBadge = "Campus",
            AccountType = "campus",
            SenderName = "Admin UM",
            SenderEmail = "admin@um.ac.id",
            Subject = "Notice 1",
            Snippet = "Important campus notice",
            ReceivedAtUtc = DateTime.UtcNow,
            IsUnread = true,
            WebUrl = "https://mail.google.com"
        };

        var added = _repo.ReplaceGmailAccountItems("campus", [first]);
        Assert.Single(added);
        Assert.Equal(1, _repo.GetGmailUnreadCount());

        _repo.UpdateGmailReadState("campus", "m1", isUnread: false);
        Assert.Equal(0, _repo.GetGmailUnreadCount());
        Assert.Single(_repo.GetGmailItems(unreadOnly: false));
    }

    [Fact]
    public void EOfficeUpsert_PreservesLocalReadStateAndSupportsSearch()
    {
        var item = new EOfficeItem
        {
            ItemKey = "1.1/UN32/2026",
            DateText = "10 Desember 2026",
            ParsedDate = new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc),
            Subject = "Pelatihan UKBIng",
            LetterNumber = "1.1/UN32/2026",
            Sender = "Direktur UPT Balai Bahasa",
            Categories = ["Pelatihan & Lomba"],
            FetchedAtUtc = DateTime.UtcNow
        };

        _repo.UpsertEOfficeItems([item]);
        _repo.SetEOfficeReadState(item.ItemKey, isRead: true);

        // Re-sync the same letter from E-Office; local read state must remain true.
        item.Subject = "Pelatihan UKBIng Batch 2";
        var newlyAdded = _repo.UpsertEOfficeItems([item]);
        Assert.Empty(newlyAdded);

        var loaded = _repo.QueryEOfficeItems(search: "Batch 2", category: "Pelatihan & Lomba");
        Assert.Single(loaded);
        Assert.True(loaded[0].IsRead);
        Assert.Empty(_repo.QueryEOfficeItems(unreadOnly: true));
    }

    [Fact]
    public void NotificationTracking_Deduplicates()
    {
        Assert.False(_repo.HasBeenNotified("gmail", "campus:m1"));
        _repo.MarkNotified("gmail", "campus:m1");
        Assert.True(_repo.HasBeenNotified("gmail", "campus:m1"));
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
            // Ignore temp cleanup locks on Windows.
        }
    }
}
