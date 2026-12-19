-- Production skips the demo seed. Keep previous dates as historical records.
INSERT INTO selling_areas (name) VALUES ('Lagoon')
ON CONFLICT (name) DO UPDATE SET is_active = TRUE;

UPDATE schedules sc SET area_id = a.id
FROM selling_areas a
WHERE a.name = 'Lagoon' AND sc.area_id IS DISTINCT FROM a.id
  AND sc.sell_date >= (CURRENT_TIMESTAMP AT TIME ZONE 'Asia/Manila')::date
  AND sc.status NOT IN ('finished', 'cancelled');
