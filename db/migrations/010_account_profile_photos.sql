ALTER TABLE users
    ADD COLUMN profile_avatar_id uuid REFERENCES uploads(id) ON DELETE SET NULL,
    ADD COLUMN profile_cover_id uuid REFERENCES uploads(id) ON DELETE SET NULL;

CREATE INDEX idx_users_profile_avatar ON users(profile_avatar_id) WHERE profile_avatar_id IS NOT NULL;
CREATE INDEX idx_users_profile_cover ON users(profile_cover_id) WHERE profile_cover_id IS NOT NULL;
