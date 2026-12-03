-- TUY-123: nhân viên đang trong ca. apg-vision chỉ so người dắt xe với ảnh ngoại hình của nhân viên đang trong ca.
ALTER TABLE staff ADD COLUMN on_shift INTEGER NOT NULL DEFAULT 0;
