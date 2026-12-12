-- PUP Tiangge: 003_access_rules.sql 
-- Run AFTER 001_create_schema.sql and 002_seed.sql, as the database owner (postgres).
-- NFR-12: permits private | NFR-19: QR codes restricted | NFR-18: public profiles limited

-- =========================================================
-- 1. ROLES
-- =========================================================
-- tiangge_app    = the backend connects as this role.
--                  Set its password separately, never in this file:
--                  ALTER ROLE tiangge_app PASSWORD '<your dev password>';
-- tiangge_public = visitors who are not logged in. Can only read the public views below.
DO $$
BEGIN
    IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'tiangge_app') THEN
        CREATE ROLE tiangge_app LOGIN;
    END IF;
    IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'tiangge_public') THEN
        CREATE ROLE tiangge_public NOLOGIN;
    END IF;
END;
$$;

-- =========================================================
-- 2. START FROM ZERO ACCESS
-- =========================================================
REVOKE ALL ON ALL TABLES    IN SCHEMA public FROM PUBLIC;
REVOKE ALL ON ALL SEQUENCES IN SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO tiangge_app, tiangge_public;

-- =========================================================
-- 3. PUBLIC VIEWS (explicit columns only, NFR-18)
-- No email, password_hash, user_id, permit details or QR code.
-- Every view is limited to active sellers (public profile + unexpired verified permit).
-- =========================================================
CREATE VIEW public_seller_profiles AS
SELECT id, primary_category_id, business_name, description, contact_info,
       avatar_url, cover_url, created_at
FROM active_sellers;

CREATE VIEW public_social_links AS
SELECT l.id, l.seller_id, l.platform, l.url
FROM social_links l
JOIN active_sellers s ON s.id = l.seller_id;

CREATE VIEW public_products AS
SELECT p.id, p.seller_id, p.category_id, p.name, p.description, p.price,
       p.image_url, p.availability, p.created_at
FROM products p
JOIN active_sellers s ON s.id = p.seller_id
WHERE NOT p.is_hidden;

CREATE VIEW public_schedules AS
SELECT sc.id, sc.seller_id, sc.area_id, sc.sell_date, sc.start_time, sc.end_time,
       sc.status, sc.stall_label, sc.location_note, sc.announcement_text,
       sc.promo_image_url, sc.created_at, sc.updated_at
FROM schedules sc
JOIN active_sellers s ON s.id = sc.seller_id;

-- Visible reviews only, without the reviewer's identity (no buyer_id).
CREATE VIEW public_reviews AS
SELECT r.id, t.seller_id, r.rating, r.comment, r.created_at
FROM reviews r
JOIN confirmed_transactions t ON t.id = r.transaction_id
JOIN active_sellers s         ON s.id = t.seller_id
WHERE r.status = 'visible';

-- Admins manage accounts without ever seeing password_hash (3.3 permissions note).
CREATE VIEW admin_user_list AS
SELECT id, first_name, last_name, email, role, status, created_at
FROM users;

-- =========================================================
-- 4. GRANTS
-- =========================================================
-- Not-logged-in visitors: public views and reference data only.
-- permits, qr_codes, users, seller_applications are NOT granted.
GRANT SELECT ON public_seller_profiles, public_social_links, public_products,
                public_schedules, public_reviews, seller_rating_summary,
                categories, selling_areas
TO tiangge_public;

-- Backend: normal read/write, but admin_logs is append-only (FR-52, NFR-15).
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO tiangge_app;
REVOKE UPDATE, DELETE ON admin_logs FROM tiangge_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO tiangge_app;

-- =========================================================
-- 5. ROW-LEVEL SECURITY
-- The backend runs these two lines at the start of every request transaction:
--   SELECT set_config('app.user_id', '<logged-in user id>', true);
--   SELECT set_config('app.role',    '<buyer|seller|admin>', true);
-- =========================================================
CREATE FUNCTION app_user_id() RETURNS INT AS $$
    SELECT NULLIF(current_setting('app.user_id', true), '')::INT
