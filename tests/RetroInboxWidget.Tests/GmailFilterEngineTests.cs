using RetroInboxWidget.Core.Models;
using RetroInboxWidget.Core.Services;
using Xunit;

namespace RetroInboxWidget.Tests;

public class GmailFilterEngineTests
{
    private readonly GmailFilterEngine _engine = new();
    private readonly FilterConfig _config = ConfigService.CreateDefaultFilters();

    [Theory]
    [InlineData("E-Office UM <no-reply@um.ac.id>", "Koordinasi Magang di Taiwan Program 6+6 Bulan", "")]
    [InlineData("Event UM <event@um.ac.id>", "Undangan Kuliah Tamu Internasional", "list-unsubscribe")]
    [InlineData("Admin UM <admin@um.ac.id>", "Pengisian Monevjar Akhir dan EPBM Semester 2026/2027", "")]
    [InlineData("Dosen Pengampu <lecturer@students.um.ac.id>", "Jadwal UAS Mata Kuliah", "")]
    [InlineData("Google Classroom <no-reply@classroom.google.com>", "New announcement: Tugas Akhir", "list-unsubscribe")]
    [InlineData("GitHub <noreply@github.com>", "Your GitHub sudo verification code", "")]
    [InlineData("Campus Friend <friend@example.org>", "Boleh minta catatan praktikum?", "")]
    public void Campus_KeepsImportantEmails(string from, string subject, string unsub)
    {
        var msg = MakeMessage("campus", from, subject, listUnsubscribe: unsub);
        var decision = _engine.Evaluate(msg, _config);
        Assert.True(decision.IsImportant, $"Expected keep for '{from} | {subject}', got skip: {decision.Reason}");
    }

    [Theory]
    [InlineData("Figma <team@figma.com>", "New features in Dev Mode", "https://figma.com/unsub")]
    [InlineData("Supabase <noreply@supabase.com>", "Monthly product update", "https://supabase.com/unsub")]
    [InlineData("Unity <news@unity3d.com>", "Join the beta waitlist", "https://unity.com/unsub")]
    [InlineData("TryHackMe <no-reply@tryhackme.com>", "We miss you! Come back today", "https://tryhackme.com/unsub")]
    [InlineData("Codeforces <no-reply@codeforces.com>", "Round 999 starts tomorrow", "https://codeforces.com/unsub")]
    [InlineData("Some SaaS <digest@random-saas.io>", "Weekly digest newsletter", "https://random-saas.io/unsub")]
    public void Campus_SkipsMarketingAndNewsletters(string from, string subject, string unsub)
    {
        var msg = MakeMessage("campus", from, subject, listUnsubscribe: unsub);
        var decision = _engine.Evaluate(msg, _config);
        Assert.False(decision.IsImportant, $"Expected skip for '{from} | {subject}', got keep: {decision.Reason}");
    }

    [Theory]
    [InlineData("Bank BRI <info@bri.co.id>", "Notifikasi Transaksi BRImo QRIS", "")]
    [InlineData("Flip <no-reply@flip.id>", "Transfer berhasil diproses", "")]
    [InlineData("Adobe Sign <echosign@echosign.com>", "Agreement waiting for your signature", "")]
    [InlineData("Cisco Networking Academy <noreply@netacad.com>", "You are enrolled in Networking Basics", "")]
    [InlineData("Mentor <mentor@example.com>", "Re: jadwal bimbingan minggu ini", "")]
    public void Personal_KeepsActionableAndDirectEmails(string from, string subject, string unsub)
    {
        var msg = MakeMessage("personal", from, subject, listUnsubscribe: unsub);
        var decision = _engine.Evaluate(msg, _config);
        Assert.True(decision.IsImportant, $"Expected keep for '{from} | {subject}', got skip: {decision.Reason}");
    }

    [Theory]
    [InlineData("Reddit <noreply@reddit.com>", "Trending posts for you this week", "https://reddit.com/unsub")]
    [InlineData("Cinepolis Indonesia <feedback@cinepolis.co.id>", "How was your movie experience?", "")]
    [InlineData("Store Survey <hello@shop.example>", "Mohon isi survei kepuasan Anda", "")]
    public void Personal_SkipsDigestsAndSurveys(string from, string subject, string unsub)
    {
        var msg = MakeMessage("personal", from, subject, listUnsubscribe: unsub);
        var decision = _engine.Evaluate(msg, _config);
        Assert.False(decision.IsImportant, $"Expected skip for '{from} | {subject}', got keep: {decision.Reason}");
    }

    [Fact]
    public void Overrides_AlwaysWin()
    {
        var config = ConfigService.CreateDefaultFilters();
        config.AlwaysIgnoreSenders.Add("admin@um.ac.id");
        config.AlwaysImportantSenders.Add("team@figma.com");

        var blocked = _engine.Evaluate(MakeMessage("campus", "Admin UM <admin@um.ac.id>", "System notice"), config);
        var rescued = _engine.Evaluate(MakeMessage("campus", "Figma <team@figma.com>", "Product update", "unsub"), config);

        Assert.False(blocked.IsImportant);
        Assert.True(rescued.IsImportant);
    }

    [Theory]
    [InlineData("campus", "GitHub <noreply@github.com>", "Your GitHub sudo verification code: 482910", "482910")]
    [InlineData("personal", "Figma <no-reply@figma.com>", "Your confirmation code is 731-904", "731904")]
    [InlineData("personal", "Bank <info@bank.example>", "Kode OTP login Anda 905312 berlaku 5 menit", "905312")]
    [InlineData("campus", "Portal <no-reply@portal.example>", "Verify your email for account 2026", "")]
    public void VerificationMessages_AreDetectedAndCodeExtracted(string accountType, string from, string subject, string expectedCode)
    {
        var decision = _engine.Evaluate(MakeMessage(accountType, from, subject), _config);
        Assert.True(decision.IsImportant);
        Assert.True(decision.IsVerification);

        var code = GmailFilterEngine.ExtractVerificationCode(subject, subject, string.Empty);
        Assert.Equal(expectedCode, code);
    }

    private static GmailRawMessage MakeMessage(string accountType, string from, string subject, string listUnsubscribe = "")
    {
        var email = GmailFilterEngine.ExtractEmail(string.Empty, from);
        return new GmailRawMessage
        {
            AccountKey = accountType,
            AccountType = accountType,
            AccountEmail = accountType == "campus" ? "student@students.um.ac.id" : "personal@gmail.com",
            MessageId = Guid.NewGuid().ToString("N"),
            ThreadId = Guid.NewGuid().ToString("N"),
            FromHeader = from,
            SenderName = GmailFilterEngine.ExtractDisplayName(from, email),
            SenderEmail = email,
            Subject = subject,
            Snippet = subject,
            ListUnsubscribe = listUnsubscribe,
            LabelIds = ["INBOX", "UNREAD"],
            ReceivedAtUtc = DateTime.UtcNow
        };
    }
}
