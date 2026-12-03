# apg-vision (MVP-1)

Chuỗi xử lý từ khung hình tới cảnh báo cho một camera bãi xe (docs/tech/03):

```
nguồn (file video / ảnh / rtsp://) ─ffmpeg bgr24─▶ letterbox 416 ─▶ YOLOX-Tiny (IR, API C OpenVINO)
  ─▶ ByteTrack (xe, người tách riêng) ─▶ footprint qua homography (mét), lọc bề ngang xe 0,5–2,3 m
  ─▶ ParkingPipeline (ô → vé → lượt rời → đếm cửa → điểm R1/R6/R8/R5) ─▶ DepartureAlertBridge ─▶ AlertManager
           ▲ OSNet x0.25: embedding chủ xe trong 15 s sau khi mở vé, so với người dắt xe (TakerHint)
```

Nguồn đọc bằng tiến trình `ffmpeg`, nên **đổi từ clip sang camera Ezviz chỉ là đổi `--source`** sang URL RTSP
(tự thêm `-rtsp_transport tcp`; với nguồn live, thời điểm lấy theo đồng hồ thật).

## Cần có

- .NET 10 (`source env.sh`), `ffmpeg` + `ffprobe` (PATH, Homebrew, hoặc `APG_FFMPEG=<thư mục>`).
- OpenVINO 2026.x bản có API C: `brew install openvino` (macOS), gói `openvino` của Intel (Linux/Windows).
  Tìm `openvino_c` theo `APG_OPENVINO_LIB`, tên chuẩn của hệ, rồi `/opt/homebrew/lib`. Chỉ gọi hàm không variadic
  (`ov_core_compile_model_props`), vì .NET không gọi hàm variadic đúng ABI trên macOS arm64.
- Mô hình ở `models/` (gitignore), sinh bằng `research/` (README ở đó): `export.yolox`, `export.osnet`, `quantize.ptq`.
  Runtime kiểm SHA-256 `model.xml`/`model.bin` theo `meta.json` trước khi nạp.

## Lệnh

```bash
source env.sh
dotnet run --project src/Apg.Vision -- info                       # phiên bản OpenVINO, thiết bị, ffmpeg
dotnet run --project src/Apg.Vision -- verify-reference           # đối chiếu với research/reference (4 bước)
dotnet run --project src/Apg.Vision -- verify-reference --reference research/data/reference-mac   # INT8 sinh trên Mac
dotnet run --project src/Apg.Vision -- run --source research/data/clips/synth/nguoi-la.mp4 \
    --layout src/Apg.Vision/samples/synth-layout.json --fps 6 --out /tmp/apg-run
dotnet run --project src/Apg.Vision -- run --source "rtsp://user:pass@ip:554/..." --layout cam1.json   # camera thật
dotnet run --project src/Apg.Vision -- bench --source <clip> --frames 100 [--threads 2]
dotnet run -c Release --project src/Apg.Vision -- autoconfig [--cameras 1] [--load-threads 6] [--out vision-config.json]
```

## Chạy dưới apg-edge (`serve`, TUY-115)

`apg-vision serve --camera <id> --layout <json> [--config vision-config.json] [--models dir]`, nguồn ở biến `APG_SOURCE`.
Ghi `VisionOut` (hello, slot, ticket, door_exit, departure, stats mỗi 10 s, eof) ra stdout, đọc `VisionIn` (state, door_exit,
stop) từ stdin, log ra stderr; stdin đóng thì dừng. Không tự cảnh báo: apg-edge quyết định. ID vé/lượt rời là ULID toàn cục,
số phiếu tiếp tục theo `next_ticket_no` apg-edge gửi. Tự hạ ưu tiên `BelowNormal`.

