CREATE FUNCTION public_reviewer_name(anonymous_review boolean, given_name text, family_name text)
RETURNS text LANGUAGE sql IMMUTABLE
RETURN CASE WHEN anonymous_review THEN 'Anonymous'
            ELSE concat_ws(' ', given_name, nullif(left(trim(family_name), 1), '') || '.') END;

-- Keep historical shop reviews anonymous and their report IDs separate from product review IDs.
CREATE VIEW public_seller_feedback AS
SELECT id, seller_id, rating, comment, created_at, NULL::integer AS product_id, 'Anonymous'::text AS reviewer
FROM public_reviews
UNION ALL
SELECT r.id, p.seller_id, r.rating, r.comment, r.created_at AT TIME ZONE 'Asia/Manila',
       p.id, public_reviewer_name(r.is_anonymous, u.first_name, u.last_name)
FROM product_reviews r JOIN public_products p ON p.id = r.product_id JOIN users u ON u.id = r.user_id;

GRANT SELECT ON public_seller_feedback TO tiangge_app;

CREATE OR REPLACE VIEW seller_rating_summary AS
SELECT s.id AS seller_id, round(avg(f.rating), 1) AS average_rating, count(f.id) AS review_count
FROM seller_profiles s LEFT JOIN public_seller_feedback f ON f.seller_id = s.id
GROUP BY s.id;
