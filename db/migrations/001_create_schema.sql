-- PUP Tiangge: 001_create_schema.sql

-- =========================================================
-- 1. ENUMS
-- =========================================================
CREATE TYPE user_role           AS ENUM ('buyer', 'seller', 'admin');
-- deleted = anonymized account (see section 6, ACCOUNT DELETION)
CREATE TYPE user_status         AS ENUM ('active', 'suspended', 'deleted');
-- needs_correction = admin used "Request corrections"; the seller edits and resubmits (back to pending)
CREATE TYPE verification_status AS ENUM ('draft', 'pending', 'verified', 'rejected', 'needs_correction');
CREATE TYPE application_type    AS ENUM ('new', 'renewal');
CREATE TYPE availability_status AS ENUM ('available', 'unavailable', 'out_of_stock');
-- scheduled = future schedule not yet started (UI badge "Scheduled")
-- temporarily_unavailable = UI "Paused"; finished = UI "Finished selling"
CREATE TYPE schedule_status     AS ENUM ('scheduled', 'available', 'temporarily_unavailable', 'finished', 'cancelled');
CREATE TYPE report_status       AS ENUM ('open', 'resolved', 'dismissed');
CREATE TYPE report_reason       AS ENUM ('misleading_spam', 'inappropriate', 'scam', 'wrong_info', 'refused_confirmation', 'other');
CREATE TYPE review_status       AS ENUM ('visible', 'hidden');

-- =========================================================
-- 2. TABLES (parents first, children after)
-- =========================================================

CREATE TABLE users (
    id                        SERIAL PRIMARY KEY,
    first_name                VARCHAR(50)  NOT NULL,
    last_name                 VARCHAR(50)  NOT NULL,
    email                     VARCHAR(100) NOT NULL UNIQUE,
    password_hash             TEXT         NOT NULL,
    role                      user_role    NOT NULL DEFAULT 'buyer',
    status                    user_status  NOT NULL DEFAULT 'active',
    notify_schedule_reminders BOOLEAN      NOT NULL DEFAULT TRUE,
    notify_followed_listings  BOOLEAN      NOT NULL DEFAULT TRUE,
    accepted_terms_at         TIMESTAMP,
    created_at                TIMESTAMP    NOT NULL DEFAULT NOW()
);

CREATE TABLE categories (
    id          SERIAL PRIMARY KEY,
    name        VARCHAR(100) NOT NULL UNIQUE,
    short_name  VARCHAR(30),                                 -- chip label, e.g. "Food"
    icon        VARCHAR(30),                                 -- icon key used by the app
    description TEXT
);

CREATE TABLE selling_areas (
    id          SERIAL PRIMARY KEY,
    name        VARCHAR(100) NOT NULL UNIQUE,
    description TEXT,
    is_active   BOOLEAN NOT NULL DEFAULT TRUE
);

CREATE TABLE seller_applications (
    id           SERIAL PRIMARY KEY,
    user_id      INT NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
    reviewed_by  INT REFERENCES users(id) ON DELETE RESTRICT,
    type         application_type    NOT NULL DEFAULT 'new',
    status       verification_status NOT NULL DEFAULT 'pending',
    admin_note   TEXT,                                           -- rejection reason or requested corrections
    submitted_at TIMESTAMP NOT NULL DEFAULT NOW(),
    reviewed_at  TIMESTAMP
);

CREATE TABLE permits (
    id             SERIAL PRIMARY KEY,
    application_id INT  NOT NULL REFERENCES seller_applications(id) ON DELETE CASCADE,
    permit_number  VARCHAR(50),
    file_url       TEXT NOT NULL,
    valid_from     DATE,
    valid_until    DATE NOT NULL,
    uploaded_at    TIMESTAMP NOT NULL DEFAULT NOW(),
    CHECK (valid_until > valid_from)
);

-- Created at application step 1 with is_public = FALSE; set TRUE when the application is verified.
CREATE TABLE seller_profiles (
    id                  SERIAL PRIMARY KEY,
    user_id             INT NOT NULL UNIQUE REFERENCES users(id) ON DELETE RESTRICT,
    primary_category_id INT REFERENCES categories(id) ON DELETE RESTRICT,
    business_name       VARCHAR(100) NOT NULL,
    description         TEXT,
    contact_info        VARCHAR(100),
    avatar_url          TEXT,
    cover_url           TEXT,
    is_public           BOOLEAN NOT NULL DEFAULT FALSE,
    created_at          TIMESTAMP NOT NULL DEFAULT NOW()
);

CREATE TABLE social_links (
    id        SERIAL PRIMARY KEY,
    seller_id INT NOT NULL REFERENCES seller_profiles(id) ON DELETE CASCADE,
    platform  VARCHAR(30) NOT NULL,
    url       TEXT NOT NULL
);

CREATE TABLE qr_codes (
    id          SERIAL PRIMARY KEY,
    seller_id   INT  NOT NULL UNIQUE REFERENCES seller_profiles(id) ON DELETE CASCADE,  -- one QR per seller; a new upload replaces it
    image_url   TEXT NOT NULL,
    uploaded_at TIMESTAMP NOT NULL DEFAULT NOW()
);

