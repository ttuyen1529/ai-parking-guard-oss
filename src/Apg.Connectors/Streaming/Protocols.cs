using Apg.Connectors.Dahua;
using Apg.Connectors.Hikvision;
using Apg.Connectors.Multipart;
using Apg.Core.Events;

namespace Apg.Connectors.Streaming;

public sealed class HikvisionProtocol : IEventProtocol
{
    public static readonly HikvisionProtocol Instance = new();

    public string Vendor => "hikvision";

    public string EventsPath => "/ISAPI/Event/notification/alertStream";

    public string DefaultBoundary => "boundary";

    public bool NeedsCoalescing => true;

    public NvrEvent? Parse(string deviceId, MultipartPart part, DateTimeOffset received)
    {
        ArgumentNullException.ThrowIfNull(part);
        return HikvisionEventParser.Parse(deviceId, part.Body.Span, part.ContentType, received);
    }
}

public sealed class DahuaProtocol : IEventProtocol
{
    public static readonly DahuaProtocol Instance = new();

    public string Vendor => "dahua";

    public string EventsPath => "/cgi-bin/eventManager.cgi?action=attach&codes=[All]&heartbeat=5";

    public string DefaultBoundary => "myboundary";

    public bool NeedsCoalescing => false;

    public NvrEvent? Parse(string deviceId, MultipartPart part, DateTimeOffset received)
    {
        ArgumentNullException.ThrowIfNull(part);
        return DahuaEventParser.Parse(deviceId, part.Body.Span, received);
    }
}