apg-edge (`VisionSupervisor`) dựng layout từ vùng đã vẽ (toạ độ mét + homography) vào `<DataDir>/vision/<camera>.layout.json`,
đóng vé còn mở của lần chạy trước, rồi chạy tiến trình con; chết thì báo `vision.<camera>` Down và chạy lại sau 2 → 30 s.
Cấu hình `Apg:Vision`: `Command` (mặc định `apg-vision.exe` cạnh apg-edge), `PrefixArgs`, `ModelsDir`, `ConfigPath`. Chạy dev:

```bash
dotnet run --project src/Apg.Edge -- --dev --Apg:Vision:Command=dotnet   --Apg:Vision:PrefixArgs:0=src/Apg.Vision/bin/Release/net10.0/apg-vision.dll --Apg:Vision:ModelsDir=models
# rồi PATCH /cameras/{id} {"role":"parking","ai_enabled":true,"stream_url":"rtsp://ip:554/Streaming/Channels/102"} (không kèm mật khẩu)
```

Đã chạy đầu cuối trên PC Windows (23/11/2026): FakeNvr + apg-edge dev, hiệu chỉnh 4 điểm và vùng qua API như clip tổng hợp,
`stream_url` trỏ vào `nguoi-la.mp4`. apg-edge tự chạy apg-vision (NPU + iGPU), ra phiếu 001, lượt rời `critical` 0,9
(R1 không chắc, R8 không ai ra cửa, R5 trong giờ giám sát), cảnh báo `departure_suspicious` shadow, và mẫu shadow mode.

**Chế độ nhàn** (docs/tech/02 mục 2.7): `serve` giải mã mọi khung nhưng chỉ chạy detector khi có chuyển động (ảnh xám 160×90
trừ nền trượt, ≥ 0,4% điểm đổi), khi apg-edge gửi `wake` (sự kiện đầu ghi trên camera đó, hoặc có người ra cửa), và 3 s mỗi
60 s để làm mới trạng thái ô; giữ 45 s sau chuyển động cuối. Lúc nhàn chỉ chạy đồng hồ ô/vé, không đưa track rỗng vào pipeline.
Trên 2 clip tổng hợp (có chuyển động gần như liên tục) detector chạy 35% số khung, quyết định giống hệt khi tắt (`--no-idle`).
Khác thiết kế: chưa dùng `skip_frame = NONKEY` (chỉ khung I), vì đổi chế độ giải mã cần mở lại ffmpeg, mất khung lúc vừa có sự kiện.

**Clip lượt rời:** với `--clips <dir>`, một ffmpeg thứ hai chép nguyên gói tin (`-c copy`) thành đoạn MPEG-TS 2 s quay vòng
(12 đoạn ≈ 24 s). Mỗi lượt rời được cắt 10 s trước lúc bắt đầu ra tới 10 s sau lúc qua vạch, bằng nối đoạn rồi remux sang MP4
(không mã hóa lại), khoảng 13 s sau lượt rời; apg-vision gửi `clip` kèm đường dẫn, apg-edge mã hóa vào media (owner departure,
hết hạn theo `retention_hours`), gắn `departure.clip_media_id` rồi xóa file. Chỉ chạy khi nguồn theo giờ thật (RTSP, hoặc file với
`--realtime`). Clip có trong `GET /tickets/{id}` (`departure.clip`) và hàng đợi gán nhãn. Hiện cắt mọi lượt rời; chưa xóa clip của lượt silent không được lấy mẫu.

**Che riêng tư:** vùng `privacy_mask` của camera (apg-edge gửi trong layout, toạ độ ảnh 0..1) được tô đen trên mọi khung
ngay sau giải mã, trước chuyển động, AI và crop ReID. Clip của camera có vùng che không remux: giải mã, phủ ảnh RGBA đen
rồi mã hóa lại bằng bộ mã có trong bản FFmpeg LGPL (`h264_mf` → `h264_qsv` → `libopenh264` → `mpeg4`, nhớ bộ chạy được).
Trên PC Windows `h264_mf` chạy được. Ảnh chụp từ đầu ghi (apg-edge, MVP-0) chưa tô vùng che.

