CREATE FUNCTION normalize_account_email(value text) RETURNS text
LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE
RETURN lower(regexp_replace(value, '^[[:space:]]+|[[:space:]]+$', '', 'g'));

-- Check under a lock that also keeps writes from racing the backfill and index creation.
LOCK TABLE users IN SHARE ROW EXCLUSIVE MODE;
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM users GROUP BY normalize_account_email(email) HAVING count(*) > 1) THEN
        RAISE EXCEPTION 'Resolve duplicate normalized account emails before applying this migration.';
    END IF;
END $$;

ALTER TABLE users
    ADD COLUMN normalized_email text GENERATED ALWAYS AS (normalize_account_email(email)) STORED,
    ADD COLUMN registration_key uuid;
CREATE UNIQUE INDEX users_normalized_email_key ON users(normalized_email);
ALTER TABLE users DROP CONSTRAINT users_email_key;

CREATE INDEX idx_products_seller_created ON products(seller_id, created_at DESC, id DESC);
CREATE INDEX idx_products_category_created ON products(category_id, created_at DESC, id DESC);
CREATE INDEX idx_products_created_id ON products(created_at DESC, id DESC);
