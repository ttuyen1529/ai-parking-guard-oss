using System.Collections.Concurrent;
using System.IO.Pipelines;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Apg.Connectors.Streaming;
using Apg.Core.Events;

namespace Apg.Connectors.Tests.Streaming;

public sealed class NvrEventSubscriptionTests
{
    private static readonly EventStreamOptions Fast = new()
    {
        Watchdog = TimeSpan.FromMilliseconds(300),
        Backoff = [TimeSpan.FromMilliseconds(10)],
        EventsDownAfter = TimeSpan.FromMilliseconds(80),
        SweepInterval = TimeSpan.FromMilliseconds(50),
        CoalesceStopAfter = TimeSpan.FromMilliseconds(150),
    };

    [Fact]
    public async Task HikvisionStream_IsNormalizedAndCoalesced()
    {
        // Lần đầu trả fixture, các lần kết nối lại sau trả 503 để chỉ có một lượt dữ liệu.
        var first = 0;
        var handler = new StubHandler(_ => Interlocked.Exchange(ref first, 1) == 0
            ? Multipart(Fixture.Bytes("hikvision/synthetic-alertstream.txt"), "boundary")
            : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var statuses = new ConcurrentQueue<StreamStatus>();
        var sub = new NvrEventSubscription(Client(handler), HikvisionProtocol.Instance, "nvr-1", Fast, onStatus: s => statuses.Enqueue(s.Status));

        // 1 heartbeat + 4 Start + 4 Stop do gộp sau khi im.
        var events = await Take(sub, 9);

        // 3 bản tin fielddetection active chỉ ra 1 Start.
        Assert.Single(events, e => e.Kind == NvrEventKind.Intrusion && e.State == EventState.Start);
        Assert.Contains(events, e => e.Kind == NvrEventKind.Heartbeat);
        Assert.Contains(events, e => e.Kind == NvrEventKind.Intrusion && e.State == EventState.Stop);
        Assert.Contains(StreamStatus.Connected, statuses);
        Assert.Equal("/ISAPI/Event/notification/alertStream", handler.Paths.First());
    }

    [Fact]
    public async Task RepeatedUnauthorized_StopsAfterThreeTries()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        var statuses = new ConcurrentQueue<StreamStatusChange>();
        var sub = new NvrEventSubscription(Client(handler), DahuaProtocol.Instance, "nvr-2", Fast, onStatus: statuses.Enqueue);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await foreach (var _ in sub.EventsAsync(cts.Token))
        {
            Assert.Fail("không được có sự kiện");
        }

        Assert.False(cts.IsCancellationRequested, "phải tự dừng, không chờ hết giờ");
        Assert.Equal(3, handler.Calls);
        Assert.Equal(StreamStatus.AuthFailed, statuses.Last().Status);
    }

    [Fact]
    public async Task SilentStream_TripsWatchdogAndReconnects()
    {
        var handler = new StubHandler(_ =>
        {
            // Gửi 1 heartbeat rồi im, không đóng kết nối.
            var pipe = new Pipe();
            var hb = Encoding.ASCII.GetBytes("--myboundary\r\nContent-Type: text/plain\r\nContent-Length: 9\r\n\r\nHeartbeat\r\n");
            pipe.Writer.WriteAsync(hb).AsTask().GetAwaiter().GetResult();
            return Response(new StreamContent(pipe.Reader.AsStream()), "myboundary");
        });
        var sub = new NvrEventSubscription(Client(handler), DahuaProtocol.Instance, "nvr-2", Fast);

        var events = await Take(sub, 2);

        Assert.All(events, e => Assert.Equal(NvrEventKind.Heartbeat, e.Kind));
        Assert.True(handler.Calls >= 2);
    }

    [Fact]
    public async Task PersistentNetworkError_ReportsEventsDownOnce()
    {
        var handler = new StubHandler(_ => throw new HttpRequestException("connection refused"));
        var statuses = new ConcurrentQueue<StreamStatus>();
        var sub = new NvrEventSubscription(Client(handler), DahuaProtocol.Instance, "nvr-2", Fast, onStatus: s => statuses.Enqueue(s.Status));

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(400));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in sub.EventsAsync(cts.Token))
            {
            }
        });

        Assert.Equal(1, statuses.Count(s => s == StreamStatus.EventsDown));
        Assert.True(handler.Calls > 3);
    }

    private static HttpClient Client(HttpMessageHandler h) => new(h) { BaseAddress = new Uri("http://192.0.2.10"), Timeout = Timeout.InfiniteTimeSpan };

    private static HttpResponseMessage Multipart(byte[] body, string boundary) => Response(new ByteArrayContent(body), boundary);

    private static HttpResponseMessage Response(HttpContent content, string boundary)
    {
        content.Headers.ContentType = MediaTypeHeaderValue.Parse($"multipart/mixed; boundary={boundary}");
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    private static async Task<List<NvrEvent>> Take(NvrEventSubscription sub, int count)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var list = new List<NvrEvent>();
        await foreach (var e in sub.EventsAsync(cts.Token))
        {
            list.Add(e);
            if (list.Count == count)
            {
                break;
            }
        }

        return list;
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public ConcurrentQueue<string> Paths { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            Paths.Enqueue(request.RequestUri!.AbsolutePath);
            return Task.FromResult(respond(request));
        }
    }
}
