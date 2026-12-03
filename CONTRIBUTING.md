# Đóng góp / Contributing

Cảm ơn bạn quan tâm. Issue và PR bằng tiếng Việt hoặc tiếng Anh đều được.
Thanks for your interest. Issues and pull requests in Vietnamese or English are both welcome.

## Trước khi bắt đầu / Before you start

- Việc lớn (tính năng mới, đổi API, đổi lược đồ dữ liệu): mở issue thảo luận trước.
  For large changes (new features, API or schema changes), open an issue first.
- Đọc phần "Dùng có trách nhiệm" trong [README](README.md). PR thêm nhận diện khuôn mặt, theo dõi cá nhân hoặc gửi
  video ra ngoài theo mặc định sẽ bị từ chối.
  Read the responsible-use section in the README. PRs adding face recognition, individual tracking, or default
  off-site video upload will be declined.

## Môi trường / Setup

- .NET SDK theo `global.json`, Node 22 cho `web/`, Python 3.12 + `uv` cho `research/` (không bắt buộc).
- `dotnet build ApgGuard.slnx && dotnet test ApgGuard.slnx`
- `cd web && npm ci && npm test && npm run build`
- Khi đổi API, sinh lại hợp đồng / when changing the API, regenerate the contract:
  `dotnet run --project src/Apg.Edge -- export-openapi` (CI kiểm `contracts/openapi.json` khớp code).

## Quy ước / Conventions

- Cấu trúc repo và quy ước code: [docs/tech/09-cau-truc-repo-mvp0.md](docs/tech/09-cau-truc-repo-mvp0.md).
- Mỗi PR một mục đích, có test cho logic mới. One purpose per PR, with tests for new logic.
- Dependency mới phải có giấy phép tương thích Apache-2.0 (MIT, BSD, Apache, LGPL qua liên kết động).
  Không thêm thư viện GPL/AGPL (ví dụ Ultralytics) vào phần chạy ở quán. CI chạy `tools/check_licenses.py`.
  New dependencies must be Apache-2.0 compatible; no GPL/AGPL libraries in the on-site runtime.
- **Không commit** mật khẩu, token, địa chỉ IP/serial thiết bị thật, ảnh hay video có người thật, trọng số mô hình.
  Fixture phải là dữ liệu tự dựng (`synthetic-*`) hoặc đã xin phép và làm mờ mặt, biển số.
  **Never commit** credentials, real device IPs/serials, footage of real people, or model weights.

## Developer Certificate of Origin

Mỗi commit cần dòng `Signed-off-by` (dùng `git commit -s`) để xác nhận bạn có quyền đóng góp mã đó theo
[DCO 1.1](https://developercertificate.org/). Nếu bạn viết mã trong giờ làm hoặc trên máy của công ty, hãy chắc rằng
hợp đồng lao động cho phép đóng góp.

Every commit needs a `Signed-off-by` line (`git commit -s`) certifying the [DCO 1.1](https://developercertificate.org/).
If you write code on your employer's time or equipment, make sure your employment terms allow the contribution.
