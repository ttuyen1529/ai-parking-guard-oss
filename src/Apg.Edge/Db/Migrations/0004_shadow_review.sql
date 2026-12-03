-- TUY-126: shadow mode, lấy mẫu để đo bỏ sót và báo cáo chỉ số (docs/tech/08 mục 8.4).
ALTER TABLE departure ADD COLUMN lighting TEXT;                      -- day | ir | null (chưa biết)
ALTER TABLE review_sample ADD COLUMN weight REAL NOT NULL DEFAULT 1;  -- 1 / tỉ lệ lấy mẫu (silent 10% → 10)
ALTER TABLE review_sample ADD COLUMN day TEXT;                        -- ngày của quán (đổi ngày lúc 04:00), YYYY-MM-DD
ALTER TABLE review_sample ADD COLUMN created_at TEXT;
CREATE UNIQUE INDEX review_sample_departure ON review_sample(departure_id) WHERE departure_id IS NOT NULL;
CREATE UNIQUE INDEX review_sample_ticket ON review_sample(ticket_id) WHERE departure_id IS NULL AND ticket_id IS NOT NULL;
CREATE INDEX review_sample_day ON review_sample(day);

CREATE TABLE staged_window (                  -- giờ nhóm pilot dàn dựng kịch bản lấy xe (TUY-103)
  id TEXT PRIMARY KEY, camera_id TEXT,        -- null = mọi camera
  from_ts TEXT NOT NULL, to_ts TEXT NOT NULL,
  note TEXT, created_by TEXT, created_at TEXT NOT NULL
);

CREATE INDEX health_sample_metric_ts ON health_sample(metric, ts);
