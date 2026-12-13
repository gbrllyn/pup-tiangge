ALTER TABLE users
    ADD COLUMN failed_logins integer NOT NULL DEFAULT 0,
    ADD COLUMN lockout_until timestamptz;

CREATE TABLE follower_notification_jobs (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    seller_id integer NOT NULL REFERENCES seller_profiles(id) ON DELETE CASCADE,
    type text NOT NULL,
    message text NOT NULL,
    schedule boolean NOT NULL,
    last_user_id integer NOT NULL DEFAULT 0
);
GRANT SELECT, INSERT, UPDATE, DELETE ON follower_notification_jobs TO tiangge_app;
GRANT USAGE, SELECT ON SEQUENCE follower_notification_jobs_id_seq TO tiangge_app;
CREATE INDEX idx_follows_seller_user ON follows(seller_id,user_id);