$$ LANGUAGE sql STABLE;

CREATE FUNCTION app_is_admin() RETURNS BOOLEAN AS $$
    SELECT COALESCE(current_setting('app.role', true), '') = 'admin'
$$ LANGUAGE sql STABLE;

-- Applications: the applicant and admins only.
ALTER TABLE seller_applications ENABLE ROW LEVEL SECURITY;
CREATE POLICY applications_owner_or_admin ON seller_applications
    FOR ALL TO tiangge_app
    USING      (app_is_admin() OR user_id = app_user_id())
    WITH CHECK (app_is_admin() OR user_id = app_user_id());

-- Permits (NFR-12): the applicant who owns the application and admins only.
ALTER TABLE permits ENABLE ROW LEVEL SECURITY;
CREATE POLICY permits_owner_or_admin ON permits
    FOR ALL TO tiangge_app
    USING (app_is_admin() OR EXISTS (
        SELECT 1 FROM seller_applications a
        WHERE a.id = permits.application_id AND a.user_id = app_user_id()))
    WITH CHECK (app_is_admin() OR EXISTS (
        SELECT 1 FROM seller_applications a
        WHERE a.id = permits.application_id AND a.user_id = app_user_id()));

-- QR codes (NFR-19): any logged-in user can view (buyers need it to pay),
-- but only the owner seller and admins can upload, replace or remove.
ALTER TABLE qr_codes ENABLE ROW LEVEL SECURITY;
CREATE POLICY qr_view_logged_in ON qr_codes
    FOR SELECT TO tiangge_app
    USING (app_user_id() IS NOT NULL);
CREATE POLICY qr_manage_owner_or_admin ON qr_codes
    FOR ALL TO tiangge_app
    USING (app_is_admin() OR EXISTS (
        SELECT 1 FROM seller_profiles sp
        WHERE sp.id = qr_codes.seller_id AND sp.user_id = app_user_id()))
    WITH CHECK (app_is_admin() OR EXISTS (
        SELECT 1 FROM seller_profiles sp
        WHERE sp.id = qr_codes.seller_id AND sp.user_id = app_user_id()));

-- =========================================================
-- 6. TESTS (run each block on its own (new tab on Query Tool), then ROLLBACK)
-- =========================================================
-- A) Buyer (Marvin) cannot see permits, but can see QR codes:
--   BEGIN;
--   SELECT set_config('app.user_id', (SELECT id::text FROM users WHERE email = 'marvin.bautista@pup-tiangge.test'), true);
--   SELECT set_config('app.role', 'buyer', true);
--   SET LOCAL ROLE tiangge_app;
--   SELECT COUNT(*) FROM permits;       -- 0
--   SELECT COUNT(*) FROM qr_codes;      -- 2
--   ROLLBACK;
--
-- B) Seller (Ria) sees only her own permits:
--   BEGIN;
--   SELECT set_config('app.user_id', (SELECT id::text FROM users WHERE email = 'ria.gomez@pup-tiangge.test'), true);
--   SELECT set_config('app.role', 'seller', true);
--   SET LOCAL ROLE tiangge_app;
--   SELECT COUNT(*) FROM permits;       -- 2 (current permit and renewal)
--   ROLLBACK;
--
-- C) Admin sees all permits:
--   BEGIN;
--   SELECT set_config('app.user_id', (SELECT id::text FROM users WHERE email = 'admin@pup-tiangge.test'), true);
--   SELECT set_config('app.role', 'admin', true);
--   SET LOCAL ROLE tiangge_app;
--   SELECT COUNT(*) FROM permits;       -- 9
--   ROLLBACK;
--
-- D) Not-logged-in visitor: public views work, private tables are denied:
--   BEGIN;
--   SET LOCAL ROLE tiangge_public;
--   SELECT business_name FROM public_seller_profiles;   -- 3 rows
--   SELECT * FROM permits;                              -- ERROR: permission denied
--   ROLLBACK;
