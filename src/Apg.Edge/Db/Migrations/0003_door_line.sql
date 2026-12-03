-- 0003: vạch cửa đếm người ra (R8, docs/tech/03 mục 3.7).
-- Với vạch ánh xạ tới quy tắc vượt vạch trên đầu ghi: chiều nào của đầu ghi là "ra" (a_to_b | b_to_a | both).
ALTER TABLE zone ADD COLUMN nvr_out_direction TEXT;
CREATE INDEX door_exit_ts ON door_exit(camera_id, ts);
CREATE INDEX ticket_camera ON ticket(camera_id, state);
