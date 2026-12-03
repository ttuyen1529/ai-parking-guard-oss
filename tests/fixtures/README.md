# Fixture luồng sự kiện đầu ghi

**Các file `synthetic-*` là dữ liệu tự dựng** theo tài liệu ISAPI/Dahua HTTP API công khai, không phải bản ghi từ thiết bị thật.
Chúng chỉ dùng để test parser và chạy FakeNvr; không được coi là chuẩn của firmware nào.

Fixture thật lấy ở pha khảo sát (TUY-100) bằng `tools/Capture` (chưa làm). Đặt tên theo
`<hãng>/<model>_<firmware>_<ngày>.txt`, ví dụ `hikvision/DS-7608NI-K2_V4.62.210_2026-12-01.txt`.
Xóa mật khẩu và địa chỉ MAC thật trước khi commit.

| File | Nội dung |
|---|---|
| `hikvision/synthetic-alertstream.txt` | videoloss inactive (heartbeat), 3 bản tin fielddetection active liên tiếp, linedetection có hướng, VMD, một phần ảnh JPEG, một phần JSON đời mới |
| `dahua/synthetic-attach.txt` | Heartbeat, CrossLineDetection Start/Stop (Motor), CrossRegionDetection Appear (Human), SmartMotionHuman, VideoMotion Stop, một mã không dùng (NTPAdjustTime) |
| `dahua/synthetic-attach-no-length.txt` | Như trên nhưng không có `Content-Length`, kết thúc bằng `--myboundary--` |
| `dahua/synthetic-attach-door.txt` | Vạch cửa (RuleID 4): một người ra (LeftToRight) rồi một người vào (RightToLeft), dùng test đếm người ra cửa R8 |
