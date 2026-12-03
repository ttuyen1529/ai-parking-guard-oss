using System.Text;

namespace FakeNvr;

/// <summary>
/// Giả lập đủ cho edge chạy thử không cần thiết bị: deviceInfo, danh sách kênh, ảnh chụp, luồng sự kiện.
/// Chưa có Digest auth (chấp nhận mọi tài khoản); thêm khi có fixture thật (TUY-107/108).
/// </summary>
public static class FakeNvrApp
{
    // Ảnh thử 320x180 (ffmpeg testsrc2), để giao diện hiển thị được ảnh chụp.
    private static readonly byte[] TinyJpeg = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "snapshot.jpg"));

    public static WebApplication Build(string[] args, string? fixturesDir = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        var app = builder.Build();
        var fixtures = fixturesDir ?? Path.Combine(AppContext.BaseDirectory, "fixtures");
        var channels = int.TryParse(app.Configuration["channels"], System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 4;
        // OB-9: tên kênh như chủ quán hay đặt, để thử đoán vai trò. --names "Bai xe,Cong,Quay thu ngan,Camera 04"
        var names = (app.Configuration["names"] ?? "Bai xe,Cổng,Quầy thu ngân").Split(',', StringSplitOptions.TrimEntries);
        string Name(int i) => i <= names.Length && names[i - 1].Length > 0 ? names[i - 1] : $"Camera {i:00}";

        app.MapGet("/ISAPI/System/deviceInfo", () => Results.Content(
            """
            <?xml version="1.0" encoding="UTF-8"?>
            <DeviceInfo version="2.0" xmlns="http://www.hikvision.com/ver20/XMLSchema">
            <deviceName>FakeNVR</deviceName><model>FAKE-7604NI</model><serialNumber>FAKE0001</serialNumber>
            <firmwareVersion>V0.0.0</firmwareVersion><deviceType>NVR</deviceType>
            </DeviceInfo>
            """, "application/xml"));

        app.MapGet("/ISAPI/ContentMgmt/InputProxy/channels", () => Results.Content(
            "<InputProxyChannelList>" +
            string.Concat(Enumerable.Range(1, channels).Select(i => $"<InputProxyChannel><id>{i}</id><name>{System.Security.SecurityElement.Escape(Name(i))}</name></InputProxyChannel>")) +
            "</InputProxyChannelList>", "application/xml"));

        app.MapGet("/ISAPI/Smart/FieldDetection/{ch}", () => Results.File(Path.Combine(fixtures, "hikvision", "synthetic-fielddetection.xml"), "application/xml"));
        app.MapGet("/ISAPI/Smart/LineDetection/{ch}", () => Results.File(Path.Combine(fixtures, "hikvision", "synthetic-linedetection.xml"), "application/xml"));
        app.MapGet("/ISAPI/Streaming/channels/{id}/picture", () => Results.Bytes(TinyJpeg, "image/jpeg"));
        app.MapGet("/cgi-bin/snapshot.cgi", () => Results.Bytes(TinyJpeg, "image/jpeg"));

        app.MapGet("/cgi-bin/configManager.cgi", (string action, string name) =>
            string.Equals(name, "ChannelTitle", StringComparison.Ordinal)
                ? Results.Text(string.Concat(Enumerable.Range(1, channels).Select(i => $"table.ChannelTitle[{i - 1}].Name={Name(i)}\n")))
                : Results.NotFound());
        app.MapGet("/cgi-bin/magicBox.cgi", (string action) => action switch
        {
            "getSystemInfo" => Results.Text("deviceType=FAKE-NVR4104\nserialNumber=FAKE0002\n"),
            "getSoftwareVersion" => Results.Text("version=0.0.0\n"),
            "getProductDefinition" => Results.Text($"table.MaxRemoteInputChannels={channels}\n"),
            _ => Results.NotFound(),
        });

        // ?fixture=<tên file trong fixtures/hikvision>&loop=true
        app.MapGet("/ISAPI/Event/notification/alertStream", (HttpContext ctx, string? fixture, bool? loop) =>
            Replay(ctx, Path.Combine(fixtures, "hikvision", fixture ?? "synthetic-alertstream.txt"),
                "multipart/mixed; boundary=boundary", loop ?? true));

        app.MapGet("/cgi-bin/eventManager.cgi", (HttpContext ctx, string? fixture, bool? loop) =>
            Replay(ctx, Path.Combine(fixtures, "dahua", fixture ?? app.Configuration["dahua_fixture"] ?? "synthetic-attach.txt"),
                "multipart/x-mixed-replace; boundary=myboundary", loop ?? true));

        MapOnvif(app, channels);
        return app;
    }

    /// <summary>
    /// Camera ONVIF giả (hãng khác, TUY-109): GetDeviceInformation, GetProfiles, GetSnapshotUri, CreatePullPointSubscription,
    /// PullMessages (mỗi lượt chờ 1 s rồi trả Motion bật/tắt xen kẽ trên kênh 1), Renew, Unsubscribe. Không kiểm WS-Security.
    /// </summary>
    private static void MapOnvif(WebApplication app, int channels)
    {
        var motion = false;
        const string Env = "<s:Envelope xmlns:s=\"http://www.w3.org/2003/05/soap-envelope\" xmlns:tds=\"http://www.onvif.org/ver10/device/wsdl\" xmlns:trt=\"http://www.onvif.org/ver10/media/wsdl\" xmlns:tev=\"http://www.onvif.org/ver10/events/wsdl\" xmlns:wsnt=\"http://docs.oasis-open.org/wsn/b-2\" xmlns:wsa=\"http://www.w3.org/2005/08/addressing\" xmlns:tt=\"http://www.onvif.org/ver10/schema\"><s:Body>{0}</s:Body></s:Envelope>";
        static IResult Soap(string body) => Results.Content(string.Format(System.Globalization.CultureInfo.InvariantCulture, Env, body), "application/soap+xml");

        async Task<string> Op(HttpRequest req)
        {
            using var sr = new StreamReader(req.Body);
            var xml = await sr.ReadToEndAsync().ConfigureAwait(false);
            var i = xml.IndexOf("Body>", StringComparison.Ordinal);
            var j = xml.IndexOf('<', i);
            var k = xml.IndexOfAny([' ', '>', '/'], j + 1);
            var name = xml[(j + 1)..k];
            return name[(name.IndexOf(':', StringComparison.Ordinal) + 1)..];
        }

        app.MapPost("/onvif/device_service", async (HttpRequest req) => await Op(req).ConfigureAwait(false) switch
        {
            "GetDeviceInformation" => Soap("<tds:GetDeviceInformationResponse><tds:Manufacturer>FakeVendor</tds:Manufacturer><tds:Model>FAKE-IPC-ONVIF</tds:Model><tds:FirmwareVersion>V1.0</tds:FirmwareVersion><tds:SerialNumber>FAKE0003</tds:SerialNumber><tds:HardwareId>1</tds:HardwareId></tds:GetDeviceInformationResponse>"),
            _ => Results.BadRequest(),
        });

        app.MapPost("/onvif/media_service", async (HttpRequest req) => await Op(req).ConfigureAwait(false) switch
        {
            "GetProfiles" => Soap("<trt:GetProfilesResponse>" + string.Concat(Enumerable.Range(1, channels).Select(i =>
                $"<trt:Profiles token=\"Profile_{i}\"><tt:Name>Cam{i}</tt:Name><tt:VideoSourceConfiguration token=\"VideoSourceToken_{i}\"><tt:SourceToken>VideoSource_{i}</tt:SourceToken></tt:VideoSourceConfiguration><tt:VideoEncoderConfiguration><tt:Resolution><tt:Width>640</tt:Width><tt:Height>360</tt:Height></tt:Resolution></tt:VideoEncoderConfiguration></trt:Profiles>")) + "</trt:GetProfilesResponse>"),
            "GetSnapshotUri" => Soap($"<trt:GetSnapshotUriResponse><trt:MediaUri><tt:Uri>http://{req.Host}/cgi-bin/snapshot.cgi</tt:Uri></trt:MediaUri></trt:GetSnapshotUriResponse>"),
            "GetStreamUri" => Soap($"<trt:GetStreamUriResponse><trt:MediaUri><tt:Uri>rtsp://{req.Host.Host}:554/onvif1</tt:Uri></trt:MediaUri></trt:GetStreamUriResponse>"),
            _ => Results.BadRequest(),
        });

        app.MapPost("/onvif/events_service", async (HttpRequest req) => await Op(req).ConfigureAwait(false) switch
        {
            "CreatePullPointSubscription" => Soap($"<tev:CreatePullPointSubscriptionResponse><tev:SubscriptionReference><wsa:Address>http://{req.Host}/onvif/subscription/1</wsa:Address></tev:SubscriptionReference><wsnt:CurrentTime>{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}</wsnt:CurrentTime><wsnt:TerminationTime>{DateTime.UtcNow.AddMinutes(1):yyyy-MM-ddTHH:mm:ssZ}</wsnt:TerminationTime></tev:CreatePullPointSubscriptionResponse>"),
            _ => Results.BadRequest(),
        });

        app.MapPost("/onvif/subscription/{id}", async (HttpRequest req) =>
        {
            switch (await Op(req).ConfigureAwait(false))
            {
                case "PullMessages":
                    await Task.Delay(1000, req.HttpContext.RequestAborted).ConfigureAwait(false);
                    motion = !motion;
                    return Soap("<tev:PullMessagesResponse><tev:CurrentTime>" + DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture) + "</tev:CurrentTime>" +
                        "<wsnt:NotificationMessage><wsnt:Topic>tns1:RuleEngine/CellMotionDetector/Motion</wsnt:Topic><wsnt:Message><tt:Message UtcTime=\"" +
                        DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture) + "\" PropertyOperation=\"Changed\"><tt:Source><tt:SimpleItem Name=\"VideoSourceConfigurationToken\" Value=\"VideoSourceToken_1\"/></tt:Source><tt:Data><tt:SimpleItem Name=\"IsMotion\" Value=\"" +
                        (motion ? "true" : "false") + "\"/></tt:Data></tt:Message></wsnt:Message></wsnt:NotificationMessage></tev:PullMessagesResponse>");
                case "Renew":
                    return Soap("<wsnt:RenewResponse><wsnt:TerminationTime>" + DateTime.UtcNow.AddMinutes(1).ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture) + "</wsnt:TerminationTime></wsnt:RenewResponse>");
                case "Unsubscribe":
                    return Soap("<wsnt:UnsubscribeResponse/>");
                default:
                    return Results.BadRequest();
            }
        });
    }

    // Phát fixture theo từng phần, cách nhau 1 s, để client thấy luồng dài hạn giống thiết bị thật.
    private static async Task Replay(HttpContext ctx, string path, string contentType, bool loop)
    {
        if (!File.Exists(path))
        {
            ctx.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var boundary = contentType[(contentType.IndexOf("boundary=", StringComparison.Ordinal) + "boundary=".Length)..];
        var content = await File.ReadAllTextAsync(path, Encoding.Latin1, ctx.RequestAborted).ConfigureAwait(false);
        // Tách ở "--boundary\r\n" để không cắt nhầm chuỗi giống dấu phân cách bên trong thân có Content-Length.
        var parts = content.Split("--" + boundary + "\r\n", StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !p.StartsWith("--", StringComparison.Ordinal) && p.Trim().Length > 0)
            .ToArray();

        ctx.Response.ContentType = contentType;
        var ct = ctx.RequestAborted;
        try
        {
            do
            {
                foreach (var part in parts)
                {
                    await ctx.Response.Body.WriteAsync(Encoding.Latin1.GetBytes("--" + boundary + "\r\n" + part), ct).ConfigureAwait(false);
                    await ctx.Response.Body.FlushAsync(ct).ConfigureAwait(false);
                    await Task.Delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
                }
            }
            while (loop);
        }
        catch (OperationCanceledException)
        {
            // client ngắt kết nối
        }
    }
}
