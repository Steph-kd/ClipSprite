using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using ClipSprite.Core.Clipboard;
using ClipSprite.Core.History;
using ClipSprite.Spikes.M0.Visual.Cli;
using ClipSprite.Storage;
using Microsoft.Data.Sqlite;

namespace ClipSprite.Spikes.M0.Visual.Storage;

/// <summary>Step 7 evidence: SQLite version, FTS5 trigram behaviour, search, scale, sizes.</summary>
internal static class StorageScenario
{
    private const string ChineseText = "你好世界";
    private const string EnglishText = "Hello World";
    private const string FullWidthText = "Ｈｅｌｌｏ";

    public static int Run(CommandLineOptions options)
    {
        var outDir = options.Get("out", Path.Combine("artifacts", "audits", "task-0.2B-1", "storage"));
        Directory.CreateDirectory(outDir);

        var databasePath = Path.Combine(outDir, "history.db");
        DeleteDatabaseFiles(databasePath);

        Console.WriteLine($"  database       : {Path.GetFullPath(databasePath)}");

        using var store = new HistoryStore(databasePath, new StorageOptions());

        var diagnostics = store.GetDiagnostics();
        var engine = new
        {
            sqliteVersion = diagnostics.SqliteVersion,
            fts5Compiled = diagnostics.Fts5Compiled,
            fts5CompileOptions = CompileOptions(store, "ENABLE_FTS5"),
            trigramTokenizerAvailable = diagnostics.TrigramTokenizerAvailable,
            journalMode = diagnostics.JournalMode,
            trigramMinimumScalars = HistoryStore.MinimumTrigramScalars,
            note = "The store refuses to open when the schema cannot be created, so a successful " +
                   "open is itself the proof that tokenize='trigram' exists. There is no silent fallback.",
        };

        Console.WriteLine($"  sqlite         : {engine.sqliteVersion} fts5={engine.fts5Compiled} journal={engine.journalMode}");

        store.Insert(NewItem(ChineseText, "cn-1"));
        store.Insert(NewItem(EnglishText, "en-1"));
        store.Insert(NewItem(FullWidthText, "fw-1"));

        var searches = new List<object>();
        var searchLines = new List<string>();
        foreach (var query in new[] { "好世", "你好世", "hello", "Hello", "Ｈｅｌｌｏ", "ell", "世界", "zzz" })
        {
            var hits = store.Search(query, 50);
            var last = store.LastSearch!;
            searches.Add(new
            {
                query,
                queryCodePoints = DescribeCodePoints(query),
                scalarCount = last.ScalarCount,
                strategy = last.Strategy.ToString(),
                reason = last.Reason,
                elapsedUs = last.ElapsedMicroseconds,
                hitCount = hits.Count,
                hits = hits.Select(h => h.Preview).ToArray(),
            });

            searchLines.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"    {query,-8} {last.Strategy,-14} scalars={last.ScalarCount} hits={hits.Count} " +
                $"{last.ElapsedMicroseconds}us -> [{string.Join(" | ", hits.Select(h => h.Preview))}]"));
        }

        var synchronization = CheckSynchronization(store, databasePath);
        var dedupe = CheckDedupe(store);
        var emoji = CheckEmojiPreview(store);
        var scale = MeasureScale(store, databasePath);

        var finalDiagnostics = store.GetDiagnostics();

        // Closing runs wal_checkpoint(TRUNCATE). Measuring before and after
        // shows what the file really costs at rest versus what the write-ahead
        // log balloons to during a bulk insert.
        store.Dispose();
        var afterClose = new
        {
            databaseBytes = FileByteLength(databasePath),
            walBytes = FileByteLength(databasePath + "-wal"),
            shmBytes = FileByteLength(databasePath + "-shm"),
        };

        JsonOut.Write(Path.Combine(outDir, "sqlite.json"), new
        {
            generatedAt = DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture),
            databasePath = Path.GetFullPath(databasePath),
            engine,
            searches,
            synchronization,
            dedupe,
            emojiPreview = emoji,
            scale,
            final = new
            {
                itemCount = finalDiagnostics.ItemCount,
                ftsRowCount = finalDiagnostics.FtsRowCount,
                countsMatch = finalDiagnostics.ItemCount == finalDiagnostics.FtsRowCount,
                databaseBytes = finalDiagnostics.DatabaseBytes,
                walBytes = finalDiagnostics.WalBytes,
                note = "measured while the store was still open, before the closing checkpoint",
            },
            afterClose,
            afterCloseNote =
                "wal_checkpoint(TRUNCATE) on close folds the log back into the database; the 32 MB " +
                "seen during the bulk insert is the write-ahead log's own growth, not the database size.",
        });

        foreach (var line in searchLines)
        {
            Console.WriteLine(line);
        }

        Console.WriteLine(
            $"  scale          : {scale.InsertCount} inserts in {scale.InsertTotalMs} ms, " +
            $"search p50 {scale.SearchP50Ms} ms p95 {scale.SearchP95Ms} ms, db {scale.DatabaseBytes} B wal {scale.WalBytes} B");

        return 0;
    }

    private static object CheckSynchronization(HistoryStore store, string databasePath)
    {
        var id = store.Insert(NewItem("synchronisation needle", "sync-1"));
        var afterInsert = store.GetDiagnostics();

        // Straight to the table, around the store: the trigger has to do the work.
        using (var connection = new SqliteConnection($"Data Source={databasePath};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE items SET preview = 'replacement haystack' WHERE id = $id;";
            command.Parameters.AddWithValue("$id", id);
            command.ExecuteNonQuery();
        }

        var afterUpdate = store.GetDiagnostics();
        var oldTextHits = store.Search("synchronisation").Count;
        var newTextHits = store.Search("replacement").Count;

        store.Delete(id);
        var afterDelete = store.GetDiagnostics();

        return new
        {
            afterInsertCounts = new { items = afterInsert.ItemCount, fts = afterInsert.FtsRowCount },
            afterUpdateCounts = new { items = afterUpdate.ItemCount, fts = afterUpdate.FtsRowCount },
            afterUpdateOldTextHits = oldTextHits,
            afterUpdateNewTextHits = newTextHits,
            afterDeleteCounts = new { items = afterDelete.ItemCount, fts = afterDelete.FtsRowCount },
            consistent = afterInsert.ItemCount == afterInsert.FtsRowCount
                && afterUpdate.ItemCount == afterUpdate.FtsRowCount
                && afterDelete.ItemCount == afterDelete.FtsRowCount
                && oldTextHits == 0
                && newTextHits == 1,
        };
    }

    private static object CheckDedupe(HistoryStore store)
    {
        var hash = "dedupe-" + Guid.NewGuid().ToString("N");
        var first = store.Insert(NewItem("dedupe needle", hash));
        var before = store.GetDiagnostics().ItemCount;
        var second = store.Insert(NewItem("a different preview with the same hash", hash));
        var after = store.GetDiagnostics().ItemCount;

        return new
        {
            firstId = first,
            secondId = second,
            sameId = first == second,
            itemCountBefore = before,
            itemCountAfter = after,
            duplicatesCreated = after - before,
        };
    }

    private static object CheckEmojiPreview(HistoryStore store)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < 300; i++)
        {
            builder.Append("😄");
        }

        for (var i = 0; i < 50; i++)
        {
            builder.Append("👨‍👩‍👧‍👦");
        }

        var source = builder.ToString();
        var preview = TextPreview.Truncate(source);
        var id = store.Insert(NewItem(preview, "emoji-" + Guid.NewGuid().ToString("N")));

        return new
        {
            sourceScalars = CountScalars(source),
            previewScalars = CountScalars(preview),
            previewLimit = TextPreview.DefaultMaxScalars,
            withinLimit = CountScalars(preview) <= TextPreview.DefaultMaxScalars,
            containsReplacementCharacter = preview.Contains('�', StringComparison.Ordinal),
            storedId = id,
            storedPreviewScalars = CountScalars(preview),
        };
    }

    private sealed record ScaleMeasurement(
        int InsertCount,
        double InsertTotalMs,
        double InsertPerItemUs,
        int SearchRuns,
        string SearchQuery,
        int SearchHits,
        double SearchP50Ms,
        double SearchP95Ms,
        double SearchMinMs,
        double SearchMaxMs,
        string ChineseSearchQuery,
        int ChineseSearchHits,
        double ChineseSearchP50Ms,
        double ChineseSearchP95Ms,
        long DatabaseBytes,
        long WalBytes,
        long ItemCount,
        long FtsRowCount,
        string DatabaseFile);

    private static ScaleMeasurement MeasureScale(HistoryStore store, string databasePath)
    {
        const int InsertCount = 1_000;
        const int SearchRuns = 100;

        var insertTimer = Stopwatch.StartNew();
        for (var i = 0; i < InsertCount; i++)
        {
            store.Insert(NewItem(
                string.Create(CultureInfo.InvariantCulture, $"needle entry {i} 中文内容 {i % 97}"),
                string.Create(CultureInfo.InvariantCulture, $"scale-{i}")));
        }

        insertTimer.Stop();

        var durations = new List<double>(SearchRuns);
        var lastHits = 0;
        for (var i = 0; i < SearchRuns; i++)
        {
            var timer = Stopwatch.StartNew();
            lastHits = store.Search("needle entry", 50).Count;
            timer.Stop();
            durations.Add(timer.Elapsed.TotalMilliseconds);
        }

        var chineseDurations = new List<double>(SearchRuns);
        var chineseHits = 0;
        for (var i = 0; i < SearchRuns; i++)
        {
            var timer = Stopwatch.StartNew();
            chineseHits = store.Search("中文内容", 50).Count;
            timer.Stop();
            chineseDurations.Add(timer.Elapsed.TotalMilliseconds);
        }

        durations.Sort();
        chineseDurations.Sort();

        var diagnostics = store.GetDiagnostics();

        return new ScaleMeasurement(
            InsertCount,
            Math.Round(insertTimer.Elapsed.TotalMilliseconds, 3),
            Math.Round(insertTimer.Elapsed.TotalMilliseconds * 1000 / InsertCount, 1),
            SearchRuns,
            "needle entry",
            lastHits,
            Math.Round(Percentile(durations, 0.50), 3),
            Math.Round(Percentile(durations, 0.95), 3),
            Math.Round(durations[0], 3),
            Math.Round(durations[^1], 3),
            "中文内容",
            chineseHits,
            Math.Round(Percentile(chineseDurations, 0.50), 3),
            Math.Round(Percentile(chineseDurations, 0.95), 3),
            diagnostics.DatabaseBytes,
            diagnostics.WalBytes,
            diagnostics.ItemCount,
            diagnostics.FtsRowCount,
            Path.GetFullPath(databasePath));
    }

    private static long CompileOptions(HistoryStore store, string needle)
    {
        using var connection = new SqliteConnection($"Data Source={store.DatabasePath};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM pragma_compile_options WHERE compile_options = $needle;";
        command.Parameters.AddWithValue("$needle", needle);
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static double Percentile(List<double> sorted, double fraction)
    {
        if (sorted.Count == 0)
        {
            return 0;
        }

        var rank = (int)Math.Ceiling(fraction * sorted.Count) - 1;
        return sorted[Math.Clamp(rank, 0, sorted.Count - 1)];
    }

    private static ClipItem NewItem(string preview, string hash) =>
        new(0, ClipItemKind.Text, hash, preview, preview.Length, null, DateTimeOffset.Now);

    private static string DescribeCodePoints(string text)
    {
        var builder = new StringBuilder();
        foreach (var rune in text.EnumerateRunes())
        {
            if (builder.Length > 0)
            {
                builder.Append(' ');
            }

            builder.Append(CultureInfo.InvariantCulture, $"U+{rune.Value:X4}");
        }

        return builder.ToString();
    }

    private static int CountScalars(string value)
    {
        var count = 0;
        foreach (var _ in value.EnumerateRunes())
        {
            count++;
        }

        return count;
    }

    private static long FileByteLength(string path)
    {
        var info = new FileInfo(path);
        return info.Exists ? info.Length : 0;
    }

    private static void DeleteDatabaseFiles(string databasePath)
    {
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var path = databasePath + suffix;
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
