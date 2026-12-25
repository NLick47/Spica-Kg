using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SpicaKg;
using SpicaKg.App;
using SpicaKg.Backend;
using SpicaKg.Playback;

internal static partial class Program
{
    private static int _failures;

    private static void Check(bool ok, string name, string? detail = null)
    {
        if (ok)
        {
            Console.WriteLine("ok   " + name);
        }
        else
        {
            Console.WriteLine("FAIL " + name + (string.IsNullOrEmpty(detail) ? "" : " (" + detail + ")"));
            _failures++;
        }
    }

    private static int Main()
    {
        RestoredTrackResumesAtSavedPosition();
        SeekDuringPrepareUpdatesTarget();
        PauseDuringPrepareUsesIntent();
        SeekWhilePlayingNeverBacktracks();
        RestoredNearEndStartsFromZero();
        QueueNavigationTests();
        QueueOrderTests();
        QueueModeTests();
        ManualQueueTests();
        ManualQueueLimitTests();
        QueuePersistenceTests();
        ContextSelectionSurvivesSnapshotRestore();
        PlaybackErrorTests();
        TemporaryPlaybackTests();
        QualitySwitchTransactionTests();
        DegradedSourceQualityRecoveryReportsActualQuality();
        OverlappingQualitySwitchRestoresConfirmedSource();
        QualitySwitchKeepsLyricProgress();
        SourceSwapTimelineNeverRegresses();
        FreezeAndPreparingStateTransitions();
        SourceOffsetMapsCanonicalTimeline();
        SourceMisalignmentIsReconciled();
        UnpositionableSourceFailsExplicitly();
        AudioLoadTimeoutFailsExplicitly();
        QualitySwitchDuringPrepareAppliesSeekAndPause();
        QualityLoadFailureRollsBackSource();
        InitialSourceSwitchCancelsStaleRequest();
        ContentReloadStopsPlaybackStartedDuringReload();
        InitialQualityFailureRetriesPreviousQuality();
        SeekIsTransactionalAndLyricsFollowTarget();
        RepeatedAndPausedSeeksUseLatestTarget();
        SeekRetriesAndFailsExplicitly();
        StaleIntermediateSeekIsRejected();
        PausedSeekClampsToActualDuration();
        LiveBufferingFreezesConfirmedTime();
        SongMetadataRefresh();
        LocalStorageLayout();
        SessionStorageRules();
        PlaybackSnapshotWriteAmplification();
        SearchHistoryRules();
        DesktopLyricsPrefs();
        TrayLyricsPreference();
        MiniWindowPrefs();
        SettingsPreferences();
        LocalDataCacheMaintenance();
        QualityFallbackByAuth();
        LegacyBestQualityPreference();
        AutoCheckInOncePerDay();
        DiscoverFeedTests();
        AudioPlayerSelection();
        AppUpdateCheckerTests();
        if (OperatingSystem.IsMacOS()) MacNowPlayingUpdates();
        if (OperatingSystem.IsMacOS()) MacPlayerPlaysLocalFile();
        if (OperatingSystem.IsMacOS()) MacTrayTextEncoding();
        if (OperatingSystem.IsWindows()) WindowsPlayerSeeksBeforePlaying();
        if (OperatingSystem.IsWindows()) WindowsClockSeeksStaySynced();
        Console.WriteLine(_failures == 0 ? "all playback tests passed" : $"{_failures} failure(s)");
        return _failures == 0 ? 0 : 1;
    }

    private static Song MakeSong(int duration = 240) => new(
        "id1", "Test Song", "Artist", "Album", duration, "", "320K", "", "", 0, false, "hash1");

    private static Song MakeSong(string id, string title, int duration = 240) => new(
        id, title, "Artist", "Album", duration, "", "320K", "", "", 0, false, "hash-" + id);

    private static Song[] MakeSongs(int count)
    {
        var songs = new Song[count];
        for (int i = 0; i < count; i++)
            songs[i] = MakeSong("s" + i, "Song " + i);
        return songs;
    }

    private static string CurrentId(AppStore store) => store.Player!.Current.Id;

    private static LyricLine[] MakeLyrics() =>
    [
        new LyricLine(0, "line0"),
        new LyricLine(100, "line100"),
        new LyricLine(150, "line150"),
        new LyricLine(200, "line200"),
        new LyricLine(230, "line230"),
    ];

    private static AppStore NewStore(FakeBackend backend, ScriptedAudioPlayer audio, LocalState? saved = null)
    {
        var local = new MemoryLocalStateStore();
        if (saved is not null) local.Save(saved);
        var store = new AppStore(backend, new NullSessions(), local, audio);
        store.Start();
        WaitFor(store, () => store.Content == LoadState.Ready, "content ready");
        return store;
    }

    private static void WaitFor(AppStore store, Func<bool> condition, string what, int timeoutMs = 3000)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.ElapsedMilliseconds > timeoutMs)
                throw new TimeoutException($"等待超时：{what}");
            Thread.Sleep(2);
            store.Pump();
        }
        store.Pump();
    }

    private static void Step(AppStore store, int frames = 1)
    {
        for (int i = 0; i < frames; i++)
        {
            store.Update();
            store.Pump();
        }
    }

    private static void WaitStep(AppStore store, Func<bool> condition, string what, int timeoutMs = 3000)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.ElapsedMilliseconds > timeoutMs)
                throw new TimeoutException($"等待超时：{what}");
            Thread.Sleep(2);
            Step(store);
        }
    }

    private static int ExpectedLyric(double position)
    {
        var lines = MakeLyrics();
        int k = 0;
        for (int i = 0; i < lines.Length; i++)
            if (lines[i].Time <= position) k = i;
        return k;
    }
}
