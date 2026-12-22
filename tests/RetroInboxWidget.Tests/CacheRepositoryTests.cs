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

    [Fact]
    public void GmailAccountAndVerificationFiltering_WorkCorrectly()
    {
        var campusNormal = new GmailItem
        {
            AccountKey = "campus", MessageId = "c1", ThreadId = "tc1",
            AccountEmail = "student@students.um.ac.id", SourceBadge = "Campus Email", AccountType = "campus",
            SenderName = "Admin UM", SenderEmail = "admin@um.ac.id", Subject = "Campus notice",
            ReceivedAtUtc = DateTime.UtcNow, IsUnread = true, IsVerification = false
        };
        var campusCode = new GmailItem
        {
            AccountKey = "campus", MessageId = "c2", ThreadId = "tc2",
            AccountEmail = "student@students.um.ac.id", SourceBadge = "Campus Email", AccountType = "campus",
            SenderName = "GitHub", SenderEmail = "noreply@github.com", Subject = "Your verification code 123456",
            ReceivedAtUtc = DateTime.UtcNow, IsUnread = true, IsVerification = true, ExtractedCode = "123456"
        };
        var personalNormal = new GmailItem
        {
            AccountKey = "personal", MessageId = "p1", ThreadId = "tp1",
            AccountEmail = "personal@gmail.com", SourceBadge = "Personal Email 1", AccountType = "personal",
            SenderName = "Friend", SenderEmail = "friend@example.com", Subject = "Dinner?",
            ReceivedAtUtc = DateTime.UtcNow, IsUnread = true, IsVerification = false
        };

        _repo.ReplaceGmailAccountItems("campus", [campusNormal, campusCode]);
        _repo.ReplaceGmailAccountItems("personal", [personalNormal]);

        Assert.Equal(3, _repo.GetGmailUnreadCount());
        Assert.Equal(2, _repo.GetGmailUnreadCount(excludeVerification: true));
        Assert.Equal(1, _repo.GetGmailUnreadCount(accountKey: "personal", excludeVerification: true));
        Assert.Equal(1, _repo.GetVerificationUnreadCount());
        Assert.Single(_repo.GetVerificationGmailItems(accountKey: "campus"));
        Assert.Empty(_repo.GetVerificationGmailItems(accountKey: "personal"));
    }

    [Fact]
    public void LegacyGmailSchema_MigratesVerificationColumnsAutomatically()
    {
        var legacyDb = Path.Combine(_tempDir, "legacy.db");
        using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={legacyDb}"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE gmail_items (
                    account_key TEXT NOT NULL, message_id TEXT NOT NULL, thread_id TEXT NOT NULL,
                    account_email TEXT NOT NULL, source_badge TEXT NOT NULL, account_type TEXT NOT NULL,
                    sender_name TEXT NOT NULL, sender_email TEXT NOT NULL, subject TEXT NOT NULL,
                    snippet TEXT NOT NULL, body_html TEXT NOT NULL, body_plain TEXT NOT NULL,
                    received_at_utc TEXT NOT NULL, is_unread INTEGER NOT NULL, web_url TEXT NOT NULL,
                    has_attachments INTEGER NOT NULL, matched_rule TEXT NOT NULL,
                    PRIMARY KEY (account_key, message_id)
                );
                INSERT INTO gmail_items VALUES (
                    'campus', 'm1', 't1', 'student@students.um.ac.id', 'Campus', 'campus',
                    'GitHub', 'noreply@github.com', 'Your sudo verification code 654321',
                    'Code 654321', '', 'Code 654321', '2026-12-22T00:00:00Z', 1,
                    'https://mail.google.com', 0, 'match'
                );
                """;
            cmd.ExecuteNonQuery();
        }

        var migrated = new CacheRepository(legacyDb);
        migrated.ReclassifyCachedGmail(
            RetroInboxWidget.Core.Services.ConfigService.CreateDefaultFilters(),
            new RetroInboxWidget.Core.Services.GmailFilterEngine());

        var codes = migrated.GetVerificationGmailItems();
        Assert.Single(codes);
        Assert.Equal("654321", codes[0].ExtractedCode);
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
