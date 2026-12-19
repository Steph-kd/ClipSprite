using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClipSprite.Core.Colors;
using ClipSprite.Core.Halo;
using ClipSprite.Core.Sprites;

namespace ClipSprite.Shell.Settings;

/// <summary>
/// Reads and writes the settings JSON document.
/// </summary>
/// <remarks>
/// <para>
/// Saving is atomic: the new bytes go to <c>config.json.tmp</c> in the same
/// directory and then replace the target with one <c>File.Move</c>. A crash
/// mid-write therefore leaves either the old file or the new one, never a
/// truncated one.
/// </para>
/// <para>
/// Loading never throws. A file that is not valid JSON (or has a value of the
/// wrong JSON type) is renamed to <c>config.corrupt-yyyyMMdd-HHmmss.json</c>
/// and the defaults are returned: the user's file is preserved for inspection,
/// and the application still starts. Numbers that parse but sit outside the
/// allowed range are clamped instead, because a hand-edited value is recoverable
/// and is not worth losing the rest of the file over.
/// </para>
/// <para>
/// Property names are camelCase. Unknown properties are ignored, so an older
/// build can read a file written by a newer one.
/// </para>
/// </remarks>
public sealed class JsonSettingsStore : ISettingsStore
{
    /// <summary>Suffix used for the in-progress file before the atomic replace.</summary>
    public const string TempSuffix = ".tmp";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        // Enums are written as names ("minimizeToTray") so a human editing the
        // file never has to decode an ordinal, and an unknown name is a value
        // problem the loader can report rather than a silent renumbering.
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly TimeProvider _timeProvider;

    /// <summary>Creates a store for <paramref name="configPath"/>.</summary>
    public JsonSettingsStore(string configPath, TimeProvider? timeProvider = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configPath);
        ConfigPath = Path.GetFullPath(configPath);
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Absolute path of the settings file.</summary>
    public string ConfigPath { get; }

    /// <summary>Receives one line per warning; null discards them.</summary>
    public Action<string>? Log { get; set; }

    /// <summary>What the most recent <see cref="Load"/> did.</summary>
    public SettingsLoadOutcome LastOutcome { get; private set; } = new("defaults-missing", null, []);

    /// <inheritdoc />
    public ClipSpriteSettings Load() => LoadWithOutcome().Settings;

    /// <inheritdoc />
    public void Save(ClipSpriteSettings value)
    {
        ArgumentNullException.ThrowIfNull(value);

        var directory = Path.GetDirectoryName(ConfigPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        // The schema marker is the build's, not whatever the caller passed: a
        // save from this build always writes the format this build can read.
        var normalized = Normalize(value with { SchemaVersion = SettingsDefaults.CurrentSchemaVersion });

        var temporaryPath = ConfigPath + TempSuffix;
        var json = JsonSerializer.Serialize(normalized, SerializerOptions);

        using (var stream = new FileStream(
                   temporaryPath,
                   FileMode.Create,
                   FileAccess.Write,
                   FileShare.None))
        using (var writer = new StreamWriter(stream, Utf8NoBom))
        {
            writer.Write(json);
            writer.Write('\n');
            writer.Flush();
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporaryPath, ConfigPath, overwrite: true);
    }

    /// <summary>Loads and reports the outcome, including clamp warnings.</summary>
    public (ClipSpriteSettings Settings, SettingsLoadOutcome Outcome) LoadWithOutcome()
    {
        var warnings = new List<string>();

        if (!File.Exists(ConfigPath))
        {
            LastOutcome = new SettingsLoadOutcome("defaults-missing", null, warnings);
            return (SettingsDefaults.Current, LastOutcome);
        }

        string text;
        try
        {
            text = File.ReadAllText(ConfigPath, Encoding.UTF8);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The file exists but cannot be read. Backing it up would mean
            // reading it, so the defaults are used and the file is left alone.
            warnings.Add("read-failed:" + error.GetType().Name);
            LastOutcome = new SettingsLoadOutcome("read-failed", null, warnings);
            return (SettingsDefaults.Current, LastOutcome);
        }

        ClipSpriteSettings? parsed;
        string? failure;
        try
        {
            (parsed, failure) = Deserialize(text, warnings);
        }
        catch (JsonException error)
        {
            parsed = null;
            failure = "corrupt-json";
            warnings.Add("corrupt-json:" + error.Message);
        }
        catch (FormatException error)
        {
            // A known property with the wrong JSON type. The file still
            // parses, but silently substituting a default would hide a real
            // mistake, so it is preserved as a corrupt backup like bad JSON.
            parsed = null;
            failure = "corrupt-type";
            warnings.Add("corrupt-type:" + error.Message);
        }

        if (parsed is null)
        {
            var backup = TryBackupCorruptFile();

            if (backup is null)
            {
                warnings.Add("corrupt-backup-failed");
            }

            LastOutcome = new SettingsLoadOutcome(failure ?? "corrupt-type", backup, warnings);
            return (SettingsDefaults.Current, LastOutcome);
        }

        var clamped = Clamp(parsed, warnings);
        LastOutcome = new SettingsLoadOutcome("loaded", null, warnings);
        return (clamped, LastOutcome);
    }

    private static (ClipSpriteSettings? Settings, string? Failure) Deserialize(string text, List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            warnings.Add("corrupt-json:empty document");
            return (null, "corrupt-json");
        }

        using var document = JsonDocument.Parse(text, DocumentOptions);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            warnings.Add("corrupt-type:root-is-" + document.RootElement.ValueKind.ToString().ToLowerInvariant());
            return (null, "corrupt-type");
        }

