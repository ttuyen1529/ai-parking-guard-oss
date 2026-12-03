namespace Apg.Connectors.Streaming;

/// <summary>Thông số độ tin cậy kết nối (docs/tech/02 mục 2.6).</summary>
public sealed record EventStreamOptions
{
    /// <summary>Không nhận được phần nào trong khoảng này thì đóng và kết nối lại. Dahua 15 s, Hikvision 30 s.</summary>
    public TimeSpan Watchdog { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Chờ giữa các lần thử: 1, 2, 4, 8, 16, 30 s rồi giữ ở 30 s.</summary>
    public IReadOnlyList<TimeSpan> Backoff { get; init; } =
        [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4),
         TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(16), TimeSpan.FromSeconds(30)];

    /// <summary>Mất luồng liên tục quá khoảng này thì phát <see cref="StreamStatus.EventsDown"/>.</summary>
    public TimeSpan EventsDownAfter { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>401 liên tiếp bao nhiêu lần thì dừng hẳn, tránh khóa tài khoản trên đầu ghi.</summary>
    public int MaxAuthFailures { get; init; } = 3;

    /// <summary>Hết bản tin "active" trong khoảng này thì phát Stop (Hikvision).</summary>
    public TimeSpan CoalesceStopAfter { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>Chu kỳ quét để phát Stop cho sự kiện đã im.</summary>
    public TimeSpan SweepInterval { get; init; } = TimeSpan.FromSeconds(1);

    public static EventStreamOptions ForDahua() => new() { Watchdog = TimeSpan.FromSeconds(15) };

    public static EventStreamOptions ForHikvision() => new();
}

public enum StreamStatus
{
    Connecting,
    Connected,
    Reconnecting,
    /// <summary>Mã <c>nvr_events_down</c>: mất luồng quá <see cref="EventStreamOptions.EventsDownAfter"/>.</summary>
    EventsDown,
    /// <summary>Mã <c>device_auth_failed</c>: đã dừng thử.</summary>
    AuthFailed,
}

public sealed record StreamStatusChange(string DeviceId, StreamStatus Status, string? Detail, DateTimeOffset At);
