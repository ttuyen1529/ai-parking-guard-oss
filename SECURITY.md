# Chính sách bảo mật / Security policy

AI Parking Guard chạy trong mạng nội bộ của cửa hàng, giữ mật khẩu đầu ghi và ảnh có người thật, nên lỗ hổng có thể
ảnh hưởng tới cả camera của quán. Xin báo riêng, đừng mở issue công khai.

AI Parking Guard runs on shop LANs and stores recorder credentials and images of real people, so a vulnerability can
expose the shop's cameras. Please report privately, not in a public issue.

## Cách báo / How to report

- Dùng **GitHub Security Advisories**: tab *Security* → *Report a vulnerability* của repo này.
  Use **GitHub private vulnerability reporting** (Security tab → Report a vulnerability).
- Ghi phiên bản hoặc commit, cách tái hiện, ảnh hưởng. Đừng gửi kèm video hay ảnh có người thật.
  Include the version or commit, reproduction steps and impact. Do not attach footage of real people.

Chúng tôi sẽ phản hồi trong vòng 7 ngày và báo kế hoạch sửa. Đây là dự án cá nhân, không có chương trình thưởng.
We aim to acknowledge reports within 7 days. This is a volunteer project with no bug bounty.

## Phiên bản được hỗ trợ / Supported versions

Chỉ nhánh `main` mới nhất. Only the latest `main` is supported while the project is pre-alpha.

## Phạm vi đặc biệt quan tâm / Areas of particular interest

- Lộ mật khẩu đầu ghi/camera (lưu bằng DPAPI trên Windows) hoặc URL RTSP có mật khẩu trong log.
- Bỏ qua xác thực API cổng 8640, ghép thiết bị bằng QR, WebSocket `/api/v1/stream`.
- Đọc ảnh sự kiện mà không có URL ký hợp lệ, hoặc vượt thời hạn lưu.
- Parser XML/multipart từ đầu ghi (XXE, tràn bộ nhớ), quét mạng WS-Discovery.
- Bộ cài MSI, dịch vụ Windows và quyền tường lửa.

Leaked recorder/camera credentials, API or pairing auth bypass, snapshot access without a valid signed URL, parser
issues (XXE, memory exhaustion) in recorder event streams, and installer/service privilege issues.

## Gợi ý cho người lắp đặt / Hardening notes for installers

- Tạo tài khoản riêng chỉ có quyền xem/sự kiện trên đầu ghi cho apg-edge, không dùng tài khoản admin.
- Không mở cổng 8640 hay RTSP ra Internet. Chỉ cho phép trong mạng Private.
- Cập nhật firmware đầu ghi và camera.