        var root = document.RootElement;

        var schema = ReadInt(root, "schemaVersion", SettingsDefaults.CurrentSchemaVersion, warnings);
        if (schema != SettingsDefaults.CurrentSchemaVersion)
        {
            // Task M2-4I-R1 B-6: a schema below the current one is a known older
            // version the loader upgrades on the next save — reporting it as
            // "unknown" on every start-up was misleading. Only a schema above
            // the current one is genuinely unknown to this build.
            warnings.Add(schema < SettingsDefaults.CurrentSchemaVersion
                ? FormattableString.Invariant($"schema-version-older:{schema}")
                : FormattableString.Invariant($"schema-version-unknown:{schema}"));
        }

        var feedback = ReadObject(root, "feedback");
        var history = ReadObject(root, "history");
        var capture = ReadObject(root, "capture");
        var app = ReadObject(root, "app");
        var diagnostics = ReadObject(root, "diagnostics");
        var supervisor = ReadObject(root, "supervisor");

        var defaults = SettingsDefaults.Current;

        // K-4: the slots and the accent are read together so a v1-v7 file -
        // which has an accent but no slot index - gets its index recovered by
        // looking the accent up in the slots it loads with. No match means the
        // file's accent was a custom colour: index -1.
        var accentSlots = ReadTolerantString(app, "accentSlots", defaults.App.AccentSlots, warnings);
        var accentColor = ReadTolerantString(app, "accentColor", defaults.App.AccentColor, warnings);
        var slotIndexDefault = IndexOfSlot(accentSlots, accentColor, fallback: -1);

