-- OB-11: đo lần cài đầu tiên. Chỉ ghi bước, thời điểm và loại việc; không có ảnh hay dữ liệu cá nhân.
CREATE TABLE onboarding_event (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  at TEXT NOT NULL,
  step TEXT NOT NULL,      -- welcome | cameras | zones | finish
  kind TEXT NOT NULL,      -- enter | leave | help | role_confirmed | role_changed | start_shadow
  detail TEXT
);
