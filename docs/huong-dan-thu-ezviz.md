# Thử camera Ezviz ở nhà (22/11/2026)

Mục tiêu: biết camera Ezviz cho ta lấy được gì trong LAN, và nếu được thì ghi một fixture thật đầu tiên.
Theo [02 mục 2.5](tech/02-tich-hop-nvr-rtsp.md), Ezviz là hãng dùng cloud nên **có thể** không có luồng sự kiện cục bộ;
nếu chỉ có RTSP thì camera này hợp cho MVP-1 (tự phát hiện chuyển động), còn R0 phải chờ đầu ghi thật.
Những điều dưới đây về Ezviz là kinh nghiệm chung, chưa kiểm trên model của nhà mình.

## Chuẩn bị

1. Cắm camera vào cùng mạng với home server (dây LAN hoặc Wi-Fi cấu hình qua app Ezviz).
2. Lấy **mã xác minh (verification code)**: 6 chữ in hoa trên tem dưới đáy camera. Đây là mật khẩu RTSP/ISAPI, tài khoản là `admin`.
3. Tìm IP camera: trong app Ezviz (Cài đặt → Thông tin thiết bị/Mạng) hoặc trang quản trị router.
4. Nếu app có mục **"LAN Live View" / RTSP / ONVIF** thì bật lên (đời firmware mới hay tắt sẵn).

## Chạy trên home server

```bash
cd ~/projects/ai-parking-guard && source env.sh
dotnet build tools/Capture
CAP=tools/Capture/bin/Debug/net10.0/apg-capture

$CAP discover                                 # có ONVIF thì hiện IP
export APG_PASS=ABCDEF                        # mã xác minh, không gõ vào tham số lệnh
$CAP probe --host 192.168.1.50                # dò cổng, ISAPI, ONVIF, RTSP; ghi probe-<ip>-<giờ>.json
```

Nếu `probe` thấy `GET /ISAPI/Event/notification/...` hoặc `/ISAPI/System/deviceInfo` trả 200:

```bash
$CAP watch  --host 192.168.1.50 --vendor hikvision      # vẫy tay trước camera, xem sự kiện in ra
$CAP record --host 192.168.1.50 --vendor hikvision --minutes 10
```

Gửi lại cho Claude file `probe-*.json` và (nếu có) file `record`. Claude sẽ xóa MAC/serial rồi đưa vào `tests/fixtures/`.

## Đọc kết quả

| Thấy gì | Nghĩa là |
|---|---|
| Cổng 554 mở, RTSP `/H.264` hoặc `/Streaming/Channels/102` mở được | Dùng được cho MVP-1 (video + AI); ghi lại codec, độ phân giải, fps |
| ISAPI `deviceInfo` 200, `alertStream` có dữ liệu khi vẫy tay | Có sự kiện cục bộ, R0 chạy được với camera này |
| ONVIF trả profile | Có thể lấy RTSP qua ONVIF; sự kiện ONVIF (PullPoint) làm ở TUY-109 |
| Chỉ cổng 8000 hoặc không có gì | Camera chỉ đi cloud; quán dùng loại này là `unsupported` cho tới khi có đầu ghi |