**Giới hạn CPU:** `serve` tự vào một Job Object Windows có trần cứng `--cpu-limit` % tổng CPU (apg-edge: `Apg:Vision:CpuLimitPercent`,
mặc định 50, 0 = tắt), không cần admin. ffmpeg con vào cùng job và chết theo khi apg-vision chết (`KILL_ON_JOB_CLOSE`).
Đo trên clip tổng hợp, CPU INT8, không nhàn: trần 10% còn ~13 khung/giây (đủ cho 6 fps) nhưng p95 mỗi khung lên ~470 ms vì Windows
chia trần theo chu kỳ; không giới hạn thì ~35 khung/giây, p95 ~33 ms. Trần càng thấp thì độ trễ cảnh báo càng giật.

**Giải mã phần cứng:** `--hwaccel d3d11va|auto|none` (apg-edge: `Apg:Vision:HwAccel`), mặc định `none`. Đo trên Core Ultra 5
với H.264 960×540: d3d11va chạy được (`pix_fmt d3d11`) nhưng không giảm CPU (4,4–11 s CPU so với 4,4–4,7 s, chậm hơn về thời
gian thật) vì phải chép khung về RAM. Cần đo lại với sub stream H.265 thật trên PC yếu trước khi bật mặc định.

## Gán chủ xe (TUY-120)

`Apg.Core/Parking/OwnerAssociator` (hàm thuần, docs/tech/03 mục 3.5): ứng viên là người có footprint trong 1,5 m quanh xe trong
[t_stop − 3 s, t_stop + 15 s] (t_stop = lúc xe bắt đầu đứng yên). Điểm cặp = 0,35 gần + 0,25 tách khỏi xe sớm + 0,2 thời gian
**đứng yên** cạnh xe + 0,2 sinh ra cạnh xe (người bước xuống). Người đi ngang qua mà không dừng (< 0,6 s) không phải ứng viên;
người đứng sẵn ở đó trước khi xe tới bị trừ nửa điểm. Hết cửa sổ thì giải Hungarian cho mọi vé đến hạn, cặp dưới 0,35 là
"không gán"; chủ thứ hai (xe chở 2) phải đạt 0,6 và sinh ra cạnh chính xe đó. Một người chỉ là chủ của một vé.

`VisionPipeline` giữ tối đa 5 crop đạt chất lượng của mỗi người đứng trong 2 m quanh xe, kể cả trước lúc mở vé (cao ≥ 64 px,
không chạm mép, không bị người khác che > 30%, phương sai Laplacian ≥ 20). Chỉ khi vé có chủ mới tính embedding OSNet từ crop
của chủ (RAM, xóa khi phiếu đóng). Vé không gán được, hoặc có chủ mà không có crop tốt, được đặt `owner_status = unknown`
(R1 `owner_unknown`).

Đo trên kịch bản tổng hợp có nhãn (`OwnerAssociatorTests.SyntheticScenarios_AssignmentRates`, 400 kịch bản, 572 vé: 1–2 xe dừng
sát nhau, 1–2 người bước xuống, người qua đường, người đứng chờ, 10% chủ đi khuất, nhiễu 0,15 m, mất 15% khung): **gán đúng
92,7%, gán nhầm người 4,0%** (đều là người của xe dừng sát bên), sót chủ 3,3%. Bản đầu (chưa có điều kiện "đứng yên") gán nhầm
người qua đường 53%. Đây chưa phải số "xong" của TUY-120: cần đo trên clip quán có nhãn, tách ngày và đêm.

## Tự chọn cấu hình lúc cài (`autoconfig`, TUY-117)