CREATE TABLE products (
    id           SERIAL PRIMARY KEY,
    seller_id    INT NOT NULL REFERENCES seller_profiles(id) ON DELETE CASCADE,
    category_id  INT NOT NULL REFERENCES categories(id) ON DELETE RESTRICT,
    name         VARCHAR(100) NOT NULL,
    description  TEXT,
    price        NUMERIC(10,2) NOT NULL CHECK (price >= 0),
    image_url    TEXT,
    availability availability_status NOT NULL DEFAULT 'available',
    is_hidden    BOOLEAN NOT NULL DEFAULT FALSE,             -- admin listing moderation
    created_at   TIMESTAMP NOT NULL DEFAULT NOW()            -- "Latest products"
);

CREATE TABLE schedules (
    id                SERIAL PRIMARY KEY,
    seller_id         INT  NOT NULL REFERENCES seller_profiles(id) ON DELETE CASCADE,
    area_id           INT  NOT NULL REFERENCES selling_areas(id) ON DELETE RESTRICT,
    sell_date         DATE NOT NULL,
    start_time        TIME NOT NULL,
    end_time          TIME NOT NULL,
    status            schedule_status NOT NULL DEFAULT 'scheduled',
    stall_label       VARCHAR(50),                           -- e.g. "Stall 4", "Table 2"
    location_note     VARCHAR(100),                          -- e.g. "Near the PUP Lagoon sign"
    announcement_text TEXT,
    promo_image_url   TEXT,
    created_at        TIMESTAMP NOT NULL DEFAULT NOW(),      -- "Published Nov 22"
    updated_at        TIMESTAMP NOT NULL DEFAULT NOW(),      -- "Updated 9:15 AM"
    CHECK (end_time > start_time)
);

-- "Products available (optional)" on Add schedule
CREATE TABLE schedule_products (
    schedule_id INT NOT NULL REFERENCES schedules(id) ON DELETE CASCADE,
    product_id  INT NOT NULL REFERENCES products(id)  ON DELETE CASCADE,
    PRIMARY KEY (schedule_id, product_id)
);

CREATE TABLE confirmed_transactions (
    id           SERIAL PRIMARY KEY,
    seller_id    INT NOT NULL REFERENCES seller_profiles(id) ON DELETE RESTRICT,
    buyer_id     INT NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
    confirmed_at TIMESTAMP NOT NULL DEFAULT NOW()
);

CREATE TABLE reviews (
    id             SERIAL PRIMARY KEY,
    transaction_id INT NOT NULL UNIQUE REFERENCES confirmed_transactions(id) ON DELETE RESTRICT,
    rating         INT NOT NULL CHECK (rating BETWEEN 1 AND 5),
    comment        TEXT,
    status         review_status NOT NULL DEFAULT 'visible',
    created_at     TIMESTAMP NOT NULL DEFAULT NOW()
);

CREATE TABLE reports (
    id              SERIAL PRIMARY KEY,
    reporter_id     INT NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
    seller_id       INT NOT NULL REFERENCES seller_profiles(id) ON DELETE RESTRICT,
    product_id      INT REFERENCES products(id) ON DELETE SET NULL,
    review_id       INT REFERENCES reviews(id) ON DELETE RESTRICT,
    reason_category report_reason NOT NULL DEFAULT 'other',
    reason          TEXT NOT NULL,
    status          report_status NOT NULL DEFAULT 'open',
    reviewed_by     INT REFERENCES users(id) ON DELETE RESTRICT,
    action_taken    TEXT,
    created_at      TIMESTAMP NOT NULL DEFAULT NOW()
);

CREATE TABLE follows (
    id          SERIAL PRIMARY KEY,
    user_id     INT NOT NULL REFERENCES users(id) ON DELETE CASCADE,
    seller_id   INT NOT NULL REFERENCES seller_profiles(id) ON DELETE CASCADE,
    followed_at TIMESTAMP NOT NULL DEFAULT NOW(),
    UNIQUE (user_id, seller_id)
);

CREATE TABLE notifications (
    id         SERIAL PRIMARY KEY,
    user_id    INT NOT NULL REFERENCES users(id) ON DELETE CASCADE,
    type       VARCHAR(50) NOT NULL,
    message    TEXT NOT NULL,
    is_read    BOOLEAN NOT NULL DEFAULT FALSE,
    created_at TIMESTAMP NOT NULL DEFAULT NOW()
);

CREATE TABLE admin_logs (
    id          SERIAL PRIMARY KEY,
    admin_id    INT NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
    action      VARCHAR(100) NOT NULL,
    target_type VARCHAR(50),
    target_id   INT,
    created_at  TIMESTAMP NOT NULL DEFAULT NOW()
);