        return (new ClipSpriteSettings(
            schema,
            new FeedbackSettings(
                ReadBool(feedback, "haloEnabled", defaults.Feedback.HaloEnabled, warnings),
                ReadBool(feedback, "spriteEnabled", defaults.Feedback.SpriteEnabled, warnings),
                ReadUInt(feedback, "haloColorArgb", defaults.Feedback.HaloColorArgb, warnings),
                ReadInt(feedback, "haloThicknessPx", defaults.Feedback.HaloThicknessPx, warnings),
                ReadString(feedback, "spriteId", defaults.Feedback.SpriteId, warnings),
                ReadInt(feedback, "spriteTargetHeightPx", defaults.Feedback.SpriteTargetHeightPx, warnings),
                ReadDouble(feedback, "spriteOpacity", defaults.Feedback.SpriteOpacity, warnings),
                ReadInt(feedback, "totalDurationMs", defaults.Feedback.TotalDurationMs, warnings),
                ReadString(feedback, "motionPresetId", defaults.Feedback.MotionPresetId, warnings),
                ReadBool(feedback, "reduceMotion", defaults.Feedback.ReduceMotion, warnings),
                ReadBool(feedback, "haloLinkedToSprite", defaults.Feedback.HaloLinkedToSprite, warnings),
                ReadTolerantString(feedback, "haloColorHistory", defaults.Feedback.HaloColorHistory, warnings),
                ReadTolerantString(feedback, "haloPalette", defaults.Feedback.HaloPalette, warnings),
                ReadTolerantString(feedback, "haloStyleId", defaults.Feedback.HaloStyleId, warnings),
                ReadInt(feedback, "haloSpreadPx", defaults.Feedback.HaloSpreadPx, warnings),
                ReadInt(feedback, "haloIntensityPercent", defaults.Feedback.HaloIntensityPercent, warnings),
                ReadTolerantString(feedback, "haloGradientMode", defaults.Feedback.HaloGradientMode, warnings),
                ReadUInt(feedback, "haloGradientColor2Argb", defaults.Feedback.HaloGradientColor2Argb, warnings),
                ReadBool(feedback, "haloGradientOuterLight", defaults.Feedback.HaloGradientOuterLight, warnings),
                ReadTolerantString(feedback, "haloAnchor", defaults.Feedback.HaloAnchor, warnings),
                ReadTolerantString(feedback, "haloEdges", defaults.Feedback.HaloEdges, warnings),
                ReadInt(feedback, "haloWindowDepthPx", defaults.Feedback.HaloWindowDepthPx, warnings),
                ReadTolerantString(feedback, "spriteDirection", defaults.Feedback.SpriteDirection, warnings),
                ReadInt(feedback, "spriteGapPx", defaults.Feedback.SpriteGapPx, warnings),
                ReadTolerantString(feedback, "spriteAnchor", defaults.Feedback.SpriteAnchor, warnings)),
            new HistorySettings(
                ReadInt(history, "retentionCount", defaults.History.RetentionCount, warnings),
                ReadInt(history, "previewLines", defaults.History.PreviewLines, warnings),
                ReadInt(history, "previewCharsPerLine", defaults.History.PreviewCharsPerLine, warnings),
                ReadInt(history, "diskQuotaMb", defaults.History.DiskQuotaMb, warnings),
                ReadInt(history, "maxItemMb", defaults.History.MaxItemMb, warnings),
                ReadBool(history, "popupPositionSaved", defaults.History.PopupPositionSaved, warnings),
                ReadInt(history, "popupLeftPx", defaults.History.PopupLeftPx, warnings),
                ReadInt(history, "popupTopPx", defaults.History.PopupTopPx, warnings),
                ReadInt(history, "detailFontSize", defaults.History.DetailFontSize, warnings)),
            new CaptureSettings(
                ReadBool(capture, "paused", defaults.Capture.Paused, warnings),
                ReadBool(capture, "strictMode", defaults.Capture.StrictMode, warnings),
                ReadTolerantString(capture, "intentMode", defaults.Capture.IntentMode, warnings),
                ReadBool(capture, "privacyProtectionEnabled", defaults.Capture.PrivacyProtectionEnabled, warnings)),
            new AppSettings(
                ReadEnum(app, "closeBehavior", defaults.App.CloseBehavior, warnings),
                ReadBool(app, "runAtStartup", defaults.App.RunAtStartup, warnings),
                accentColor,
                accentSlots,
                ReadInt(app, "accentSlotIndex", slotIndexDefault, warnings),
                ReadTolerantString(app, "hotKey", defaults.App.HotKey, warnings),
                ReadBool(app, "startupAnnouncement", defaults.App.StartupAnnouncement, warnings),
                ReadTolerantString(app, "themeStyle", defaults.App.ThemeStyle, warnings),
                ReadTolerantString(app, "themeMode", defaults.App.ThemeMode, warnings)),
            new DiagnosticsSettings(
                ReadBool(diagnostics, "retentionEnabled", defaults.Diagnostics.RetentionEnabled, warnings),
                ReadInt(diagnostics, "dumpMaxAgeDays", defaults.Diagnostics.DumpMaxAgeDays, warnings),
                ReadInt(diagnostics, "dumpMaxCount", defaults.Diagnostics.DumpMaxCount, warnings),
                ReadInt(diagnostics, "logMaxAgeDays", defaults.Diagnostics.LogMaxAgeDays, warnings),
                ReadInt(diagnostics, "logMaxCount", defaults.Diagnostics.LogMaxCount, warnings)),
            new SupervisorSettings(
                ReadBool(supervisor, "autoRestart", defaults.Supervisor.AutoRestart, warnings))), null);
    }

    /// <summary>
    /// Brings every numeric field into its allowed range and records one
    /// warning per change. Retention snaps to the nearest allowed count.
    /// </summary>
    public static ClipSpriteSettings Clamp(ClipSpriteSettings value, List<string> warnings)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(warnings);

        var history = value.History;
        var retention = NearestRetention(history.RetentionCount);
        if (retention != history.RetentionCount)
        {
            warnings.Add(FormattableString.Invariant(
                $"clamped:history.retentionCount:{history.RetentionCount}->{retention}"));
        }

        var previewLines = Math.Clamp(history.PreviewLines, 1, 3);
        if (previewLines != history.PreviewLines)
        {
            warnings.Add(FormattableString.Invariant(
                $"clamped:history.previewLines:{history.PreviewLines}->{previewLines}"));
        }

        var charsPerLine = Math.Clamp(history.PreviewCharsPerLine, 40, 300);
        if (charsPerLine != history.PreviewCharsPerLine)
        {
            warnings.Add(FormattableString.Invariant(
                $"clamped:history.previewCharsPerLine:{history.PreviewCharsPerLine}->{charsPerLine}"));
        }

        var diskQuota = Math.Clamp(
            history.DiskQuotaMb,
            SettingsDefaults.MinDiskQuotaMb,
            SettingsDefaults.MaxDiskQuotaMb);
        if (diskQuota != history.DiskQuotaMb)
        {
            warnings.Add(FormattableString.Invariant(
                $"clamped:history.diskQuotaMb:{history.DiskQuotaMb}->{diskQuota}"));
        }

        var maxItem = Math.Clamp(
            history.MaxItemMb,
            SettingsDefaults.MinMaxItemMb,
            SettingsDefaults.MaxMaxItemMb);
        if (maxItem != history.MaxItemMb)
        {
            warnings.Add(FormattableString.Invariant(
                $"clamped:history.maxItemMb:{history.MaxItemMb}->{maxItem}"));
        }

        // H-8: six discrete sizes, so a hand-edited value snaps to the nearest
        // one instead of being kept as a size no control can show.
        var detailFontSize = NearestDetailFontSize(history.DetailFontSize);
        if (detailFontSize != history.DetailFontSize)
        {
            warnings.Add(FormattableString.Invariant(
                $"clamped:history.detailFontSize:{history.DetailFontSize}->{detailFontSize}"));
        }

        var behavior = Enum.IsDefined(value.App.CloseBehavior)
            ? value.App.CloseBehavior
            : CloseBehavior.MinimizeToTray;
        if (behavior != value.App.CloseBehavior)
        {
            warnings.Add("clamped:app.closeBehavior->MinimizeToTray");
        }

        // An unreadable or missing accent falls back to coral; a readable one is
        // rewritten canonically (#RRGGBB, upper case) so two spellings of the
        // same colour cannot make the draft look dirty forever.
        var accent = AccentPalette.ToHex(AccentPalette.ParseOrDefault(value.App.AccentColor));
        if (!string.Equals(accent, value.App.AccentColor, StringComparison.Ordinal))
        {
            warnings.Add("normalized:app.accentColor");
        }

        // An unreadable intent mode falls back to strict, never to loose: a
        // hand-edited typo may not widen what gets celebrated.
        var intentMode = ClipSprite.Core.Clipboard.CopyIntentPolicy.FormatMode(
            ClipSprite.Core.Clipboard.CopyIntentPolicy.ParseMode(value.Capture.IntentMode));
        if (!string.Equals(intentMode, value.Capture.IntentMode, StringComparison.Ordinal))
        {
            warnings.Add("normalized:capture.intentMode->" + intentMode);
        }

        // K-4: six slots, each a canonical #RRGGBB. An unparsable or wrong-length
        // string falls back to the preset for that slot, one warning for the whole
        // string - a hand-edited slots value is recoverable, not worth losing the
        // rest of the file over.
        var slots = NormalizeSlots(value.App.AccentSlots, warnings);
        var slotIndex = Math.Clamp(value.App.AccentSlotIndex, -1, slots.Count - 1);
        if (slotIndex != value.App.AccentSlotIndex)
        {
            warnings.Add(FormattableString.Invariant(
                $"clamped:app.accentSlotIndex:{value.App.AccentSlotIndex}->{slotIndex}"));
        }

        return value with
        {
            Capture = value.Capture with { IntentMode = intentMode },
            Feedback = ClampFeedback(value.Feedback, warnings),
            History = new HistorySettings(
                retention,
                previewLines,
                charsPerLine,
                diskQuota,
                maxItem,
                // The saved popup position is user data, not a range: the popup
                // clamps it into the work area when it opens (§2.6 R6).
                history.PopupPositionSaved,
                history.PopupLeftPx,
                history.PopupTopPx,
                detailFontSize),
            App = value.App with
            {
                CloseBehavior = behavior,
                AccentColor = accent,
                AccentSlots = string.Join("|", slots),
                AccentSlotIndex = slotIndex,
            },
            Diagnostics = ClampDiagnostics(value.Diagnostics, warnings),
        };
    }

    /// <summary>
    /// Parses the six slot colours, canonicalising each and falling back to the
    /// matching preset for anything unreadable (task M2-4I K-4).
    /// </summary>
    private static IReadOnlyList<string> NormalizeSlots(string stored, List<string> warnings)
    {
        var parts = stored is null ? [] : stored.Split('|');
        var normalized = new List<string>(AccentPalette.Presets.Count);
        var changed = parts.Length != AccentPalette.Presets.Count;

        for (var index = 0; index < AccentPalette.Presets.Count; index++)
        {
            var canonical = index < parts.Length
                ? AccentPalette.ToHex(AccentPalette.ParseOrDefault(parts[index]))
                : AccentPalette.ToHex(AccentPalette.Presets[index]);
            changed |= index < parts.Length && !string.Equals(canonical, parts[index], StringComparison.Ordinal);
            normalized.Add(canonical);
        }

        if (changed)
        {
            warnings.Add("normalized:app.accentSlots");
        }

        return normalized;
    }

    /// <summary>
    /// The index of <paramref name="accentColor"/> among the six slots, or
    /// <paramref name="fallback"/> when the accent belongs to no slot (a custom
    /// colour, or a v1-v7 file whose accent predates the slots).
    /// </summary>
    private static int IndexOfSlot(string storedSlots, string accentColor, int fallback)
    {
        var accent = AccentPalette.ToHex(AccentPalette.ParseOrDefault(accentColor));
        var parts = storedSlots is null ? [] : storedSlots.Split('|');
        for (var index = 0; index < parts.Length; index++)
        {
            if (string.Equals(
                    AccentPalette.ToHex(AccentPalette.ParseOrDefault(parts[index])),
                    accent,
                    StringComparison.Ordinal))
            {
                return index;
            }
        }

        return fallback;
    }

    /// <summary>
    /// Brings the diagnostics retention block into range (task M2-4D §4.5:
    /// days 1-365, counts 1-200) and reports one warning per change.
    /// </summary>
    private static DiagnosticsSettings ClampDiagnostics(DiagnosticsSettings diagnostics, List<string> warnings)
    {
        var dumpAge = Math.Clamp(diagnostics.DumpMaxAgeDays, SettingsDefaults.MinDiagnosticsMaxAgeDays, SettingsDefaults.MaxDiagnosticsMaxAgeDays);
        if (dumpAge != diagnostics.DumpMaxAgeDays)
        {
            warnings.Add(FormattableString.Invariant(
                $"clamped:diagnostics.dumpMaxAgeDays:{diagnostics.DumpMaxAgeDays}->{dumpAge}"));
        }

        var dumpCount = Math.Clamp(diagnostics.DumpMaxCount, SettingsDefaults.MinDiagnosticsMaxCount, SettingsDefaults.MaxDiagnosticsMaxCount);
        if (dumpCount != diagnostics.DumpMaxCount)
        {
            warnings.Add(FormattableString.Invariant(
                $"clamped:diagnostics.dumpMaxCount:{diagnostics.DumpMaxCount}->{dumpCount}"));
        }

        var logAge = Math.Clamp(diagnostics.LogMaxAgeDays, SettingsDefaults.MinDiagnosticsMaxAgeDays, SettingsDefaults.MaxDiagnosticsMaxAgeDays);
        if (logAge != diagnostics.LogMaxAgeDays)
        {
            warnings.Add(FormattableString.Invariant(
                $"clamped:diagnostics.logMaxAgeDays:{diagnostics.LogMaxAgeDays}->{logAge}"));
        }

        var logCount = Math.Clamp(diagnostics.LogMaxCount, SettingsDefaults.MinDiagnosticsMaxCount, SettingsDefaults.MaxDiagnosticsMaxCount);
        if (logCount != diagnostics.LogMaxCount)
        {
            warnings.Add(FormattableString.Invariant(
                $"clamped:diagnostics.logMaxCount:{diagnostics.LogMaxCount}->{logCount}"));
        }

        if (dumpAge != diagnostics.DumpMaxAgeDays || dumpCount != diagnostics.DumpMaxCount
            || logAge != diagnostics.LogMaxAgeDays || logCount != diagnostics.LogMaxCount)
        {
            return diagnostics with
            {
                DumpMaxAgeDays = dumpAge,
                DumpMaxCount = dumpCount,
                LogMaxAgeDays = logAge,
                LogMaxCount = logCount,
            };
        }

        return diagnostics;
    }

    /// <summary>
    /// Brings the feedback block into range. A hand-edited duration of 90000 ms
    /// is a typo, not a request for a 90-second animation, so it is clamped
    /// rather than honoured - and the change is reported.
    /// </summary>
    private static FeedbackSettings ClampFeedback(FeedbackSettings feedback, List<string> warnings)
    {
        var totalDuration = Math.Clamp(
            feedback.TotalDurationMs,
            SettingsDefaults.MinTotalDurationMs,
            SettingsDefaults.MaxTotalDurationMs);
        if (totalDuration != feedback.TotalDurationMs)
        {
            warnings.Add(FormattableString.Invariant(
                $"clamped:feedback.totalDurationMs:{feedback.TotalDurationMs}->{totalDuration}"));
        }

        var spriteHeight = Math.Clamp(
            feedback.SpriteTargetHeightPx,
            SettingsDefaults.MinSpriteTargetHeightPx,
            SettingsDefaults.MaxSpriteTargetHeightPx);
        if (spriteHeight != feedback.SpriteTargetHeightPx)
        {
            warnings.Add(FormattableString.Invariant(
                $"clamped:feedback.spriteTargetHeightPx:{feedback.SpriteTargetHeightPx}->{spriteHeight}"));
        }

        var haloThickness = Math.Clamp(
            feedback.HaloThicknessPx,
            SettingsDefaults.MinHaloThicknessPx,
            SettingsDefaults.MaxHaloThicknessPx);
        if (haloThickness != feedback.HaloThicknessPx)
        {
            warnings.Add(FormattableString.Invariant(
                $"clamped:feedback.haloThicknessPx:{feedback.HaloThicknessPx}->{haloThickness}"));
        }

        // NaN would poison every later opacity comparison, so it is treated as
        // "no value given" rather than clamped into 0 or 1 by accident.
        var spriteOpacity = double.IsNaN(feedback.SpriteOpacity)
            ? SettingsDefaults.DefaultSpriteOpacity
            : Math.Clamp(feedback.SpriteOpacity, 0.0, 1.0);
        if (!spriteOpacity.Equals(feedback.SpriteOpacity))
        {
            warnings.Add(FormattableString.Invariant(
                $"clamped:feedback.spriteOpacity:{feedback.SpriteOpacity}->{spriteOpacity}"));
        }

        var spriteId = string.IsNullOrWhiteSpace(feedback.SpriteId)
            ? SettingsDefaults.DefaultSpriteId
            : feedback.SpriteId;
        if (!string.Equals(spriteId, feedback.SpriteId, StringComparison.Ordinal))
        {
            warnings.Add("clamped:feedback.spriteId->default");
        }

        var motionPresetId = string.IsNullOrWhiteSpace(feedback.MotionPresetId)
            ? SettingsDefaults.DefaultMotionPresetId
            : feedback.MotionPresetId;
        if (!string.Equals(motionPresetId, feedback.MotionPresetId, StringComparison.Ordinal))
        {
            warnings.Add("clamped:feedback.motionPresetId->default");
        }

        // One bad token must not cost the user the whole palette: Parse skips
        // what it cannot read, and Format rewrites the survivors canonically.
        // This also caps a hand-edited file at the documented token limit.
        var colorHistory = HaloColorHistory.Format(
            HaloColorHistory.Parse(feedback.HaloColorHistory));
        if (!string.Equals(colorHistory, feedback.HaloColorHistory, StringComparison.Ordinal))
        {
            warnings.Add("normalized:feedback.haloColorHistory");
        }

        var haloSpread = Math.Clamp(
            feedback.HaloSpreadPx,
            SettingsDefaults.MinHaloSpreadPx,
            SettingsDefaults.MaxHaloSpreadPx);
        if (haloSpread != feedback.HaloSpreadPx)
        {
            warnings.Add(FormattableString.Invariant(
                $"clamped:feedback.haloSpreadPx:{feedback.HaloSpreadPx}->{haloSpread}"));
        }

        var haloIntensity = Math.Clamp(
            feedback.HaloIntensityPercent,
            SettingsDefaults.MinHaloIntensityPercent,
            SettingsDefaults.MaxHaloIntensityPercent);
        if (haloIntensity != feedback.HaloIntensityPercent)
        {
            warnings.Add(FormattableString.Invariant(
                $"clamped:feedback.haloIntensityPercent:{feedback.HaloIntensityPercent}->{haloIntensity}"));
        }

        // An unknown style or gradient mode must not stop the app: the halo
        // falls back to the documented default and the file is rewritten with it.
        var haloStyleId = SettingsDefaults.HaloStyleIds.FirstOrDefault(
            id => string.Equals(id, feedback.HaloStyleId, StringComparison.OrdinalIgnoreCase));
        if (haloStyleId is null)
        {
            haloStyleId = SettingsDefaults.DefaultHaloStyleId;
            warnings.Add("unknown-value:feedback.haloStyleId->soft");
        }
        else if (!string.Equals(haloStyleId, feedback.HaloStyleId, StringComparison.Ordinal))
        {
            warnings.Add("normalized:feedback.haloStyleId");
        }

        var haloGradientMode = SettingsDefaults.HaloGradientModes.FirstOrDefault(
            id => string.Equals(id, feedback.HaloGradientMode, StringComparison.OrdinalIgnoreCase));
        if (haloGradientMode is null)
        {
            haloGradientMode = SettingsDefaults.DefaultHaloGradientMode;
            warnings.Add("unknown-value:feedback.haloGradientMode->auto");
        }
        else if (!string.Equals(haloGradientMode, feedback.HaloGradientMode, StringComparison.Ordinal))
        {
            warnings.Add("normalized:feedback.haloGradientMode");
        }

        // Every slot survives; an empty or unreadable one is written as an empty
        // segment, which the settings page renders as a dashed, unassigned dot.
        // Formatting is canonical, so "||||" and a hand-spaced palette converge.
        var palette = ClipSprite.Core.Colors.HaloPalette.Format(
            ClipSprite.Core.Colors.HaloPalette.Parse(feedback.HaloPalette));
        if (!string.Equals(palette, feedback.HaloPalette, StringComparison.Ordinal))
        {
            warnings.Add("normalized:feedback.haloPalette");
        }

        // An unknown scope or edge token must not stop the app; the documented
        // default is stored instead and the change is reported.
        var haloAnchor = SettingsDefaults.HaloAnchorModes.FirstOrDefault(
            id => string.Equals(id, feedback.HaloAnchor, StringComparison.OrdinalIgnoreCase));
        if (haloAnchor is null)
        {
            haloAnchor = SettingsDefaults.DefaultHaloAnchor;
            warnings.Add("unknown-value:feedback.haloAnchor->selection");
        }
        else if (!string.Equals(haloAnchor, feedback.HaloAnchor, StringComparison.Ordinal))
        {
            warnings.Add("normalized:feedback.haloAnchor");
        }

        var haloEdges = feedback.HaloEdges;
        if (!TryNormalizeEdges(haloEdges, out var normalizedEdges))
        {
            normalizedEdges = SettingsDefaults.DefaultHaloEdges;
            warnings.Add("unknown-value:feedback.haloEdges->all");
        }
        else if (!string.Equals(normalizedEdges, haloEdges, StringComparison.Ordinal))
        {
            warnings.Add("normalized:feedback.haloEdges");
        }

        // The window-depth control is gone from the settings page: the band is
        // as deep as the halo is thick. The field stays in the file so an older
        // build can still read this one, but it is derived, not chosen.
        var windowDepth = Math.Clamp(
            haloThickness,
            SettingsDefaults.MinHaloWindowDepthPx,
            SettingsDefaults.MaxHaloWindowDepthPx);
        if (windowDepth != feedback.HaloWindowDepthPx)
        {
            warnings.Add(FormattableString.Invariant(
                $"derived:feedback.haloWindowDepthPx:{feedback.HaloWindowDepthPx}->{windowDepth}"));
        }

        var spriteDirection = SpriteDirectionText.Format(SpriteDirectionText.Parse(feedback.SpriteDirection));
        if (!string.Equals(spriteDirection, feedback.SpriteDirection, StringComparison.Ordinal))
        {
            warnings.Add("normalized:feedback.spriteDirection");
        }

        var spriteGap = Math.Clamp(
            feedback.SpriteGapPx,
            SettingsDefaults.MinSpriteGapPx,
            SettingsDefaults.MaxSpriteGapPx);
        if (spriteGap != feedback.SpriteGapPx)
        {
            warnings.Add(FormattableString.Invariant(
                $"clamped:feedback.spriteGapPx:{feedback.SpriteGapPx}->{spriteGap}"));
        }

        return feedback with
        {
            TotalDurationMs = totalDuration,
            SpriteTargetHeightPx = spriteHeight,
            HaloThicknessPx = haloThickness,
            SpriteOpacity = spriteOpacity,
            SpriteId = spriteId,
            MotionPresetId = motionPresetId,
            HaloColorHistory = colorHistory,
            HaloPalette = palette,
            HaloStyleId = haloStyleId,
            HaloSpreadPx = haloSpread,
            HaloIntensityPercent = haloIntensity,
            HaloGradientMode = haloGradientMode,
            HaloAnchor = haloAnchor,
            HaloEdges = normalizedEdges,
            HaloWindowDepthPx = windowDepth,
            SpriteDirection = spriteDirection,
            SpriteGapPx = spriteGap,
            SpriteAnchor = string.Equals(feedback.SpriteAnchor, "cursor", StringComparison.OrdinalIgnoreCase)
                ? "cursor"
                : "selection",
        };
    }

    private static bool TryNormalizeEdges(string? text, out string normalized)
    {
        normalized = SettingsDefaults.DefaultHaloEdges;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var tokens = text.Split(
            ',',
            StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

        if (tokens.Length == 0)
        {
            return false;
        }

        foreach (var token in tokens)
        {
            if (!string.Equals(token, HaloEdgeText.All, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(token, "top", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(token, "bottom", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(token, "left", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(token, "right", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        normalized = HaloEdgeText.Format(HaloEdgeText.Parse(text));
        return true;
    }

    /// <summary>
    /// The allowed retention count closest to <paramref name="value"/>; a tie
    /// goes to the smaller count so the answer never depends on array order.
    /// </summary>
    public static int NearestRetention(int value)
    {
        var best = SettingsDefaults.RetentionChoices[0];
        var bestDistance = Math.Abs((long)value - best);

        foreach (var choice in SettingsDefaults.RetentionChoices)
        {
            var distance = Math.Abs((long)value - choice);
            if (distance < bestDistance)
            {
                best = choice;
                bestDistance = distance;
            }
        }

        return best;
    }

    /// <summary>
    /// The allowed detail font size closest to <paramref name="value"/>; a tie
    /// goes to the smaller size so the answer never depends on array order.
    /// </summary>
    public static int NearestDetailFontSize(int value)
    {
        var best = SettingsDefaults.DetailFontSizes[0];
        var bestDistance = Math.Abs((long)value - best);

        foreach (var choice in SettingsDefaults.DetailFontSizes)
        {
            var distance = Math.Abs((long)value - choice);
            if (distance < bestDistance)
            {
                best = choice;
                bestDistance = distance;
            }
        }

        return best;
    }

    /// <summary>Same clamping, applied before a save so no file holds an invalid value.</summary>
    private static ClipSpriteSettings Normalize(ClipSpriteSettings value) => Clamp(value, []);

    private string? TryBackupCorruptFile()
    {
        var directory = Path.GetDirectoryName(ConfigPath);
        if (string.IsNullOrEmpty(directory))
        {
            directory = ".";
        }

        var stamp = _timeProvider.GetLocalNow().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var baseName = Path.GetFileNameWithoutExtension(ConfigPath) is { Length: > 0 } name ? name : "config";

        for (var attempt = 0; attempt < 100; attempt++)
        {
            var suffix = attempt == 0 ? string.Empty : "-" + attempt.ToString(CultureInfo.InvariantCulture);
            var candidate = Path.Combine(directory, FormattableString.Invariant($"{baseName}.corrupt-{stamp}{suffix}.json"));

            try
            {
                // overwrite: false - an earlier corrupt backup from the same
                // second is evidence too and must not be replaced.
                File.Move(ConfigPath, candidate, overwrite: false);
                Log?.Invoke("settings: backed up corrupt file to " + candidate);
                return candidate;
            }
            catch (IOException)
            {
                if (!File.Exists(ConfigPath))
                {
                    // Someone else already moved it; nothing left to back up.
                    return attempt == 0 ? candidate : null;
                }
            }
            catch (UnauthorizedAccessException)
            {
                Log?.Invoke("settings: could not back up corrupt file; it was left in place");
                return null;
            }
        }

        Log?.Invoke("settings: could not pick a backup name for the corrupt file");
        return null;
    }

    private static JsonElement? ReadObject(JsonElement parent, string name)
    {
        if (!TryGetProperty(parent, name, out var value))
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException(name + " is " + value.ValueKind);
        }

        return value;
    }

    private static bool TryGetProperty(JsonElement parent, string name, out JsonElement value)
    {
        if (parent.ValueKind != JsonValueKind.Object)
        {
            value = default;
            return false;
        }

        foreach (var property in parent.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static int ReadInt(JsonElement? parent, string name, int fallback, List<string> warnings)
    {
        if (parent is not { } element || !TryGetProperty(element, name, out var value))
        {
            return fallback;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
        {
            return number;
        }

        throw new FormatException(name + " is " + value.ValueKind);
    }

    private static uint ReadUInt(JsonElement? parent, string name, uint fallback, List<string> warnings)
    {
        if (parent is not { } element || !TryGetProperty(element, name, out var value))
        {
            return fallback;
        }

        if (value.ValueKind == JsonValueKind.Number)
        {
            if (value.TryGetUInt32(out var unsigned))
            {
                return unsigned;
            }

            // A colour written as a signed int (-1 for opaque white) is a
            // reasonable thing to hand-edit; it means the same 32 bits.
            if (value.TryGetInt64(out var signed) && signed is >= int.MinValue and <= int.MaxValue)
            {
                return unchecked((uint)(int)signed);
            }
        }

        throw new FormatException(name + " is " + value.ValueKind);
    }

    private static double ReadDouble(JsonElement? parent, string name, double fallback, List<string> warnings)
    {
        if (parent is not { } element || !TryGetProperty(element, name, out var value))
        {
            return fallback;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number))
        {
            return number;
        }

        throw new FormatException(name + " is " + value.ValueKind);
    }

    private static string ReadString(JsonElement? parent, string name, string fallback, List<string> warnings)
    {
        if (parent is not { } element || !TryGetProperty(element, name, out var value))
        {
            return fallback;
        }

        if (value.ValueKind == JsonValueKind.Null)
        {
            return fallback;
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            // Null is impossible here: a JSON string never gets here as null.
            return value.GetString() ?? fallback;
        }

        throw new FormatException(name + " is " + value.ValueKind);
    }

    /// <summary>
    /// Reads a string field without failing the whole document on a wrong JSON
    /// type. Used for values a user may hand-edit into a shape the writer never
    /// produces; a number or object there is ignored, not fatal.
    /// </summary>
    private static string ReadTolerantString(
        JsonElement? parent,
        string name,
        string fallback,
        List<string> warnings)
    {
        if (parent is not { } element || !TryGetProperty(element, name, out var value))
        {
            return fallback;
        }

        if (value.ValueKind == JsonValueKind.Null)
        {
            return fallback;
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            return value.GetString() ?? fallback;
        }

        warnings.Add("ignored:" + name + ":" + value.ValueKind.ToString().ToLowerInvariant());
        return fallback;
    }

    private static bool ReadBool(JsonElement? parent, string name, bool fallback, List<string> warnings)
    {
        if (parent is not { } element || !TryGetProperty(element, name, out var value))
        {
            return fallback;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw new FormatException(name + " is " + value.ValueKind),
        };
    }

    private static CloseBehavior ReadEnum(JsonElement? parent, string name, CloseBehavior fallback, List<string> warnings)
    {
        if (parent is not { } element || !TryGetProperty(element, name, out var value))
        {
            return fallback;
        }

        if (value.ValueKind == JsonValueKind.String &&
            Enum.TryParse<CloseBehavior>(value.GetString(), ignoreCase: true, out var parsed) &&
            Enum.IsDefined(parsed))
        {
            return parsed;
        }

        // An unknown enum name is a value problem, not a type problem: keep the
        // rest of the file and fall back to the default for this field.
        warnings.Add("unknown-value:" + name);
        return fallback;
    }
}
