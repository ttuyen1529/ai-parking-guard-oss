using System.Runtime.CompilerServices;
using Apg.Connectors.Streaming;
using Apg.Core.Events;

namespace Apg.Connectors.Onvif;

/// <summary>
/// Luồng sự kiện ONVIF dài hạn cho camera/đầu ghi hãng khác (TUY-109, docs/tech/02 mục 2.4 và 2.6): CreatePullPointSubscription,
/// vòng PullMessages (long-poll 10 s, tối đa 20 tin), Renew trước khi hết hạn. PullMessages lỗi 2 lần liên tiếp thì tạo lại
/// subscription với backoff 1→30 s; mất luồng quá 60 s thì báo <see cref="StreamStatus.EventsDown"/>; sai tài khoản 3 lần thì dừng
/// (<see cref="StreamStatus.AuthFailed"/>) để không khóa tài khoản trên thiết bị. Cùng hợp đồng trạng thái với
/// <see cref="NvrEventSubscription"/>.
/// </summary>
public sealed class OnvifPullPointEvents
{
    private readonly OnvifSoap _soap;
    private readonly string _deviceId;
    private readonly EventStreamOptions _options;
    private readonly TimeProvider _time;
    private readonly Action<StreamStatusChange>? _onStatus;

    public OnvifPullPointEvents(OnvifSoap soap, string deviceId, EventStreamOptions? options = null, TimeProvider? time = null, Action<StreamStatusChange>? onStatus = null)
    {
        _soap = soap;
        _deviceId = deviceId;
        _options = options ?? new EventStreamOptions();
        _time = time ?? TimeProvider.System;
        _onStatus = onStatus;
    }

    public TimeSpan PullTimeout { get; init; } = TimeSpan.FromSeconds(10);

    public int MessageLimit { get; init; } = 20;

    public TimeSpan Termination { get; init; } = TimeSpan.FromSeconds(60);

    public StreamStatus Status { get; private set; } = StreamStatus.Connecting;

    public async IAsyncEnumerable<NvrEvent> EventsAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var attempt = 0;
        var authFailures = 0;
        DateTimeOffset? downSince = null;
        var downReported = false;
        while (!ct.IsCancellationRequested)
        {
            SetStatus(attempt == 0 ? StreamStatus.Connecting : StreamStatus.Reconnecting, null);
            PullPointSubscription? sub = null;
            IReadOnlyDictionary<string, int> channels = new Dictionary<string, int>(StringComparer.Ordinal);
            string? detail = null;
            var unauthorized = false;
            try
            {
                channels = await _soap.GetVideoSourceChannelsAsync(ct).ConfigureAwait(false);
                sub = await _soap.CreatePullPointAsync(Termination, ct).ConfigureAwait(false);
            }
            catch (Exception e) when (e is OnvifFaultException or HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                detail = e.Message;
                unauthorized = e is OnvifFaultException { NotAuthorized: true };
            }

            if (sub is not null)
            {
                attempt = 0;
                authFailures = 0;
                downSince = null;
                downReported = false;
                SetStatus(StreamStatus.Connected, null);
                var renewAt = _time.GetUtcNow() + (Termination / 2);
                var failures = 0;
                while (!ct.IsCancellationRequested && failures < 2)
                {
                    IReadOnlyList<OnvifNotification> batch;
                    try
                    {
                        using var poll = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        poll.CancelAfter(PullTimeout + TimeSpan.FromSeconds(5)); // thiết bị không trả lời quá hạn long-poll: coi như lỗi
                        batch = await _soap.PullMessagesAsync(sub, PullTimeout, MessageLimit, poll.Token).ConfigureAwait(false);
                        failures = 0;
                    }
                    catch (Exception e) when (e is OnvifFaultException or HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested)
                    {
                        failures++;
                        detail = e.Message;
                        unauthorized = e is OnvifFaultException { NotAuthorized: true };
                        continue;
                    }

                    var now = _time.GetUtcNow();
                    foreach (var n in batch)
                    {
                        if (OnvifEventMapper.Map(_deviceId, n, channels, now) is { } ev)
                        {
                            yield return ev;
                        }
                    }

                    if (now >= renewAt)
                    {
                        try
                        {
                            await _soap.RenewAsync(sub, Termination, ct).ConfigureAwait(false);
                            renewAt = now + (Termination / 2);
                        }
                        catch (Exception e) when (e is OnvifFaultException or HttpRequestException && !ct.IsCancellationRequested)
                        {
                            failures++;
                            detail = "Renew: " + e.Message;
                        }
                    }
                }

                await TryUnsubscribe(sub).ConfigureAwait(false);
            }

            if (ct.IsCancellationRequested)
            {
                break;
            }

            if (unauthorized && ++authFailures >= _options.MaxAuthFailures)
            {
                SetStatus(StreamStatus.AuthFailed, detail);
                yield break;
            }

            var down = _time.GetUtcNow();
            downSince ??= down;
            var delay = _options.Backoff[Math.Min(attempt, _options.Backoff.Count - 1)];
            attempt++;
            await Task.Delay(delay, _time, ct).ConfigureAwait(false);
            if (!downReported && _time.GetUtcNow() - downSince >= _options.EventsDownAfter)
            {
                downReported = true;
                SetStatus(StreamStatus.EventsDown, detail);
            }
        }
    }

    private async Task TryUnsubscribe(PullPointSubscription sub)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await _soap.UnsubscribeAsync(sub, cts.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is OnvifFaultException or HttpRequestException or OperationCanceledException)
        {
            // thiết bị tự hủy khi hết hạn
        }
    }

    private void SetStatus(StreamStatus s, string? detail)
    {
        if (Status == s && s is not StreamStatus.EventsDown)
        {
            return;
        }

        Status = s;
        _onStatus?.Invoke(new StreamStatusChange(_deviceId, s, detail, _time.GetUtcNow()));
    }
}
