# Đầu ra tham chiếu cho runtime C# (TUY-116)

Sinh bằng `.venv/bin/python -m reference.make_reference` (thêm `--out <thư mục>` để ghi ra ngoài git, vd khi INT8 sinh trên máy khác).
C# kiểm bằng `dotnet run --project src/Apg.Vision -- verify-reference`. Chuẩn là **ONNX Runtime CPU EP** chạy đúng
`model.onnx` có SHA-256 ghi trong `manifest.json`. Nếu SHA-256 mô hình của bạn khác, sinh lại trước khi so.

## Kiểm theo thứ tự

1. **Letterbox**: ảnh `images/<id>.jpg` qua letterbox của C# phải ra đúng `out/<id>.letterbox.png`
   (BGR, 416×416; cho phép lệch ±1 do làm tròn resize). Tỉ lệ `r` ở `manifest.json → images[].letterbox`.
2. **Đầu ra thô YOLOX**: `out/<id>.yolox.<fp32|int8>.npz` có `rows` (chỉ số hàng) và `values` ([k,85]).
   So `output[0, rows]` của C# với `values`: điểm obj/lớp ≤ `suggested_tolerance.yolox_*_raw_prob`, bbox của hàng
   score > 0,1 ≤ `yolox_*_raw_box_px` (`_raw_abs` chỉ để tham khảo: OpenVINO lệch ORT ở bbox hàng điểm thấp).
3. **Detection sau NMS**: `out/<id>.dets.json`, khóa `fp32`/`int8` → `ort_cpu`. Mỗi detection C# phải
   có một detection cùng lớp, IoU ≥ 0,9, lệch điểm trong dung sai. Khóa `ort_openvino_cpu` cho thấy
   OpenVINO EP lệch bao nhiêu so với CPU EP trên cùng mô hình.
4. **OSNet**: `out/<id>.crop<k>.png` là đầu vào đã resize 128×256 (lưu PNG BGR như mọi ảnh OpenCV;
   đọc vào nhớ đổi sang RGB). Embedding chuẩn ở `out/<id>.osnet.npz` (`emb_fp32`, `emb_int8`, [k,512]).
   So bằng cosine (tích vô hướng) ≥ `osnet_cosine_same_precision`.

`manifest.json → measured` là độ lệch thật đo được giữa CPU EP và OpenVINO EP trên máy sinh.
File `.npz` đọc được trong C# bằng NumSharp hoặc tự giải nén zip rồi đọc `.npy` (header + float32 LE).

Ảnh: COCO val2017, CC BY 2.0, ghi công ở [CREDITS.md](CREDITS.md).

**Lưu ý:** với YOLOX INT8, khóa `ort_openvino_cpu` trong `dets.json` là kết quả **sai** do lỗi OpenVINO khi nạp
ONNX QDQ (xem [bench/FINDINGS.md](../bench/FINDINGS.md)); giữ lại để test hồi quy phát hiện được khi lỗi được sửa.
Mốc so sánh luôn là `ort_cpu`.
