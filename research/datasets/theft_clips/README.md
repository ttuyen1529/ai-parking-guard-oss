# Bộ clip trộm xe công khai (ca kiểm thử)

`catalog.csv` liệt kê clip camera trộm xe máy tìm được trên mạng, mỗi dòng ghi nguồn, nơi, tình huống,
ngày/đêm, góc camera, **luật R liên quan** và quyền tải. Clip **không bao giờ vào git**: những gì được phép tải
nằm ở `research/data/clips/` (gitignore).

## Quyền tải

| Loại | Xử lý |
|---|---|
| Clip trên báo điện tử, YouTube, Facebook (VN01–VN15) | **Chỉ giữ link.** Điều khoản các trang này không cho tải lại. Muốn dùng clip nào để replay thì xin phép tòa soạn hoặc chủ clip, hoặc dựng lại tình huống bằng camera của mình. |
| RoadCrime-CCTV (DS01) | CC BY 4.0, đã tải. Một số khung có logo kênh tin tức (nội dung bên thứ ba), nên chỉ dùng đánh giá nội bộ. |
| Motorcycle Crime Gangs (DS02) | CC BY 4.0. Chỉ tải 75 clip `normal-*` (tác giả tự quay từ camera giao thông). Bỏ `gang-*` vì gốc là YouTube. |
| UCF-Crime (DS03, DS04) | Chưa tải: trang gốc không ghi giấy phép rõ ràng, video gốc lấy từ YouTube/LiveLeak. |

Ghi công DS01: *RoadCrime-CCTV: AI-Enabled Roadside Crime Detection Dataset*, Mendeley Data, doi:10.17632/zck95d5zs7.1, CC BY 4.0.
DS02: *Motorcycle Crime Gangs in CCTV Video Footage*, Mendeley Data, doi:10.17632/d6x6hw8gyh.1, CC BY 4.0.

## Tải lại và chạy thử detector

```bash
cd research
# DS01 (~315 MB zip, giải nén xong xóa zip)
mkdir -p data/clips/roadcrime-cctv && cd data/clips/roadcrime-cctv
curl -L -o x.zip https://data.mendeley.com/public-files/datasets/zck95d5zs7/files/b4a47252-5386-4592-8791-15a0e01b49c5/file_downloaded
unzip -q x.zip -d extracted && rm x.zip && cd ../../..
# DS02: danh sách file lấy từ https://data.mendeley.com/public-api/datasets/d6x6hw8gyh, chỉ tải normal-*
.venv/bin/python -m datasets.clip_eval --fps 2     # data/clips/eval/: JSON từng clip + khung có vẽ bbox
```

## Kết quả lần đầu (21/11/2026, YOLOX-Tiny COCO INT8, chưa fine-tune)

- DS01: 38 vụ, 234 khung. Thấy người ở 200 khung, xe máy ở 39 khung (14/38 vụ). Đa số vụ là giật đồ/cướp
  trên đường, không có xe đỗ, nên số khung có xe máy thấp là đúng. Vụ có xe đỗ (vd Incident 6) bắt được xe
  ở gần, **sót xe ga đỗ khuất ở rìa ảnh**.
- DS02: 75 clip, 932 khung. Xe máy ở 426 khung, người ở 715. Camera giao thông cao và xa nên **xe máy nhỏ ở
  xa thường bị sót**. Đây đúng là chỗ cần fine-tune (TUY-102) và chỗ ROI cắt sát bãi xe sẽ đỡ.

Chưa chấm luật R: R1/R6/R8 cần tracker, ô đỗ và hình học (Apg.Vision, MVP-1). Cột `luat_lien_quan` để dựng
bộ replay sau này. Clip báo chí hầu như không thấy cửa quán và không biết ai là chủ xe, nên **R1 và R8 vẫn cần
clip dàn dựng** bằng camera của mình (chủ gửi xe, đi vào, người khác dắt ra; có và không có người ra cửa).

## Lấp chỗ trống

- Clip camera trong quán (thấy cửa) để thử R8: chưa tìm được clip công khai nào.
- Clip ban đêm bằng hồng ngoại trước cửa hàng: mới có VN11 (chỉ link).
- Lượt rời hợp lệ (chủ lấy xe) ở quán Việt Nam: chưa có, cần để đo báo giả.