Thử mọi tổ hợp có trên máy: CPU INT8, CPU FP32, iGPU FP32 IR (mặc định chạy f16), iGPU INT8, NPU FP32 (NPU INT8 bỏ vì
lệch điểm tới 0,19). Với mỗi tổ hợp, đo cả khung (letterbox từ ảnh gốc + suy luận + NMS) và chỉ suy luận, rồi so detection
và embedding với mốc CPU FP32/f32 trên cùng ảnh (`--images`, mặc định `research/reference/images`). Có thể đo dưới tải giả
(`--load-threads N --load-duty 0.8`), mô phỏng phần mềm bán hàng chiếm CPU. Phải build Release: bản Debug chậm hơn 2–3 lần.

Luật chọn (`ConfigSelector`, có test): bỏ tổ hợp khớp detection < 0,9 (F1, cùng lớp, IoU ≥ 0,8, lệch điểm ≤ 0,05) hoặc
cosine ReID < 0,97. Mỗi camera tốn `fps × (p95 khung + 0,5 × ReID)` ms mỗi giây trên thiết bị của nó; ngân sách là 35% thời
gian với CPU (chia với giải mã và phần mềm bán hàng) và 70% với iGPU/NPU; p95 khung phải ≤ 120 ms. Thử 6 → 5 → 4 → 3 fps,
giữ ReID trước, rồi mới tắt ReID; không tổ hợp nào đủ thì `events_only` (chỉ dùng sự kiện đầu ghi). ReID ưu tiên thiết bị
khác detector để chia tải. Kết quả và mọi số đo ghi ra `vision-config.json`.

Đo trên Core Ultra 5 235U (23/11/2026, máy văn phòng đang chạy Zalo, trình duyệt): chọn NPU FP32 cho detector, iGPU FP32 cho
ReID, 6 fps, tối đa ~10 camera; dưới tải giả 10 luồng thì chuyển sang iGPU, tối đa 5 camera. iGPU INT8 khớp chỉ 0,86 và
OSNet INT8 cosine 0,95 trên crop từ ảnh gốc nên bị loại. Thời gian chỉ suy luận so với OpenVINO Python chạy xen kẽ: lượt 1 lệch ≤ 15% ở cả 5 tổ hợp; lượt 2 CPU lệch tới 23% và NPU gấp
2,7 lần vì máy bận. Tiêu chí ±20% của TUY-117 cần đo lại trên PC mẫu yên tĩnh (i3 gen 6, i5 gen 8).

Tùy chọn `run`: `--config vision-config.json` (cấu hình do `autoconfig` chọn), `--model int8|fp32` (mặc định int8), `--detector yolox-tiny-apg --detector-version 0.2.0` (mô hình đã fine-tune, research/train), `--precision f32|f16` (INFERENCE_PRECISION_HINT), `--threads`,
`--max-width 960` (thu nhỏ trước detector), `--start/--duration` (giây), `--no-reid`, `--cars`, `--no-size-filter`, `--verbose`.
Đầu ra trong `--out`: `events.jsonl` (ô, vé, lượt rời kèm đặc trưng và điểm, cảnh báo), `alert-*.jpg` (khung lúc cảnh báo),
`summary.json` (độ trễ p50/p95, số track) và `replay.jsonl`: **track thật đã chiếu ra mét, đúng định dạng tools/Replay**
(kèm dòng `hint` từ ReID), chạy lại được bằng `apg-replay` để chỉnh luật không cần video.

## Layout camera

Khối layout của tools/Replay (mét) cộng hiệu chỉnh 4 điểm mặt đất, xem [samples/synth-layout.json](samples/synth-layout.json):
`calibration.image_points` theo thứ tự gần-trái, gần-phải, xa-phải, xa-trái (pixel nếu có `image_size`, không thì 0..1),
`width_m` (cạnh 1→2), `depth_m` (cạnh 2→3); hoặc `homography` 9 số (ảnh chuẩn hóa → mặt đất). Gốc toạ độ mặt đất là điểm 1.

## Đối chiếu với research (23/11/2026, MacBook Apple Silicon)

