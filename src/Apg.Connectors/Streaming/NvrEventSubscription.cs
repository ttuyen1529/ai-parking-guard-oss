using System.IO.Pipelines;
using System.Net;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Apg.Connectors.Multipart;
using Apg.Core.Events;

namespace Apg.Connectors.Streaming;

/// <summary>
/// Giữ <b>một</b> luồng sự kiện dài hạn cho cả đầu ghi: kết nối, đọc multipart, chuẩn hóa, gộp Start/Stop,
/// watchdog khi im lặng, kết nối lại có backoff, dừng khi sai mật khẩu (docs/tech/02 mục 2.6).
/// <para>
/// <see cref="HttpClient"/> do bên gọi tạo, với <c>Credentials</c> Digest và <c>BaseAddress</c> là địa chỉ đầu ghi;
/// <see cref="HttpClient.Timeout"/> nên đặt <see cref="Timeout.InfiniteTimeSpan"/> vì luồng không bao giờ kết thúc.
/// </para>
/// </summary>
public sealed class NvrEventSubscription
{
    private readonly HttpClient _http;
    private readonly IEventProtocol _protocol;
    private readonly string _deviceId;
    private readonly EventStreamOptions _options;
    private readonly TimeProvider _time;
    private readonly Action<StreamStatusChange>? _onStatus;

    public NvrEventSubscription(
        HttpClient http,
        IEventProtocol protocol,
        string deviceId,
        EventStreamOptions? options = null,
        TimeProvider? time = null,
        Action<StreamStatusChange>? onStatus = null)
    {
        _http = http;
        _protocol = protocol;
        _deviceId = deviceId;
        _options = options ?? new EventStreamOptions();
        _time = time ?? TimeProvider.System;
        _onStatus = onStatus;
    }

    public StreamStatus Status { get; private set; } = StreamStatus.Connecting;

    /// <summary>Chạy tới khi hủy hoặc tới khi sai mật khẩu quá giới hạn.</summary>
    public async IAsyncEnumerable<NvrEvent> EventsAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var channel = System.Threading.Channels.Channel.CreateBounded<NvrEvent>(new BoundedChannelOptions(1024)
        {
            SingleReader = true,
            FullMode = BoundedChannelFullMode.DropOldest,
        });

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var pump = Task.Run(() => PumpAsync(channel.Writer, stop.Token), CancellationToken.None);

        try
        {
            await foreach (var ev in channel.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                yield return ev;
            }
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            try
            {
                await pump.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // dừng bình thường
            }
        }
    }

    private async Task PumpAsync(ChannelWriter<NvrEvent> writer, CancellationToken ct)
    {
        var coalescer = _protocol.NeedsCoalescing ? new EventStateCoalescer(_time, _options.CoalesceStopAfter) : null;
        var gate = new Lock();
        using var sweeper = coalescer is null ? null : _time.CreateTimer(
            _ =>
            {
                lock (gate)
                {
                    foreach (var e in coalescer.Sweep())
                    {
                        writer.TryWrite(e);
                    }
                }
            },
            null, _options.SweepInterval, _options.SweepInterval);

        void Emit(NvrEvent raw)
        {
            if (coalescer is null)
            {
                writer.TryWrite(raw);
                return;
            }

            lock (gate)
            {
                foreach (var e in coalescer.Observe(raw))
                {
                    writer.TryWrite(e);
                }
            }
        }

        var attempt = 0;
        var authFailures = 0;
        DateTimeOffset? downSince = null;
        var downReported = false;

        try
        {
            while (!ct.IsCancellationRequested)
            {
                SetStatus(attempt == 0 ? StreamStatus.Connecting : StreamStatus.Reconnecting, null);
                var outcome = await RunOnceAsync(Emit, () =>
                {
                    attempt = 0;
                    authFailures = 0;
                    downSince = null;
                    downReported = false;
                    SetStatus(StreamStatus.Connected, null);
                }, ct).ConfigureAwait(false);

                if (ct.IsCancellationRequested)
                {
                    break;
                }

                if (outcome.Unauthorized)
                {
                    if (++authFailures >= _options.MaxAuthFailures)
                    {
                        SetStatus(StreamStatus.AuthFailed, outcome.Detail);
                        return;
                    }
                }
                else
                {
                    authFailures = 0;
                }

                var now = _time.GetUtcNow();
                downSince ??= now;
                if (!downReported && now - downSince >= _options.EventsDownAfter)
                {
                    downReported = true;
                    SetStatus(StreamStatus.EventsDown, outcome.Detail);
                }

                var delay = _options.Backoff[Math.Min(attempt, _options.Backoff.Count - 1)];
                attempt++;
                await Task.Delay(delay, _time, ct).ConfigureAwait(false);

                // Tính cả thời gian chờ vào khoảng mất luồng.
                if (!downReported && _time.GetUtcNow() - downSince >= _options.EventsDownAfter)
                {
                    downReported = true;
                    SetStatus(StreamStatus.EventsDown, outcome.Detail);
                }
            }
        }
        finally
        {
            writer.TryComplete();
        }
    }

    private readonly record struct Outcome(bool Unauthorized, string? Detail);

    private async Task<Outcome> RunOnceAsync(Action<NvrEvent> emit, Action onConnected, CancellationToken ct)
    {
        using var watchdogCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var watchdogFired = false;
        using var watchdog = _time.CreateTimer(
            _ =>
            {
                watchdogFired = true;
                try
                {
                    watchdogCts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // đã xong lượt này
                }
            },
            null, _options.Watchdog, Timeout.InfiniteTimeSpan);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(_protocol.EventsPath, UriKind.Relative));
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, watchdogCts.Token)
                .ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                return new Outcome(true, "401 Unauthorized");
            }

            if (!response.IsSuccessStatusCode)
            {
                return new Outcome(false, $"HTTP {(int)response.StatusCode}");
            }

            onConnected();
            var boundary = MultipartStreamReader.BoundaryFromContentType(response.Content.Headers.ContentType?.ToString())
                ?? _protocol.DefaultBoundary;

            var stream = await response.Content.ReadAsStreamAsync(watchdogCts.Token).ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                var reader = PipeReader.Create(stream);
                await foreach (var part in MultipartStreamReader.ReadPartsAsync(reader, boundary, watchdogCts.Token).ConfigureAwait(false))
                {
                    watchdog.Change(_options.Watchdog, Timeout.InfiniteTimeSpan);
                    if (_protocol.Parse(_deviceId, part, _time.GetUtcNow()) is { } ev)
                    {
                        emit(ev);
                    }
                }
            }

            return new Outcome(false, "luồng đóng");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new Outcome(false, watchdogFired ? "watchdog: luồng im lặng" : "hủy");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or System.Xml.XmlException)
        {
            return new Outcome(false, ex.Message);
        }
    }

    private void SetStatus(StreamStatus status, string? detail)
    {
        if (Status == status && status != StreamStatus.Reconnecting)
        {
            return;
        }

        Status = status;
        _onStatus?.Invoke(new StreamStatusChange(_deviceId, status, detail, _time.GetUtcNow()));
    }
}
