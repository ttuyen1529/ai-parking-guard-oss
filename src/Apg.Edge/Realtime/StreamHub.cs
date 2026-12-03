using System.Text.Json;
using System.Threading.Channels;
using Apg.Edge.Api;
using Apg.Edge.Json;

namespace Apg.Edge.Realtime;

/// <summary>
/// Phát tin WebSocket <c>/api/v1/stream</c> (06 mục 6.6): mỗi tin có <c>seq</c> tăng dần, giữ 500 tin gần nhất để client
/// nối lại bằng <c>since_seq</c>; quá cũ thì client nhận <c>resync</c> và gọi lại <c>/counter/snapshot</c>.
/// </summary>
public sealed class StreamHub(TimeProvider time)
{
    public const int Retained = 500;

    private static readonly HashSet<string> TrayTypes = new(StringComparer.Ordinal)
    {
        "hello", "alert.created", "alert.updated", "sound.play", "system.status", "site.updated", "resync", "pong",
    };

    private readonly Lock _gate = new();
    private readonly LinkedList<(long Seq, string Type, string Json)> _ring = new();
    private readonly List<Subscriber> _subs = [];
    private long _seq;

    public long Seq
    {
        get
        {
            lock (_gate)
            {
                return _seq;
            }
        }
    }

    public string Envelope(long seq, string type, object data) =>
        JsonSerializer.Serialize(new { seq, type, ts = time.GetUtcNow(), data }, ApiJson.Options);

    public void Publish(string type, object data)
    {
        lock (_gate)
        {
            var seq = ++_seq;
            var json = Envelope(seq, type, data);
            _ring.AddLast((seq, type, json));
            if (_ring.Count > Retained)
            {
                _ring.RemoveFirst();
            }

            foreach (var s in _subs)
            {
                if (s.Accepts(type))
                {
                    // Client quá chậm: bỏ tin cũ nhất; client sẽ thấy lỗ hổng seq và tự resync.
                    s.Channel.Writer.TryWrite(json);
                }
            }
        }
    }

    /// <summary>Đăng ký nhận tin. Trả về các tin cần phát lại, hoặc null nếu <paramref name="sinceSeq"/> quá cũ (cần resync).</summary>
    public (Subscriber Sub, IReadOnlyList<string>? Replay) Subscribe(Role role, long? sinceSeq)
    {
        lock (_gate)
        {
            var sub = new Subscriber(this, role);
            _subs.Add(sub);
            if (sinceSeq is not { } since)
            {
                return (sub, []);
            }

            if (since > _seq)
            {
                return (sub, null); // edge đã khởi động lại, seq bị đặt lại
            }

            var oldest = _ring.First?.Value.Seq ?? _seq + 1;
            if (since < oldest - 1)
            {
                return (sub, null);
            }

            return (sub, [.. _ring.Where(m => m.Seq > since && sub.Accepts(m.Type)).Select(m => m.Json)]);
        }
    }

    private void Remove(Subscriber s)
    {
        lock (_gate)
        {
            _subs.Remove(s);
        }
    }

    public sealed class Subscriber : IDisposable
    {
        private readonly StreamHub _hub;

        internal Subscriber(StreamHub hub, Role role)
        {
            _hub = hub;
            Role = role;
        }

        public Role Role { get; }

        public Channel<string> Channel { get; } = System.Threading.Channels.Channel.CreateBounded<string>(
            new BoundedChannelOptions(1000) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

        internal bool Accepts(string type) => Role != Role.Tray || TrayTypes.Contains(type);

        public void Dispose()
        {
            _hub.Remove(this);
            Channel.Writer.TryComplete();
        }
    }
}
