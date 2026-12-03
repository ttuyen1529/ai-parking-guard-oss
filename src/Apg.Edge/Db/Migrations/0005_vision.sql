-- TUY-115: apg-vision chạy dưới apg-edge. URL luồng phụ (sub stream) cho AI; không chứa mật khẩu,
-- apg-edge chèn tài khoản của đầu ghi khi khởi động apg-vision (truyền qua biến môi trường, không lên dòng lệnh).
ALTER TABLE camera ADD COLUMN stream_url TEXT;