| Bước | FP32 (tham chiếu trong git) | INT8 (tham chiếu sinh trên Mac) |
|---|---|---|
| Letterbox | khớp, lệch ≤ 3 mức xám ở ~0,1% điểm (JPEG giải mã bằng FFmpeg khác libjpeg của cv2) | như FP32 |
| YOLOX thô | điểm lớp/obj lệch ≤ 0,008, bbox (hàng score > 0,1) ≤ 0,7 px | điểm ≤ 0,24, bbox ≤ 6,7 px: **vượt dung sai ở 3/4 ảnh** |
| Detection sau NMS | 35/35 khớp, lệch điểm ≤ 0,002 | 33/34 khớp, 1 detection sát ngưỡng 0,3 vào/ra |
| OSNet | cosine ≥ 0,99999 | cosine ≥ 0,994 |

- Binding C# cho **đúng cùng số** với OpenVINO Python trên cùng máy; phần lệch còn lại là CPU plugin ARM của OpenVINO
  so với ORT. CPU ARM mặc định tính f16, nên `verify-reference` ép `INFERENCE_PRECISION_HINT=f32`.
- INT8 do NNCF sinh trên ARM ra SHA-256 khác bản home server (x86), nên tham chiếu INT8 trong git không dùng được trên Mac:
  sinh riêng bằng `python -m reference.make_reference --out data/reference-mac`.
- Dung sai thô so điểm obj/lớp và bbox của hàng score > 0,1 (`suggested_tolerance.yolox_*_raw_prob` / `_raw_box_px`),
  **mọi nền**: đo lại trên PC Intel x86 (Core Ultra 5, 23/11/2026) ra đúng cùng độ lệch như ARM, tức là lệch do OpenVINO CPU
  so với ORT chứ không riêng ARM. Kết quả x86 ở [research/bench/FINDINGS.md](../../research/bench/FINDINGS.md).

## Độ trễ trên Mac (chỉ để so tương đối, **không đại diện PC ở quán**)

Apple Silicon 12 luồng, OpenVINO CPU (ARM), clip DS02 704×576: YOLOX FP32 p50 18 ms, INT8 p50 15 ms (letterbox + infer + NMS);
giới hạn 2 luồng: FP32 22 ms, INT8 27 ms (INT8 trên ARM không nhanh hơn như trên x86). Cả chuỗi trên clip tổng hợp 960×540
ở 6 fps: p50 14 ms/khung. Con số cho máy quán phải đo trên i3/i5 Intel (TUY-117).

## Clip tổng hợp

`research/datasets/synth_clip.py` dựng 2 clip 4 phút từ crop ảnh tham chiếu COCO (không phải dữ liệu thật): xe đỗ ở ô A1,
chủ vào quán; phút thứ 4 có người dắt xe ra. `nguoi-la`: người lạ từ lòng đường, không ai ra từ quán → điểm 0,60, **cảnh báo
Notice** (R1 nghi vấn +0,20 vì OSNet cho độ giống 0,59, R8 không ai ra cửa +0,40). `chu-lay`: chủ ra từ cửa quán → im lặng
(R1 khớp −0,40, R8 có người ra −0,20). Hai clip này là test tích hợp `SynthClip_VideoToAlert`.

## Chưa làm

- Gán chủ: chưa có cửa sổ [t−3 s] trước lúc mở vé, Hungarian khi nhiều xe dừng cùng lúc, chấm chất lượng crop (mục 3.5).
- `ridden_within_s` (người ngồi lên xe), lọc chiều cao người, vùng loại trừ/ROI, phát hiện chuyển động để giảm fps lúc tĩnh.
- Bộ cài: chưa thử cài thật (cần máy có admin); chưa chạy 24 giờ trên i5 gen 8 để đo rò bộ nhớ và CPU.
- Backend ORT (FP32 fallback) sau `IInferenceBackend`; apg-edge chưa gọi `autoconfig` lúc cài (bộ cài cần chạy nó rồi truyền `run --config vision-config.json`).
