using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using SpicaKg.Backend;

namespace SpicaKg.App;

public sealed partial class AppStore
{
    private const long CheckInPollMs = 30_000;
    private bool _checkInInFlight;
    private string _checkInAttemptKey = "";
    private long _nextCheckInPollAt;
    private string _checkInDay = "";
    private string _checkInUserId = "";
    private string _checkInResult = "";

    public bool CheckedInToday => Auth is { } auth
        && _checkInDay == BeijingToday()
        && _checkInUserId == auth.UserId;

    public string CheckInDay => _checkInDay;
    public string CheckInResult => _checkInResult;

    private static string BeijingToday()
        => DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private void InitCheckIn()
    {
        _checkInDay = _prefs.CheckInDay;
        _checkInUserId = _prefs.CheckInUserId;
        _checkInResult = _prefs.CheckInResult;
    }

    // 应用保持打开跨天时也检查一次；真正执行由 TryStartDailyCheckIn 按天和账号去重
    private void CheckInTick()
    {
        if (!IsSignedIn) return;
        long now = Environment.TickCount64;
        if (now < _nextCheckInPollAt) return;
        _nextCheckInPollAt = now + CheckInPollMs;
        TryStartDailyCheckIn();
    }

    private void TryStartDailyCheckIn()
    {
        var auth = Auth;
        if (auth is null || _checkInInFlight) return;
        string day = BeijingToday();
        if (_checkInDay == day && _checkInUserId == auth.UserId) return;
        string key = auth.UserId + "|" + day;
        if (_checkInAttemptKey == key) return;
        _checkInAttemptKey = key;
        _checkInInFlight = true;
        string userId = auth.UserId;

        Interlocked.Increment(ref _pendingRequests);
        RunDetached("daily check-in", async () =>
        {
            try
            {
                DailyCheckInResult? result = null;
                string? error = null;
                try
                {
                    result = await _backend.CheckInAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    error = Describe(ex);
                }
                Post(() =>
                {
                    _checkInInFlight = false;
                    if (Auth is not { } current || current.UserId != userId) return;
                    if (result is null)
                    {
                        _checkInResult = $"签到失败：{error ?? "未知错误"}";
                        Notice = _checkInResult;
                    }
                    else
                    {
                        _checkInResult = result.Summary;
                        if (result.Completed)
                        {
                            _checkInDay = day;
                            _checkInUserId = userId;
                            if (result.Changed) Notice = result.Summary;
                        }
                        else
                        {
                            Notice = result.Summary;
                        }
                    }
                    _localDirty = true;
                });
            }
            finally
            {
                Interlocked.Decrement(ref _pendingRequests);
                NotifyWake();
            }
        });
    }
}
