-- OB-9: vai trò camera do đâu mà có: guess (đoán từ tên kênh), default (không đoán được, để bãi xe), owner (người cài đã xác nhận).
ALTER TABLE camera ADD COLUMN role_source TEXT NOT NULL DEFAULT 'owner';
