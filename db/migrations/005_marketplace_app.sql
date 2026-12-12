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
