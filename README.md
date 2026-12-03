# AI Parking Guard

[English](README.en.md) · Tiếng Việt

**Biến camera sẵn có của quán nhỏ thành "người trông xe": khi người lạ dắt xe của khách, màn hình ở quầy reo chuông ngay.**
Chạy tại quán trên đầu ghi và PC cũ, không cần cloud, không nhận diện khuôn mặt.

<p align="center">
  <img src="docs/media/demo.gif" width="880" alt="Demo: khách đỗ xe ô A1 và vào quán, một người khác dắt xe ra, màn quầy reo chuông và cho xem dáng người gửi với người đang dắt">
  <br><sub>Nửa đầu là <b>cảnh mô phỏng</b> (hình vẽ, không phải camera thật). Nửa sau là <b>giao diện thật</b> chạy với dữ liệu mock.
  Bản video: <a href="docs/media/demo.mp4">demo.mp4</a>.</sub>
</p>

Ở Việt Nam, quán cơm, quán cà phê, tiệm tạp hóa thường để xe khách ngay trước cửa mà không đủ tiền thuê bảo vệ.
Quán thì đã có camera và đầu ghi, nhưng không ai ngồi xem. Dự án này cho camera đó một việc cụ thể:
nhớ ai đến bằng xe nào, và báo khi người khác dắt xe ấy đi.

> **Trạng thái: thử nghiệm (pre-alpha).** Chưa có quán nào chạy thật lâu dài. API, cấu hình và cơ sở dữ liệu còn đổi.
> Đừng dùng làm hệ thống an ninh duy nhất.

## Làm được gì

- **Ngoài giờ (MVP-0):** nhận sự kiện từ đầu ghi có sẵn (vượt vạch, xâm nhập vùng, chuyển động) theo lịch mở cửa,
  gộp sự kiện, rung chuông quầy, gửi cảnh báo tới điện thoại cùng Wi‑Fi.
- **Ban ngày (MVP-1, đang làm):** `apg-vision` đọc luồng RTSP, phát hiện xe máy và người (YOLOX), theo dõi (ByteTrack),
  nhận lại người (OSNet), gắn xe với người gửi, cảnh báo khi người lạ dắt xe ra.
- **Chạy hoàn toàn tại chỗ:** không cần cloud, không gửi video ra ngoài, không nhận diện khuôn mặt.
- **Shadow mode:** chạy song song không báo để đo báo giả và bỏ sót trước khi bật thật.

Chi tiết từng thành phần: [docs/STATUS.md](docs/STATUS.md). Thiết kế: [docs/tech/README.md](docs/tech/README.md).

## Kiến trúc ngắn

```
Đầu ghi / camera ──(ISAPI, CGI, ONVIF, RTSP)──▶ apg-edge (.NET 10, dịch vụ Windows, cổng 8640)
                                                 ├─ luật R0..R9 + quản lý cảnh báo, SQLite
                                                 ├─ apg-vision (FFmpeg + OpenVINO) cho camera bãi xe
                                                 ├─ web (Preact) cho chủ quán, nhân viên, thợ lắp
                                                 └─ apg-tray: chuông quầy trên Windows
research/  Python: huấn luyện, lượng tử INT8, xuất ONNX, đo đạc (không chạy ở quán)
```

## Chạy thử trong 5 phút, không cần camera

### Cách 1: xem giao diện với dữ liệu giả (1 phút, chỉ cần Node 22)

```bash
git clone https://github.com/ttuyen1529/ai-parking-guard-oss.git
cd ai-parking-guard-oss/web
npm ci
npm run dev
```

Mở <http://localhost:5173/counter?mock=1>, bấm **Bắt đầu trông xe**, rồi dùng thanh **Mô phỏng** ở góc phải dưới:
**Cảnh báo cứng** (người lạ dắt xe), **Ngoài giờ** (có người vào bãi khi quán đóng cửa), **Rút/cắm camera**, **Chạy thử** (shadow mode)…
Trang chủ quán ở `/owner?mock=1`, ghép điện thoại nhân viên ở `/pair?mock=1` với mã `123456`.

### Cách 2: chạy cả backend với đầu ghi giả (khoảng 5 phút, cần thêm .NET SDK 10)

```bash
dotnet build ApgGuard.slnx
dotnet test ApgGuard.slnx
dotnet run --project tools/FakeNvr -- --urls http://127.0.0.1:8650 &   # đầu ghi giả phát sự kiện mẫu
dotnet run --project src/Apg.Edge -- --dev
curl -s -X POST localhost:8640/api/v1/auth/bootstrap -H 'Content-Type: application/json' -d '{}'   # lấy token chủ quán
# rồi POST /api/v1/devices {"vendor":"hikvision","host":"127.0.0.1","http_port":8650,"username":"apg","password":"x"}
```

Web chạy với edge thật: `cd web && npm ci && npm run build`, rồi chạy apg-edge với `--Apg:WebRoot=../../web/dist`
(hoặc `npm run dev:edge` khi đang phát triển).

### Cách 3: camera thật

Thử với camera Ezviz: [docs/huong-dan-thu-ezviz.md](docs/huong-dan-thu-ezviz.md).
Mô hình AI không nằm trong git, xem [research/README.md](research/README.md) để tải và xuất.

GIF ở đầu trang được dựng lại bằng `tools/demo/` (xem [tools/demo/README.md](tools/demo/README.md)).

## Dùng có trách nhiệm và quyền riêng tư

Phần mềm này xử lý hình ảnh người thật. Người lắp đặt và chủ quán chịu trách nhiệm tuân thủ luật nơi mình ở, ở Việt Nam
gồm Nghị định 13/2023/NĐ-CP và Luật Bảo vệ dữ liệu cá nhân 2025.

- **Chỉ dùng để trông xe ở khu vực mình quản lý**, có biển báo camera rõ ràng cho khách và nhân viên.
- **Không dùng** để theo dõi người cụ thể, giám sát nhân viên ngoài mục đích trông xe, quay nơi riêng tư
  hay khu vực công cộng ngoài phạm vi quán, hoặc lập hồ sơ nhận dạng người.
- Hệ thống **không nhận diện khuôn mặt** và chỉ giữ đặc trưng ngoại hình tạm thời để ghép xe với người gửi
  trong lúc xe còn ở bãi.
- Ảnh chụp sự kiện được mã hóa (AES-GCM), có thời hạn lưu, có che vùng riêng tư và lệnh xóa dữ liệu (`/data/erase`).
- Cảnh báo chỉ là gợi ý cho nhân viên kiểm tra. **Không dùng kết quả của phần mềm làm căn cứ duy nhất để buộc tội ai.**
- Mô hình có thể sai, nhất là ban đêm, trời mưa, xe đỗ dày. Hãy chạy shadow mode và nghiệm thu trước khi tin vào cảnh báo.

Đóng góp tính năng đi ngược các nguyên tắc trên (ví dụ nhận diện khuôn mặt, gửi video lên dịch vụ bên thứ ba mặc định)
sẽ không được nhận.

## Đóng góp, bảo mật, giấy phép

- Đóng góp: [CONTRIBUTING.md](CONTRIBUTING.md). Báo lỗ hổng bảo mật: [SECURITY.md](SECURITY.md), đừng mở issue công khai.
- Mã nguồn theo giấy phép [Apache-2.0](LICENSE). Thành phần bên thứ ba và giấy phép của chúng: [NOTICE](NOTICE).
- Trọng số mô hình tải về có giấy phép riêng, có bộ chỉ được dùng cho nghiên cứu, xem [NOTICE](NOTICE) trước khi dùng thương mại.
