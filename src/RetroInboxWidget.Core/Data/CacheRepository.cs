using System.Text.Json;
using Microsoft.Data.Sqlite;
using RetroInboxWidget.Core.Models;
using RetroInboxWidget.Core.Services;

namespace RetroInboxWidget.Core.Data;

public sealed class CacheRepository
{
    private readonly string _connectionString;

    public CacheRepository(string databasePath)
    {
        var dir = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();

        InitializeSchema();
    }

    private SqliteConnection Open()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        return conn;
    }

    private void InitializeSchema()
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS gmail_items (
                account_key TEXT NOT NULL,
                message_id TEXT NOT NULL,
                thread_id TEXT NOT NULL,
                account_email TEXT NOT NULL,
                source_badge TEXT NOT NULL,
                account_type TEXT NOT NULL,
                sender_name TEXT NOT NULL,
                sender_email TEXT NOT NULL,
                subject TEXT NOT NULL,
                snippet TEXT NOT NULL,
                body_html TEXT NOT NULL,
                body_plain TEXT NOT NULL,
                received_at_utc TEXT NOT NULL,
                is_unread INTEGER NOT NULL,
                web_url TEXT NOT NULL,
                has_attachments INTEGER NOT NULL,
                matched_rule TEXT NOT NULL,
                is_verification INTEGER NOT NULL DEFAULT 0,
                extracted_code TEXT NOT NULL DEFAULT '',
                PRIMARY KEY (account_key, message_id)
            );

            CREATE TABLE IF NOT EXISTS eoffice_items (
                item_key TEXT PRIMARY KEY,
                date_text TEXT NOT NULL,
                parsed_date_utc TEXT,
                student_nim TEXT NOT NULL,
                subject TEXT NOT NULL,
                letter_number TEXT NOT NULL,
                sender TEXT NOT NULL,
                file_surat_url TEXT NOT NULL,
                lampiran_url TEXT NOT NULL,
                categories_json TEXT NOT NULL,
                is_read INTEGER NOT NULL DEFAULT 0,
                fetched_at_utc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS notified_items (
                source TEXT NOT NULL,
                item_key TEXT NOT NULL,
                notified_at_utc TEXT NOT NULL,
                PRIMARY KEY (source, item_key)
            );

            CREATE INDEX IF NOT EXISTS idx_gmail_unread_date ON gmail_items (is_unread, received_at_utc DESC);
            CREATE INDEX IF NOT EXISTS idx_eoffice_date ON eoffice_items (parsed_date_utc DESC, fetched_at_utc DESC);
            """;
        cmd.ExecuteNonQuery();

        EnsureGmailVerificationColumns(conn);
    }

    private static void EnsureGmailVerificationColumns(SqliteConnection conn)
    {
        var cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var pragma = conn.CreateCommand())
        {
            pragma.CommandText = "PRAGMA table_info(gmail_items);";
            using var reader = pragma.ExecuteReader();
            while (reader.Read())
            {
                cols.Add(reader.GetString(1));
            }
        }

        if (!cols.Contains("is_verification"))
        {
            using var alter = conn.CreateCommand();
            alter.CommandText = "ALTER TABLE gmail_items ADD COLUMN is_verification INTEGER NOT NULL DEFAULT 0;";
            alter.ExecuteNonQuery();
        }

        if (!cols.Contains("extracted_code"))
        {
            using var alter = conn.CreateCommand();
            alter.CommandText = "ALTER TABLE gmail_items ADD COLUMN extracted_code TEXT NOT NULL DEFAULT '';";
            alter.ExecuteNonQuery();
        }
    }

    public IReadOnlyList<GmailItem> ReplaceGmailAccountItems(string accountKey, IEnumerable<GmailItem> items)
    {
        var newlyAdded = new List<GmailItem>();
        using var conn = Open();
        using var tx = conn.BeginTransaction();

        var existingIds = new HashSet<string>(StringComparer.Ordinal);
        using (var existingCmd = conn.CreateCommand())
        {
            existingCmd.Transaction = tx;
            existingCmd.CommandText = "SELECT message_id FROM gmail_items WHERE account_key = $account_key;";
            existingCmd.Parameters.AddWithValue("$account_key", accountKey);
            using var reader = existingCmd.ExecuteReader();
            while (reader.Read())
            {
                existingIds.Add(reader.GetString(0));
            }
        }

        using (var deleteCmd = conn.CreateCommand())
        {
            deleteCmd.Transaction = tx;
            deleteCmd.CommandText = "DELETE FROM gmail_items WHERE account_key = $account_key;";
            deleteCmd.Parameters.AddWithValue("$account_key", accountKey);
            deleteCmd.ExecuteNonQuery();
        }

        using (var insertCmd = conn.CreateCommand())
        {
            insertCmd.Transaction = tx;
            insertCmd.CommandText = """
                INSERT INTO gmail_items (
                    account_key, message_id, thread_id, account_email, source_badge, account_type,
                    sender_name, sender_email, subject, snippet, body_html, body_plain,
                    received_at_utc, is_unread, web_url, has_attachments, matched_rule,
                    is_verification, extracted_code
                ) VALUES (
                    $account_key, $message_id, $thread_id, $account_email, $source_badge, $account_type,
                    $sender_name, $sender_email, $subject, $snippet, $body_html, $body_plain,
                    $received_at_utc, $is_unread, $web_url, $has_attachments, $matched_rule,
                    $is_verification, $extracted_code
                );
                """;

            var pAccountKey = insertCmd.Parameters.Add("$account_key", SqliteType.Text);
            var pMsgId = insertCmd.Parameters.Add("$message_id", SqliteType.Text);
            var pThreadId = insertCmd.Parameters.Add("$thread_id", SqliteType.Text);
            var pAccountEmail = insertCmd.Parameters.Add("$account_email", SqliteType.Text);
            var pBadge = insertCmd.Parameters.Add("$source_badge", SqliteType.Text);
            var pType = insertCmd.Parameters.Add("$account_type", SqliteType.Text);
            var pSenderName = insertCmd.Parameters.Add("$sender_name", SqliteType.Text);
            var pSenderEmail = insertCmd.Parameters.Add("$sender_email", SqliteType.Text);
            var pSubject = insertCmd.Parameters.Add("$subject", SqliteType.Text);
            var pSnippet = insertCmd.Parameters.Add("$snippet", SqliteType.Text);
            var pBodyHtml = insertCmd.Parameters.Add("$body_html", SqliteType.Text);
            var pBodyPlain = insertCmd.Parameters.Add("$body_plain", SqliteType.Text);
            var pReceived = insertCmd.Parameters.Add("$received_at_utc", SqliteType.Text);
            var pUnread = insertCmd.Parameters.Add("$is_unread", SqliteType.Integer);
            var pWebUrl = insertCmd.Parameters.Add("$web_url", SqliteType.Text);
            var pAttach = insertCmd.Parameters.Add("$has_attachments", SqliteType.Integer);
            var pRule = insertCmd.Parameters.Add("$matched_rule", SqliteType.Text);
            var pVerif = insertCmd.Parameters.Add("$is_verification", SqliteType.Integer);
            var pCode = insertCmd.Parameters.Add("$extracted_code", SqliteType.Text);

            foreach (var item in items)
            {
                pAccountKey.Value = item.AccountKey;
                pMsgId.Value = item.MessageId;
                pThreadId.Value = item.ThreadId;
                pAccountEmail.Value = item.AccountEmail;
                pBadge.Value = item.SourceBadge;
                pType.Value = item.AccountType;
                pSenderName.Value = item.SenderName;
                pSenderEmail.Value = item.SenderEmail;
                pSubject.Value = item.Subject;
                pSnippet.Value = item.Snippet;
                pBodyHtml.Value = item.BodyHtml;
                pBodyPlain.Value = item.BodyPlain;
                pReceived.Value = item.ReceivedAtUtc.ToUniversalTime().ToString("O");
                pUnread.Value = item.IsUnread ? 1 : 0;
                pWebUrl.Value = item.WebUrl;
                pAttach.Value = item.HasAttachments ? 1 : 0;
                pRule.Value = item.MatchedRule;
                pVerif.Value = item.IsVerification ? 1 : 0;
                pCode.Value = item.ExtractedCode ?? string.Empty;
                insertCmd.ExecuteNonQuery();

                if (item.IsUnread && !existingIds.Contains(item.MessageId))
                {
                    newlyAdded.Add(item);
                }
            }
        }

        tx.Commit();
        return newlyAdded;
    }

    public IReadOnlyList<GmailItem> GetGmailItems(
        bool unreadOnly,
        string? accountKey = null,
        bool excludeVerification = false,
        int limit = 200)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        var clauses = new List<string> { "is_unread = $is_unread" };
        cmd.Parameters.AddWithValue("$is_unread", unreadOnly ? 1 : 0);

        if (!string.IsNullOrWhiteSpace(accountKey))
        {
            clauses.Add("account_key = $account_key");
            cmd.Parameters.AddWithValue("$account_key", accountKey);
        }

        if (excludeVerification)
        {
            clauses.Add("is_verification = 0");
        }

        cmd.CommandText = $"""
            SELECT account_key, message_id, thread_id, account_email, source_badge, account_type,
                   sender_name, sender_email, subject, snippet, body_html, body_plain,
                   received_at_utc, is_unread, web_url, has_attachments, matched_rule,
                   is_verification, extracted_code
            FROM gmail_items
            WHERE {string.Join(" AND ", clauses)}
            ORDER BY received_at_utc DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", limit);

        return ReadGmailItems(cmd);
    }

    public IReadOnlyList<GmailItem> GetVerificationGmailItems(string? accountKey = null, int limit = 200)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        var clauses = new List<string> { "is_verification = 1" };

        if (!string.IsNullOrWhiteSpace(accountKey))
        {
            clauses.Add("account_key = $account_key");
            cmd.Parameters.AddWithValue("$account_key", accountKey);
        }

        cmd.CommandText = $"""
            SELECT account_key, message_id, thread_id, account_email, source_badge, account_type,
                   sender_name, sender_email, subject, snippet, body_html, body_plain,
                   received_at_utc, is_unread, web_url, has_attachments, matched_rule,
                   is_verification, extracted_code
            FROM gmail_items
            WHERE {string.Join(" AND ", clauses)}
            ORDER BY received_at_utc DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", limit);

        return ReadGmailItems(cmd);
    }

    private static List<GmailItem> ReadGmailItems(SqliteCommand cmd)
    {
        var list = new List<GmailItem>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new GmailItem
            {
                AccountKey = reader.GetString(0),
                MessageId = reader.GetString(1),
                ThreadId = reader.GetString(2),
                AccountEmail = reader.GetString(3),
                SourceBadge = reader.GetString(4),
                AccountType = reader.GetString(5),
                SenderName = reader.GetString(6),
                SenderEmail = reader.GetString(7),
                Subject = reader.GetString(8),
                Snippet = reader.GetString(9),
                BodyHtml = reader.GetString(10),
                BodyPlain = reader.GetString(11),
                ReceivedAtUtc = DateTime.Parse(reader.GetString(12), null, System.Globalization.DateTimeStyles.RoundtripKind),
                IsUnread = reader.GetInt64(13) != 0,
                WebUrl = reader.GetString(14),
                HasAttachments = reader.GetInt64(15) != 0,
                MatchedRule = reader.GetString(16),
                IsVerification = reader.GetInt64(17) != 0,
                ExtractedCode = reader.GetString(18)
            });
        }

        return list;
    }

    public int GetGmailUnreadCount(string? accountKey = null, bool excludeVerification = false)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        var clauses = new List<string> { "is_unread = 1" };

        if (!string.IsNullOrWhiteSpace(accountKey))
        {
            clauses.Add("account_key = $account_key");
            cmd.Parameters.AddWithValue("$account_key", accountKey);
        }

        if (excludeVerification)
        {
            clauses.Add("is_verification = 0");
        }

        cmd.CommandText = $"SELECT COUNT(*) FROM gmail_items WHERE {string.Join(" AND ", clauses)};";
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    public int GetVerificationUnreadCount(string? accountKey = null)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        var clauses = new List<string> { "is_verification = 1", "is_unread = 1" };

        if (!string.IsNullOrWhiteSpace(accountKey))
        {
            clauses.Add("account_key = $account_key");
            cmd.Parameters.AddWithValue("$account_key", accountKey);
        }

        cmd.CommandText = $"SELECT COUNT(*) FROM gmail_items WHERE {string.Join(" AND ", clauses)};";
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    public void ReclassifyCachedGmail(FilterConfig filterConfig, GmailFilterEngine filterEngine)
    {
        using var conn = Open();
        using var tx = conn.BeginTransaction();

        var updates = new List<(string AccountKey, string MessageId, bool IsVerification, string Code)>();
        using (var selectCmd = conn.CreateCommand())
        {
            selectCmd.Transaction = tx;
            selectCmd.CommandText = """
                SELECT account_key, message_id, sender_name, sender_email, subject, snippet, body_plain
                FROM gmail_items;
                """;
            using var reader = selectCmd.ExecuteReader();
            while (reader.Read())
            {
                var acct = reader.GetString(0);
                var msgId = reader.GetString(1);
                var raw = new GmailRawMessage
                {
                    SenderName = reader.GetString(2),
                    SenderEmail = reader.GetString(3),
                    Subject = reader.GetString(4),
                    Snippet = reader.GetString(5),
                    BodyPlain = reader.GetString(6)
                };
                var isVerif = filterEngine.IsVerificationMessage(raw, filterConfig);
                var code = isVerif
                    ? GmailFilterEngine.ExtractVerificationCode(raw.Subject, raw.Snippet, raw.BodyPlain)
                    : string.Empty;
                updates.Add((acct, msgId, isVerif, code));
            }
        }

        using (var updateCmd = conn.CreateCommand())
        {
            updateCmd.Transaction = tx;
            updateCmd.CommandText = """
                UPDATE gmail_items
                SET is_verification = $is_verif, extracted_code = $code
                WHERE account_key = $acct AND message_id = $msg_id;
                """;
            var pVerif = updateCmd.Parameters.Add("$is_verif", SqliteType.Integer);
            var pCode = updateCmd.Parameters.Add("$code", SqliteType.Text);
            var pAcct = updateCmd.Parameters.Add("$acct", SqliteType.Text);
            var pMsgId = updateCmd.Parameters.Add("$msg_id", SqliteType.Text);

            foreach (var u in updates)
            {
                pVerif.Value = u.IsVerification ? 1 : 0;
                pCode.Value = u.Code;
                pAcct.Value = u.AccountKey;
                pMsgId.Value = u.MessageId;
                updateCmd.ExecuteNonQuery();
            }
        }

        tx.Commit();
    }

    public void UpdateGmailReadState(string accountKey, string messageId, bool isUnread)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE gmail_items
            SET is_unread = $is_unread
            WHERE account_key = $account_key AND message_id = $message_id;
            """;
        cmd.Parameters.AddWithValue("$is_unread", isUnread ? 1 : 0);
        cmd.Parameters.AddWithValue("$account_key", accountKey);
        cmd.Parameters.AddWithValue("$message_id", messageId);
        cmd.ExecuteNonQuery();
    }

    public void DeleteGmailBySender(string senderEmail)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM gmail_items WHERE LOWER(sender_email) = LOWER($email);";
        cmd.Parameters.AddWithValue("$email", senderEmail.Trim());
        cmd.ExecuteNonQuery();
    }

    public void DeleteGmailAccountItems(string accountKey)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM gmail_items WHERE account_key = $account_key;";
        cmd.Parameters.AddWithValue("$account_key", accountKey);
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyList<EOfficeItem> UpsertEOfficeItems(IEnumerable<EOfficeItem> items)
    {
        var newlyAdded = new List<EOfficeItem>();
        using var conn = Open();
        using var tx = conn.BeginTransaction();

        var existingKeys = new HashSet<string>(StringComparer.Ordinal);
        using (var existingCmd = conn.CreateCommand())
        {
            existingCmd.Transaction = tx;
            existingCmd.CommandText = "SELECT item_key FROM eoffice_items;";
            using var reader = existingCmd.ExecuteReader();
            while (reader.Read())
            {
                existingKeys.Add(reader.GetString(0));
            }
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO eoffice_items (
                    item_key, date_text, parsed_date_utc, student_nim, subject,
                    letter_number, sender, file_surat_url, lampiran_url,
                    categories_json, is_read, fetched_at_utc
                ) VALUES (
                    $item_key, $date_text, $parsed_date_utc, $student_nim, $subject,
                    $letter_number, $sender, $file_surat_url, $lampiran_url,
                    $categories_json, $is_read, $fetched_at_utc
                )
                ON CONFLICT(item_key) DO UPDATE SET
                    date_text = excluded.date_text,
                    parsed_date_utc = excluded.parsed_date_utc,
                    student_nim = excluded.student_nim,
                    subject = excluded.subject,
                    letter_number = excluded.letter_number,
                    sender = excluded.sender,
                    file_surat_url = excluded.file_surat_url,
                    lampiran_url = excluded.lampiran_url,
                    categories_json = excluded.categories_json,
                    fetched_at_utc = excluded.fetched_at_utc;
                """;

            var pKey = cmd.Parameters.Add("$item_key", SqliteType.Text);
            var pDateText = cmd.Parameters.Add("$date_text", SqliteType.Text);
            var pParsedDate = cmd.Parameters.Add("$parsed_date_utc", SqliteType.Text);
            var pNim = cmd.Parameters.Add("$student_nim", SqliteType.Text);
            var pSubject = cmd.Parameters.Add("$subject", SqliteType.Text);
            var pNumber = cmd.Parameters.Add("$letter_number", SqliteType.Text);
            var pSender = cmd.Parameters.Add("$sender", SqliteType.Text);
            var pFile = cmd.Parameters.Add("$file_surat_url", SqliteType.Text);
            var pLamp = cmd.Parameters.Add("$lampiran_url", SqliteType.Text);
            var pCats = cmd.Parameters.Add("$categories_json", SqliteType.Text);
            var pRead = cmd.Parameters.Add("$is_read", SqliteType.Integer);
            var pFetched = cmd.Parameters.Add("$fetched_at_utc", SqliteType.Text);

            foreach (var item in items)
            {
                pKey.Value = item.ItemKey;
                pDateText.Value = item.DateText;
                pParsedDate.Value = item.ParsedDate.HasValue
                    ? item.ParsedDate.Value.ToUniversalTime().ToString("O")
                    : DBNull.Value;
                pNim.Value = item.StudentNim;
                pSubject.Value = item.Subject;
                pNumber.Value = item.LetterNumber;
                pSender.Value = item.Sender;
                pFile.Value = item.FileSuratUrl;
                pLamp.Value = item.LampiranUrl;
                pCats.Value = JsonSerializer.Serialize(item.Categories);
                pRead.Value = item.IsRead ? 1 : 0;
                pFetched.Value = item.FetchedAtUtc.ToUniversalTime().ToString("O");
                cmd.ExecuteNonQuery();

                if (!existingKeys.Contains(item.ItemKey))
                {
                    existingKeys.Add(item.ItemKey);
                    newlyAdded.Add(item);
                }
            }
        }

        tx.Commit();
        return newlyAdded;
    }

    public IReadOnlyList<EOfficeItem> QueryEOfficeItems(
        string? search = null,
        string? sender = null,
        string? category = null,
        bool unreadOnly = false,
        int limit = 500)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        var clauses = new List<string>();

        if (!string.IsNullOrWhiteSpace(search))
        {
            clauses.Add("(subject LIKE $search OR letter_number LIKE $search OR sender LIKE $search OR date_text LIKE $search)");
            cmd.Parameters.AddWithValue("$search", $"%{search.Trim()}%");
        }

        if (!string.IsNullOrWhiteSpace(sender) && !string.Equals(sender, "All senders", StringComparison.OrdinalIgnoreCase))
        {
            clauses.Add("sender = $sender");
            cmd.Parameters.AddWithValue("$sender", sender.Trim());
        }

        if (unreadOnly)
        {
            clauses.Add("is_read = 0");
        }

        var where = clauses.Count > 0 ? "WHERE " + string.Join(" AND ", clauses) : string.Empty;
        cmd.CommandText = $"""
            SELECT item_key, date_text, parsed_date_utc, student_nim, subject,
                   letter_number, sender, file_surat_url, lampiran_url,
                   categories_json, is_read, fetched_at_utc
            FROM eoffice_items
            {where}
            ORDER BY COALESCE(parsed_date_utc, fetched_at_utc) DESC, fetched_at_utc DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", limit);

        var results = new List<EOfficeItem>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var catsJson = reader.GetString(9);
            var cats = JsonSerializer.Deserialize<List<string>>(catsJson) ?? new List<string>();

            if (!string.IsNullOrWhiteSpace(category) &&
                !string.Equals(category, "All", StringComparison.OrdinalIgnoreCase) &&
                !cats.Contains(category, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            results.Add(new EOfficeItem
            {
                ItemKey = reader.GetString(0),
                DateText = reader.GetString(1),
                ParsedDate = reader.IsDBNull(2)
                    ? null
                    : DateTime.Parse(reader.GetString(2), null, System.Globalization.DateTimeStyles.RoundtripKind),
                StudentNim = reader.GetString(3),
                Subject = reader.GetString(4),
                LetterNumber = reader.GetString(5),
                Sender = reader.GetString(6),
                FileSuratUrl = reader.GetString(7),
                LampiranUrl = reader.GetString(8),
                Categories = cats,
                IsRead = reader.GetInt64(10) != 0,
                FetchedAtUtc = DateTime.Parse(reader.GetString(11), null, System.Globalization.DateTimeStyles.RoundtripKind)
            });
        }

        return results;
    }

    public IReadOnlyList<string> GetDistinctEOfficeSenders()
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT DISTINCT sender FROM eoffice_items WHERE sender <> '' ORDER BY sender ASC;";
        var senders = new List<string>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            senders.Add(reader.GetString(0));
        }
        return senders;
    }

    public int GetEOfficeTotalCount()
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM eoffice_items;";
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    public int GetEOfficeUnreadCount()
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM eoffice_items WHERE is_read = 0;";
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    public void SetEOfficeReadState(string itemKey, bool isRead)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE eoffice_items SET is_read = $is_read WHERE item_key = $item_key;";
        cmd.Parameters.AddWithValue("$is_read", isRead ? 1 : 0);
        cmd.Parameters.AddWithValue("$item_key", itemKey);
        cmd.ExecuteNonQuery();
    }

    public void ReclassifyAllEOffice(FilterConfig filterConfig, EOfficeClassifier classifier)
    {
        using var conn = Open();
        using var tx = conn.BeginTransaction();
        var items = new List<EOfficeItem>();

        using (var selectCmd = conn.CreateCommand())
        {
            selectCmd.Transaction = tx;
            selectCmd.CommandText = "SELECT item_key, subject, sender FROM eoffice_items;";
            using var reader = selectCmd.ExecuteReader();
            while (reader.Read())
            {
                items.Add(new EOfficeItem
                {
                    ItemKey = reader.GetString(0),
                    Subject = reader.GetString(1),
                    Sender = reader.GetString(2)
                });
            }
        }

        using (var updateCmd = conn.CreateCommand())
        {
            updateCmd.Transaction = tx;
            updateCmd.CommandText = "UPDATE eoffice_items SET categories_json = $cats WHERE item_key = $key;";
            var pCats = updateCmd.Parameters.Add("$cats", SqliteType.Text);
            var pKey = updateCmd.Parameters.Add("$key", SqliteType.Text);

            foreach (var item in items)
            {
                var cats = classifier.Classify(item, filterConfig);
                pCats.Value = JsonSerializer.Serialize(cats);
                pKey.Value = item.ItemKey;
                updateCmd.ExecuteNonQuery();
            }
        }

        tx.Commit();
    }

    public bool HasBeenNotified(string source, string itemKey)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM notified_items WHERE source = $source AND item_key = $item_key LIMIT 1;";
        cmd.Parameters.AddWithValue("$source", source);
        cmd.Parameters.AddWithValue("$item_key", itemKey);
        return cmd.ExecuteScalar() is not null;
    }

    public void MarkNotified(string source, string itemKey)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT OR IGNORE INTO notified_items (source, item_key, notified_at_utc)
            VALUES ($source, $item_key, $notified_at_utc);
            """;
        cmd.Parameters.AddWithValue("$source", source);
        cmd.Parameters.AddWithValue("$item_key", itemKey);
        cmd.Parameters.AddWithValue("$notified_at_utc", DateTime.UtcNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }
}
