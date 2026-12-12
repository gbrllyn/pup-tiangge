-- PUP Tiangge: 004_indexes.sql 
-- Run AFTER 001, 002 and 003. These add to the indexes already in 001.

-- Keyword search ("siomai") uses ILIKE '%text%', which a normal index cannot speed up.
-- pg_trgm lets a GIN index handle it (FR-28, NFR-02).
CREATE EXTENSION IF NOT EXISTS pg_trgm;

CREATE INDEX idx_products_name_trgm ON products USING gin (name gin_trgm_ops);
CREATE INDEX idx_sellers_name_trgm  ON seller_profiles USING gin (business_name gin_trgm_ops);

-- Schedule filter by selling area and date (FR-26).
CREATE INDEX idx_schedules_area_date ON schedules (area_id, sell_date);

-- Price range filter, "Under P100" (FR-29).
CREATE INDEX idx_products_price ON products (price);

-- Notify a seller's followers (FR-45) and list a seller's followers.
CREATE INDEX idx_follows_seller ON follows (seller_id);

-- Ratings and review eligibility look up transactions by seller (FR-38, FR-40).
CREATE INDEX idx_transactions_seller ON confirmed_transactions (seller_id);

-- "Expiring permits" and active_sellers check permit expiry (FR-12).
CREATE INDEX idx_permits_valid_until ON permits (valid_until);