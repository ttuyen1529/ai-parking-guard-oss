using Apg.Connectors.Multipart;
using Apg.Core.Events;

namespace Apg.Connectors.Streaming;

/// <summary>Phần riêng của từng hãng trong luồng sự kiện dài hạn: đường dẫn và cách đọc một phần.</summary>
public interface IEventProtocol
{
    string Vendor { get; }

    /// <summary>Đường dẫn tương đối tới luồng sự kiện, ví dụ <c>/ISAPI/Event/notification/alertStream</c>.</summary>
    string EventsPath { get; }

    /// <summary>Boundary dùng khi header Content-Type không có (vài firmware bỏ).</summary>
    string DefaultBoundary { get; }

    /// <summary>Hãng chỉ gửi "active" lặp lại (Hikvision) thì cần gộp thành Start/Stop.</summary>
    bool NeedsCoalescing { get; }

    NvrEvent? Parse(string deviceId, MultipartPart part, DateTimeOffset received);
}
