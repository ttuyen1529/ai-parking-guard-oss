-- 0002: nghiệm thu lắp đặt (TUY-125, docs/tech/06 mục 6.5 "Nghiệm thu"), bản MVP-0: chỉ đo sự kiện đầu ghi.
CREATE TABLE commissioning_run (
  id TEXT PRIMARY KEY, started_at TEXT NOT NULL, started_by TEXT NOT NULL,
  finished_at TEXT, mode TEXT, notes TEXT
);
CREATE TABLE commissioning_walk (
  id TEXT PRIMARY KEY, run_id TEXT NOT NULL REFERENCES commissioning_run(id),
  kind TEXT NOT NULL,                 -- exit (dắt xe/đi qua lối ra) | unplug (rút dây camera 15 s)
  camera_id TEXT NOT NULL, exit_zone_id TEXT,
  lighting TEXT NOT NULL,             -- day | ir
  started_at TEXT NOT NULL, stopped_at TEXT,
  passed INTEGER,                     -- null khi đang chạy
  nvr_event_seen INTEGER, smart_event INTEGER, latency_ms INTEGER,
  events TEXT                         -- JSON tóm tắt sự kiện thấy được
);
CREATE INDEX commissioning_walk_run ON commissioning_walk(run_id);
