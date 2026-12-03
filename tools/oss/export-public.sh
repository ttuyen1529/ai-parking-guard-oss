#!/usr/bin/env bash
# Tạo repo public mới từ một ref của repo private, với MỘT commit duy nhất (không mang lịch sử cũ).
#
#   tools/oss/export-public.sh [REF] [OUT_DIR]
#   ví dụ: tools/oss/export-public.sh origin/main ../ai-parking-guard-public
#
# Script chỉ làm việc trên máy, KHÔNG tạo repo GitHub và KHÔNG push. Sau khi kiểm tra xong:
#   cd OUT_DIR && git remote add origin git@github.com:<owner>/ai-parking-guard.git && git push -u origin main
#
# Biến môi trường:
#   PUBLIC_NAME, PUBLIC_EMAIL  tác giả của commit đầu (mặc định: tài khoản noreply GitHub của chủ repo)
#   DENYLIST                   file chứa các chuỗi không được xuất hiện (mỗi dòng một chuỗi, không commit file này)
set -euo pipefail

REF="${1:-origin/main}"
OUT="${2:-../ai-parking-guard-public}"
NAME="${PUBLIC_NAME:-ttuyen1529}"
EMAIL="${PUBLIC_EMAIL:-61819885+ttuyen1529@users.noreply.github.com}"
ROOT="$(git rev-parse --show-toplevel)"

if [ -e "$OUT" ]; then echo "Thư mục $OUT đã tồn tại, chọn chỗ khác." >&2; exit 1; fi

mkdir -p "$OUT"
git -C "$ROOT" archive --format=tar "$REF" | tar -x -C "$OUT"

# 1. Chặn file không nên public.
bad=$(cd "$OUT" && find . -type f \( -name '*.pt' -o -name '*.pth' -o -name '*.onnx' -o -name '*.bin' -o -name '*.xml.bin' \
  -o -name '*.mp4' -o -name '*.mkv' -o -name '*.avi' -o -name '*.dav' -o -name '*.h264' -o -name '*.pyc' \
  -o -name '.env' -o -name '*.pfx' -o -name '*.pem' -o -name '*.key' -o -name 'vision-config.json' \) | head -20)
if [ -n "$bad" ]; then echo "Có file không nên public:"; echo "$bad"; exit 2; fi

# 2. Chuỗi riêng tư (email công ty, tên máy, đường dẫn cá nhân...). Danh sách để ngoài git.
if [ -n "${DENYLIST:-}" ] && [ -f "$DENYLIST" ]; then
  if grep -rnIF -f "$DENYLIST" "$OUT"; then echo "Còn chuỗi trong DENYLIST, sửa ở repo private rồi chạy lại." >&2; exit 3; fi
fi

# 3. Quét secret nếu có gitleaks (https://github.com/gitleaks/gitleaks).
if command -v gitleaks >/dev/null; then
  gitleaks dir "$OUT" --redact --no-banner
else
  echo "CẢNH BÁO: chưa có gitleaks, bỏ qua bước quét secret. Nên cài và chạy lại trước khi push." >&2
fi

# 4. Một commit duy nhất, tác giả là địa chỉ noreply.
cd "$OUT"
git init -q -b main
git add -A
GIT_AUTHOR_NAME="$NAME" GIT_AUTHOR_EMAIL="$EMAIL" GIT_COMMITTER_NAME="$NAME" GIT_COMMITTER_EMAIL="$EMAIL" \
  git commit -q -s -m "AI Parking Guard: bản mã nguồn mở đầu tiên" -m "Xuất từ $(git -C "$ROOT" rev-parse --short "$REF") của repo private."
echo "Xong: $OUT ($(git ls-files | wc -l) file). Kiểm tra lại rồi mới push."
