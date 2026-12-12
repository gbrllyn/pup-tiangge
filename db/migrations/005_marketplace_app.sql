-- Transactional application uploads and deduplicated daily reminders.
CREATE TABLE uploads (
    id UUID PRIMARY KEY,
    user_id INT NOT NULL REFERENCES users(id),
    kind TEXT NOT NULL CHECK (kind IN ('permit', 'qr', 'image')),
    content_type TEXT NOT NULL,
    content BYTEA NOT NULL
);
CREATE TABLE schedule_reminders_sent (
    schedule_id INT NOT NULL REFERENCES schedules(id) ON DELETE CASCADE,
    user_id INT NOT NULL REFERENCES users(id),
    sell_date DATE NOT NULL,
    PRIMARY KEY (schedule_id, user_id, sell_date)
);
CREATE INDEX idx_uploads_user ON uploads(user_id);
GRANT SELECT, INSERT, UPDATE, DELETE ON uploads, schedule_reminders_sent TO tiangge_app;

CREATE OR REPLACE VIEW active_sellers AS
SELECT sp.*
FROM seller_profiles sp
JOIN users u ON u.id = sp.user_id AND u.status = 'active' AND u.role = 'seller'
WHERE sp.is_public
  AND EXISTS (
      SELECT 1
      FROM seller_applications a
      JOIN permits p ON p.application_id = a.id
      WHERE a.user_id = sp.user_id
        AND a.status = 'verified'
        AND (p.valid_from IS NULL OR p.valid_from <= CURRENT_DATE)
        AND p.valid_until >= CURRENT_DATE
  );