-- =========================================================
-- 3. INDEXES (common filters: today's schedules, listings, queues)
-- =========================================================
CREATE INDEX idx_schedules_date_status   ON schedules (sell_date, status);
CREATE INDEX idx_schedules_seller        ON schedules (seller_id);
CREATE INDEX idx_products_seller         ON products (seller_id);
CREATE INDEX idx_products_category       ON products (category_id);
CREATE INDEX idx_products_created        ON products (created_at DESC);
CREATE INDEX idx_applications_status     ON seller_applications (status, submitted_at);
CREATE INDEX idx_permits_application     ON permits (application_id, valid_until);
CREATE INDEX idx_reports_status          ON reports (status);
CREATE INDEX idx_notifications_user      ON notifications (user_id, is_read);

-- A user may have only ONE open application at a time (draft, pending or needs_correction).
-- A verified seller can still have a pending renewal, because 'verified' is not counted here.
CREATE UNIQUE INDEX uq_one_open_application_per_user
    ON seller_applications (user_id)
    WHERE status IN ('draft', 'pending', 'needs_correction');

-- =========================================================
-- 4. TRIGGERS
-- =========================================================

-- FR-41: Nobody can review their own seller account.
-- A review needs a confirmed transaction, so we block a seller from confirming a purchase for themselves.
CREATE FUNCTION block_self_transaction() RETURNS trigger AS $$
BEGIN
    IF NEW.buyer_id = (SELECT user_id FROM seller_profiles WHERE id = NEW.seller_id) THEN
        RAISE EXCEPTION 'A seller cannot confirm a transaction with their own account';
    END IF;
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

CREATE TRIGGER trg_no_self_transaction
BEFORE INSERT OR UPDATE OF buyer_id, seller_id ON confirmed_transactions
FOR EACH ROW EXECUTE FUNCTION block_self_transaction();

-- FR-27: keep "Updated 9:15 AM" accurate on every schedule change.
CREATE FUNCTION set_updated_at() RETURNS trigger AS $$
BEGIN
    NEW.updated_at = NOW();
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

CREATE TRIGGER trg_schedules_updated
BEFORE UPDATE ON schedules
FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- =========================================================
-- 5. VIEWS
-- =========================================================

-- FR-11 / FR-12: sellers shown to buyers. A seller is active when the profile is public, the account is
-- not suspended or deleted, and at least one verified application has a permit that has not expired.
-- An approved renewal adds a new verified application with a later permit, so the seller reappears.
-- Use this view (not seller_profiles) for every buyer-facing seller, product and schedule list.
CREATE VIEW active_sellers AS
SELECT sp.*
FROM seller_profiles sp
JOIN users u ON u.id = sp.user_id AND u.status = 'active'
WHERE sp.is_public
  AND EXISTS (
      SELECT 1
      FROM seller_applications a
      JOIN permits p ON p.application_id = a.id
      WHERE a.user_id = sp.user_id
        AND a.status = 'verified'
        AND p.valid_until >= CURRENT_DATE
  );

-- FR-38: average rating and review count per seller, from visible reviews only.
-- Sellers with no reviews get average_rating = NULL and review_count = 0.
CREATE VIEW seller_rating_summary AS
SELECT sp.id                       AS seller_id,
       ROUND(AVG(r.rating), 1)     AS average_rating,
       COUNT(r.id)                 AS review_count
FROM seller_profiles sp
LEFT JOIN confirmed_transactions t ON t.seller_id = sp.id
LEFT JOIN reviews r                ON r.transaction_id = t.id AND r.status = 'visible'
GROUP BY sp.id;

-- =========================================================
-- 6. ACCOUNT DELETION (Data Privacy Act, NFR-17): anonymize, do not DELETE
-- =========================================================
-- Most foreign keys to users use ON DELETE RESTRICT, so a user row cannot be deleted once it has
-- applications, transactions, reports or log entries. Instead, the backend anonymizes the account
-- in one database transaction. Reviews, reports and admin logs stay intact but no longer identify the person.
--
--   BEGIN;
--   UPDATE users
--      SET first_name = 'Deleted', last_name = 'User',
--          email = 'deleted-' || id || '@deleted.invalid',
--          password_hash = 'x',               -- cannot match any bcrypt hash, so login is impossible
--          status = 'deleted',
--          notify_schedule_reminders = FALSE, notify_followed_listings = FALSE
--    WHERE id = :user_id;
--   UPDATE seller_profiles SET is_public = FALSE, avatar_url = NULL, cover_url = NULL,
--          contact_info = NULL, description = NULL WHERE user_id = :user_id;
--   DELETE FROM social_links WHERE seller_id IN (SELECT id FROM seller_profiles WHERE user_id = :user_id);
--   DELETE FROM qr_codes     WHERE seller_id IN (SELECT id FROM seller_profiles WHERE user_id = :user_id);
--   DELETE FROM follows WHERE user_id = :user_id;
--   DELETE FROM notifications WHERE user_id = :user_id;
--   COMMIT;
--   -- Also delete the user's uploaded files (permits, QR, images) from storage, and block login when status = 'deleted'.