-- PUP Tiangge: 002_seed.sql
-- Run AFTER 001_create_schema.sql
--
-- Dev-only passwords (change later):
--   admin   -> Admin@12345
--   sellers -> Seller@12345
--   buyers  -> Buyer@12345

CREATE EXTENSION IF NOT EXISTS pgcrypto;

-- =========================================================
-- 1. CATEGORIES
-- =========================================================
INSERT INTO categories (name, short_name, icon, description) VALUES
('Food & Beverages',        'Food',     'soup',       'Meals, snacks, drinks, and desserts'),
('Clothing & Apparel',      'Clothing', 'shirt',      'Shirts, jackets, uniforms, and other wearable clothing'),
('Jewelry & Accessories',   'Jewelry',  'gem',        'Bags, jewelry, keychains, and similar accessories'),
('School Supplies',         'School',   'pencil',     'Notebooks, pens, paper, and other study items'),
('Arts & Crafts',           'Crafts',   'palette',    'Crocheted, painted, or otherwise handmade items'),
('Beauty & Personal Care',  'Beauty',   'sparkles',   'Skincare, cosmetics, and hygiene products'),
('Electronics & Gadgets',   'Gadgets',  'smartphone', 'Gadgets, chargers, and phone accessories'),
('Preloved & Thrift',       'Thrift',   'recycle',    'Secondhand and thrifted goods'),
('Customized & Printing',   'Printing', 'printer',    'Made-to-order items, printing, and binding'),
('Other Goods and Services','Others',   'package',    'Items that do not fit the other categories');

-- =========================================================
-- 2. SELLING AREAS
-- =========================================================
INSERT INTO selling_areas (name, description, is_active) VALUES
('Lagoon',                    'Stalls 1-10',  TRUE),
('Main gate',                 'Tables 1-10',  TRUE),
('Dome area',                 'Tables',       TRUE),
('Oval',                      'Pop-up lane',  TRUE),
('Charlie del Rosario Bldg.', 'Deactivated - kept for history', FALSE);

-- =========================================================
-- 3. USERS
-- =========================================================
-- Admin
INSERT INTO users (first_name, last_name, email, password_hash, role, accepted_terms_at) VALUES
('OSAS', 'Admin', 'admin@pup-tiangge.test',
    crypt('Admin@12345', gen_salt('bf', 10)), 'admin', NOW());

-- Verified sellers
INSERT INTO users (first_name, last_name, email, password_hash, role, accepted_terms_at) VALUES
('Nilo',  'Santos', 'nilo.santos@pup-tiangge.test',
    crypt('Seller@12345', gen_salt('bf', 10)), 'seller', NOW()),
('Paolo', 'Cruz',   'paolo.cruz@pup-tiangge.test',
    crypt('Seller@12345', gen_salt('bf', 10)), 'seller', NOW()),
('Ria',   'Gomez',  'ria.gomez@pup-tiangge.test',
    crypt('Seller@12345', gen_salt('bf', 10)), 'seller', NOW());

-- Buyers (role defaults to 'buyer')
INSERT INTO users (first_name, last_name, email, password_hash, status, accepted_terms_at) VALUES
('Marvin', 'Bautista', 'marvin.bautista@pup-tiangge.test',
    crypt('Buyer@12345', gen_salt('bf', 10)), 'active',    NOW()),
('Lea',    'Garcia',   'lea.garcia@pup-tiangge.test',
    crypt('Buyer@12345', gen_salt('bf', 10)), 'active',    NOW()),
('Sofia',  'Lim',      'sofia.lim@pup-tiangge.test',
    crypt('Buyer@12345', gen_salt('bf', 10)), 'active',    NOW()),
('Gino',   'Ramos',    'gino.ramos@pup-tiangge.test',
    crypt('Buyer@12345', gen_salt('bf', 10)), 'suspended', NOW());

-- Applicants (still buyers until verified)
INSERT INTO users (first_name, last_name, email, password_hash, accepted_terms_at) VALUES
('Bea',   'Lim',      'bea.lim@pup-tiangge.test',      crypt('Buyer@12345', gen_salt('bf', 10)), NOW()),
('Carlo', 'Dy',       'carlo.dy@pup-tiangge.test',     crypt('Buyer@12345', gen_salt('bf', 10)), NOW()),
('Dina',  'Flores',   'dina.flores@pup-tiangge.test',  crypt('Buyer@12345', gen_salt('bf', 10)), NOW()),
('Ken',   'Ocampo',   'ken.ocampo@pup-tiangge.test',   crypt('Buyer@12345', gen_salt('bf', 10)), NOW()),
('Rico',  'Mendoza',  'rico.mendoza@pup-tiangge.test', crypt('Buyer@12345', gen_salt('bf', 10)), NOW()),
('Mina',  'Soriano',  'mina.soriano@pup-tiangge.test', crypt('Buyer@12345', gen_salt('bf', 10)), NOW());

-- =========================================================
-- 4. SELLER APPLICATIONS + PERMITS
--   verified x3 | renewal pending x1 (Ria) | new pending x2
--   needs_correction x2 | rejected x1
-- =========================================================
INSERT INTO seller_applications (user_id, reviewed_by, type, status, admin_note, submitted_at, reviewed_at)
SELECT u.id,
       adm.id,
       v.type::application_type,
       v.status::verification_status,
       NULLIF(v.note, ''),
       NOW() - v.ago::interval,
       CASE WHEN v.reviewed THEN NOW() - v.ago::interval + INTERVAL '1 day' END
FROM (VALUES
    ('nilo.santos@pup-tiangge.test',   'new',     'verified',         'Permit checked and approved.',                        '200 days', TRUE),
    ('paolo.cruz@pup-tiangge.test',    'new',     'verified',         'Permit checked and approved.',                        '190 days', TRUE),
    ('ria.gomez@pup-tiangge.test',     'new',     'verified',         'Permit checked and approved.',                        '360 days', TRUE),
    ('ria.gomez@pup-tiangge.test',     'renewal', 'pending',          '',                                                    '4 days',   FALSE),
    ('bea.lim@pup-tiangge.test',       'new',     'pending',          '',                                                    '3 days',   FALSE),
    ('carlo.dy@pup-tiangge.test',      'new',     'pending',          '',                                                    '2 days',   FALSE),
    ('dina.flores@pup-tiangge.test',   'new',     'needs_correction', 'Permit photo is blurry. Please upload a clear copy.', '6 days',   TRUE),
    ('ken.ocampo@pup-tiangge.test',    'new',     'needs_correction', 'Permit number does not match the document.',          '5 days',   TRUE),
    ('rico.mendoza@pup-tiangge.test',  'new',     'rejected',         'Permit expired. Please reapply with a valid permit.', '8 days',   TRUE),
    ('mina.soriano@pup-tiangge.test',  'new',     'draft',            '',                                                    '1 day',    FALSE)
) AS v(email, type, status, note, ago, reviewed)
JOIN users u ON u.email = v.email
LEFT JOIN users adm ON adm.email = 'admin@pup-tiangge.test' AND v.reviewed;

-- One permit per application. Ria's current permit expires in 6 days.
INSERT INTO permits (application_id, permit_number, file_url, valid_from, valid_until)
SELECT a.id,
       v.permit_no,
       'https://example.com/permits/permit_' || a.id || '.pdf',
       CURRENT_DATE + v.from_off,
       CURRENT_DATE + v.until_off
FROM (VALUES
    ('nilo.santos@pup-tiangge.test',  'verified',         'BPLO-2026-0042',  -200,  126),
    ('paolo.cruz@pup-tiangge.test',   'verified',         'BPLO-2026-0051',  -190,   20),
    ('ria.gomez@pup-tiangge.test',    'verified',         'BPLO-2025-0310',  -359,    6),  -- expiring soon
    ('ria.gomez@pup-tiangge.test',    'pending',          'BPLO-2026-0399',     7,  372),  -- renewal permit
    ('bea.lim@pup-tiangge.test',      'pending',          'BPLO-2026-0388',   -30,  335),
    ('carlo.dy@pup-tiangge.test',     'pending',          'BPLO-2026-0391',   -20,  345),
    ('dina.flores@pup-tiangge.test',  'needs_correction', 'BPLO-2026-0370',   -40,  325),
    ('ken.ocampo@pup-tiangge.test',   'needs_correction', 'BPLO-2026-0372',   -35,  330),
    ('rico.mendoza@pup-tiangge.test', 'rejected',         'BPLO-2025-0100',  -400,  -35)
) AS v(email, status, permit_no, from_off, until_off)
JOIN users u ON u.email = v.email
JOIN seller_applications a ON a.user_id = u.id AND a.status = v.status::verification_status;

-- =========================================================
-- 5. SELLER PROFILES
-- Public for verified sellers; applicants have private profiles (application step 1).
-- =========================================================
INSERT INTO seller_profiles (user_id, primary_category_id, business_name, description, contact_info, is_public, avatar_url, cover_url)
SELECT u.id,
       c.id,
       v.business,
       v.descr,
       v.contact,
       v.is_public,
       CASE WHEN v.is_public THEN 'https://example.com/avatars/' || u.id || '.png' END,
       CASE WHEN v.is_public THEN 'https://example.com/covers/'  || u.id || '.png' END
FROM (VALUES
    ('nilo.santos@pup-tiangge.test', 'Food & Beverages',                        'Kuya Nilo''s Siomai',
        'Steamed fresh every morning. Siomai, siopao and gulaman for your break-time fix.', 'facebook.com/kuyanilosiomai', TRUE),
    ('paolo.cruz@pup-tiangge.test',  'Customized & Printing', 					'Prints by Paolo',
        'Fast, affordable printing and document binding.', 'facebook.com/printsbypaolo', TRUE),
    ('ria.gomez@pup-tiangge.test',   'Preloved & Thrift',        				'Thrift by Ria',
        'Curated thrifted shirts, jackets and pants.', 'facebook.com/thriftbyria', TRUE),
    ('bea.lim@pup-tiangge.test',     'Food & Beverages',                        'Ate Bea''s Kitchen',
        'Home-cooked meals for hungry students.', 'facebook.com/atebeaskitchen', FALSE),
    ('carlo.dy@pup-tiangge.test',    'Arts & Crafts',       					'Crafts ni Carlo',
        'Handmade keychains, crochet, and stickers.', 'facebook.com/craftsnicarlo', FALSE),
    ('dina.flores@pup-tiangge.test', 'Beauty & Personal Care',                  'Dina''s Beauty Corner',
        'Affordable skincare and cosmetics.', 'facebook.com/dinasbeautycorner', FALSE),
    ('ken.ocampo@pup-tiangge.test',  'Electronics & Gadgets',                   'Ken''s Gadget Stop',
        'Chargers, cables and phone accessories.', 'facebook.com/kensgadgetstop', FALSE),
    ('mina.soriano@pup-tiangge.test', 'Food & Beverages',                       'Mina''s Bakeshop',
        'Fresh pandesal and ensaymada.', 'facebook.com/minasbakeshop', FALSE)
) AS v(email, category, business, descr, contact, is_public)
JOIN users u      ON u.email = v.email
JOIN categories c ON c.name = v.category;

-- Social links (Facebook powers "Message seller (Facebook)")
INSERT INTO social_links (seller_id, platform, url)
SELECT sp.id, v.platform, v.url
FROM (VALUES
    ('Kuya Nilo''s Siomai', 'facebook',  'https://facebook.com/kuyanilosiomai'),
    ('Kuya Nilo''s Siomai', 'instagram', 'https://instagram.com/kuyanilosiomai'),
    ('Prints by Paolo',     'facebook',  'https://facebook.com/printsbypaolo'),
    ('Thrift by Ria',       'facebook',  'https://facebook.com/thriftbyria'),
    ('Thrift by Ria',       'instagram', 'https://instagram.com/thriftbyria')
) AS v(business, platform, url)
JOIN seller_profiles sp ON sp.business_name = v.business;

-- Payment QR codes. Thrift by Ria has none, to test the empty state.
INSERT INTO qr_codes (seller_id, image_url)
SELECT sp.id, 'https://example.com/qr/' || sp.id || '.png'
FROM seller_profiles sp
WHERE sp.business_name IN ('Kuya Nilo''s Siomai', 'Prints by Paolo');

-- =========================================================
-- 6. PRODUCTS
-- =========================================================
INSERT INTO products (seller_id, category_id, name, description, price, availability, is_hidden, created_at)
SELECT sp.id, c.id, v.name, v.descr, v.price, v.availability::availability_status, v.hidden, NOW() - v.ago::interval
FROM (VALUES
    ('Kuya Nilo''s Siomai', 'Food & Beverages', 'Pork Siomai (4 pcs)',  'Freshly steamed every morning. Comes with chili-garlic sauce.', 35.00, 'available',    FALSE, '1 hour'),
    ('Kuya Nilo''s Siomai', 'Food & Beverages', 'Beef Siomai (4 pcs)',  'Juicy beef siomai with chili-garlic sauce.',                    45.00, 'available',    FALSE, '5 days'),
    ('Kuya Nilo''s Siomai', 'Food & Beverages', 'Japanese Siomai',      'Pork and shrimp siomai, 4 pcs.',                                40.00, 'available',    FALSE, '6 days'),
    ('Kuya Nilo''s Siomai', 'Food & Beverages', 'Siopao Asado',         'Fluffy steamed bun with asado filling.',                        30.00, 'available',    FALSE, '7 days'),
    ('Kuya Nilo''s Siomai', 'Food & Beverages', 'Gulaman',              'Cold sago at gulaman, 16 oz.',                                  15.00, 'out_of_stock', FALSE, '8 days'),
    ('Prints by Paolo', 'Customized & Printing', 'Short Bond Printing (per page)', 'Black and white printing.',        3.00, 'available',   FALSE, '20 days'),
    ('Prints by Paolo', 'Customized & Printing', 'Long Bond Printing (per page)',  'Black and white printing.',        4.00, 'available',   FALSE, '20 days'),
    ('Prints by Paolo', 'Customized & Printing', 'Colored Printing (per page)',    'Full color, short bond.',         10.00, 'unavailable', FALSE, '19 days'),
    ('Prints by Paolo', 'Customized & Printing', 'Document Binding',               'Spiral binding with clear cover.', 25.00, 'available',   FALSE, '18 days'),
    ('Thrift by Ria', 'Preloved & Thrift', 'Vintage Denim Jacket',  'Unisex, size M.',                    350.00, 'available',    FALSE, '2 hours'),
    ('Thrift by Ria', 'Preloved & Thrift', 'Oversized Graphic Tee', 'Thrifted, good condition.',           120.00, 'available',    FALSE, '10 days'),
    ('Thrift by Ria', 'Preloved & Thrift', 'Cargo Pants',           'Size 30. Listing hidden by admin.',   180.00, 'out_of_stock', TRUE,  '12 days')
) AS v(business, category, name, descr, price, availability, hidden, ago)
JOIN seller_profiles sp ON sp.business_name = v.business
JOIN categories c       ON c.name = v.category;

-- =========================================================
-- 7. SCHEDULES (today, upcoming and past; every schedule status is covered)
-- =========================================================
INSERT INTO schedules (seller_id, area_id, sell_date, start_time, end_time, status,
                       stall_label, location_note, announcement_text, created_at, updated_at)
SELECT sp.id, sa.id, CURRENT_DATE + v.day_off, v.start_time::time, v.end_time::time,
       v.status::schedule_status, v.stall, NULLIF(v.loc_note, ''), NULLIF(v.announce, ''),
       NOW() - v.created_ago::interval, NOW() - v.updated_ago::interval
FROM (VALUES
    ('Kuya Nilo''s Siomai', 'Lagoon',    0, '10:00', '14:00', 'available',               'Stall 4', 'Near the PUP Lagoon sign',        'Buy 2 take 1 on gulaman today!', '3 days', '1 hour'),
    ('Thrift by Ria',       'Lagoon',    0, '11:00', '16:00', 'temporarily_unavailable', 'Stall 7', 'Back at 1 PM',             '',                               '3 days', '45 minutes'),
    ('Prints by Paolo',     'Main gate', 0, '08:00', '17:00', 'available',               'Table 1', '',                         '',                               '5 days', '3 hours'),
    ('Kuya Nilo''s Siomai', 'Lagoon',    1, '10:00', '14:00', 'scheduled',               'Stall 4', '',                         '',                               '3 days', '3 days'),
    ('Kuya Nilo''s Siomai', 'Dome area', 2, '09:00', '12:00', 'scheduled',               'Table 2', 'Tiangge Week pop-up',      'Tiangge Week special!',          '3 days', '3 days'),
    ('Thrift by Ria',       'Lagoon',    3, '09:00', '13:00', 'cancelled',               'Stall 7', 'Cancelled due to weather', '',                               '4 days', '2 hours'),
    ('Prints by Paolo',     'Main gate', -1, '08:00', '17:00', 'finished',               'Table 1', '',                         '',                               '6 days', '1 day'),
    ('Kuya Nilo''s Siomai', 'Lagoon',    -1, '10:00', '14:00', 'finished',               'Stall 4', '',                         '',                               '6 days', '1 day')
) AS v(business, area, day_off, start_time, end_time, status, stall, loc_note, announce, created_ago, updated_ago)
JOIN seller_profiles sp ON sp.business_name = v.business
JOIN selling_areas sa   ON sa.name = v.area;

-- Products offered on each schedule
INSERT INTO schedule_products (schedule_id, product_id)
SELECT s.id, p.id
FROM schedules s
JOIN seller_profiles sp ON sp.id = s.seller_id
JOIN products p         ON p.seller_id = sp.id
WHERE (sp.business_name = 'Kuya Nilo''s Siomai' AND p.availability = 'available')
   OR (sp.business_name = 'Prints by Paolo' AND s.sell_date = CURRENT_DATE);

-- =========================================================
-- 8. CONFIRMED TRANSACTIONS + REVIEWS
-- =========================================================
INSERT INTO confirmed_transactions (seller_id, buyer_id, confirmed_at)
SELECT sp.id, u.id, NOW() - v.ago::interval
FROM (VALUES
    ('Kuya Nilo''s Siomai', 'lea.garcia@pup-tiangge.test',      '10 days'),
    ('Kuya Nilo''s Siomai', 'sofia.lim@pup-tiangge.test',       '9 days'),
    ('Kuya Nilo''s Siomai', 'marvin.bautista@pup-tiangge.test', '1 hour'),
    ('Prints by Paolo',     'lea.garcia@pup-tiangge.test',      '8 days'),
    ('Thrift by Ria',       'sofia.lim@pup-tiangge.test',       '7 days'),
    ('Thrift by Ria',       'marvin.bautista@pup-tiangge.test', '6 days')
) AS v(business, buyer_email, ago)
JOIN seller_profiles sp ON sp.business_name = v.business
JOIN users u            ON u.email = v.buyer_email;

INSERT INTO reviews (transaction_id, rating, comment, status)
SELECT t.id, v.rating, v.comment, v.status::review_status
FROM (VALUES
    ('Kuya Nilo''s Siomai', 'lea.garcia@pup-tiangge.test',      5, 'Sulit and filling. The chili-garlic sauce is the best.', 'visible'),
    ('Kuya Nilo''s Siomai', 'sofia.lim@pup-tiangge.test',       5, 'Always fresh. Worth the line.',                         'visible'),
    ('Prints by Paolo',     'lea.garcia@pup-tiangge.test',      4, 'Fast printing, fair price.',                            'visible'),
    ('Thrift by Ria',       'sofia.lim@pup-tiangge.test',       1, 'Check my page for cheap deals! bit.ly/not-a-real-link', 'visible'),
    ('Thrift by Ria',       'marvin.bautista@pup-tiangge.test', 2, 'Rude seller, waste of money.',                          'hidden')
) AS v(business, buyer_email, rating, comment, status)
JOIN seller_profiles sp       ON sp.business_name = v.business
JOIN users u                  ON u.email = v.buyer_email
JOIN confirmed_transactions t ON t.seller_id = sp.id AND t.buyer_id = u.id;

-- =========================================================
-- 9. REPORTS
--   3 open reports on one spam review ("Misleading / spam, 3 reporters")
--   1 resolved (review hidden), 1 dismissed (product report)
-- =========================================================
INSERT INTO reports (reporter_id, seller_id, review_id, reason_category, reason, status)
SELECT rep.id, sp.id, r.id, 'misleading_spam', 'This review is spam and contains a suspicious link.', 'open'
FROM (VALUES
    ('marvin.bautista@pup-tiangge.test'),
    ('lea.garcia@pup-tiangge.test'),
    ('nilo.santos@pup-tiangge.test')
) AS v(reporter_email)
JOIN users rep                ON rep.email = v.reporter_email
JOIN seller_profiles sp       ON sp.business_name = 'Thrift by Ria'
JOIN users author             ON author.email = 'sofia.lim@pup-tiangge.test'
JOIN confirmed_transactions t ON t.seller_id = sp.id AND t.buyer_id = author.id
JOIN reviews r                ON r.transaction_id = t.id;

INSERT INTO reports (reporter_id, seller_id, review_id, reason_category, reason, status, reviewed_by, action_taken)
SELECT rep.id, sp.id, r.id, 'inappropriate', 'Review is abusive toward the seller.', 'resolved',
       adm.id, 'Review hidden.'
FROM users rep
JOIN seller_profiles sp       ON sp.business_name = 'Thrift by Ria'
JOIN users author             ON author.email = 'marvin.bautista@pup-tiangge.test'
JOIN confirmed_transactions t ON t.seller_id = sp.id AND t.buyer_id = author.id
JOIN reviews r                ON r.transaction_id = t.id
JOIN users adm                ON adm.email = 'admin@pup-tiangge.test'
WHERE rep.email = 'ria.gomez@pup-tiangge.test';

INSERT INTO reports (reporter_id, seller_id, product_id, reason_category, reason, status, reviewed_by, action_taken)
SELECT rep.id, sp.id, p.id, 'wrong_info', 'Price on the listing differs from the booth.', 'dismissed',
       adm.id, 'No violation found.'
FROM users rep
JOIN seller_profiles sp ON sp.business_name = 'Prints by Paolo'
JOIN products p         ON p.seller_id = sp.id AND p.name = 'Document Binding'
JOIN users adm          ON adm.email = 'admin@pup-tiangge.test'
WHERE rep.email = 'marvin.bautista@pup-tiangge.test';

-- =========================================================
-- 10. FOLLOWS + NOTIFICATIONS
-- =========================================================
INSERT INTO follows (user_id, seller_id)
SELECT u.id, sp.id
FROM (VALUES
    ('marvin.bautista@pup-tiangge.test', 'Kuya Nilo''s Siomai'),
    ('marvin.bautista@pup-tiangge.test', 'Thrift by Ria'),
    ('lea.garcia@pup-tiangge.test',      'Kuya Nilo''s Siomai'),
    ('sofia.lim@pup-tiangge.test',       'Prints by Paolo')
) AS v(email, business)
JOIN users u            ON u.email = v.email
JOIN seller_profiles sp ON sp.business_name = v.business;

INSERT INTO notifications (user_id, type, message, is_read) VALUES
((SELECT id FROM users WHERE email = 'marvin.bautista@pup-tiangge.test'),
 'schedule_reminder', 'Kuya Nilo''s Siomai is selling today at the Lagoon, 10 AM to 2 PM.', FALSE),
((SELECT id FROM users WHERE email = 'marvin.bautista@pup-tiangge.test'),
 'new_listing', 'Thrift by Ria added a new product: Vintage Denim Jacket.', TRUE),
((SELECT id FROM users WHERE email = 'nilo.santos@pup-tiangge.test'),
 'application_verified', 'Your seller application was approved.', TRUE),
((SELECT id FROM users WHERE email = 'dina.flores@pup-tiangge.test'),
 'application_corrections', 'Your application needs corrections. See the admin note.', FALSE),
((SELECT id FROM users WHERE email = 'ria.gomez@pup-tiangge.test'),
 'permit_expiring', 'Your permit expires in 6 days. Submit a renewal to keep your listings visible.', FALSE);

-- =========================================================
-- 11. ADMIN LOGS
-- =========================================================
INSERT INTO admin_logs (admin_id, action, target_type, target_id)
SELECT adm.id, v.action, v.target_type,
       CASE v.target_type
            WHEN 'seller_application' THEN (SELECT a.id FROM seller_applications a JOIN users u ON u.id = a.user_id
                                            WHERE u.email = v.target AND a.status = v.app_status::verification_status)
            WHEN 'review'  THEN (SELECT r.id FROM reviews r
                                 JOIN confirmed_transactions t ON t.id = r.transaction_id
                                 JOIN users u ON u.id = t.buyer_id
                                 WHERE u.email = v.target AND r.status = 'hidden')
            WHEN 'product' THEN (SELECT id FROM products WHERE name = v.target)
            WHEN 'user'    THEN (SELECT id FROM users WHERE email = v.target)
       END
FROM users adm
CROSS JOIN (VALUES
    ('approve_application', 'seller_application', 'nilo.santos@pup-tiangge.test',     'verified'),
    ('approve_application', 'seller_application', 'paolo.cruz@pup-tiangge.test',      'verified'),
    ('request_corrections', 'seller_application', 'dina.flores@pup-tiangge.test',     'needs_correction'),
    ('reject_application',  'seller_application', 'rico.mendoza@pup-tiangge.test',    'rejected'),
    ('hide_review',         'review',             'marvin.bautista@pup-tiangge.test', 'verified'),
    ('hide_product',        'product',            'Cargo Pants',                      'verified'),
    ('suspend_user',        'user',               'gino.ramos@pup-tiangge.test',      'verified')
) AS v(action, target_type, target, app_status)
WHERE adm.email = 'admin@pup-tiangge.test';

-- =========================================================
-- QUICK CHECK (run after the inserts)
-- =========================================================
-- SELECT COUNT(*) FROM categories;              -- 10
-- SELECT COUNT(*) FROM selling_areas;           -- 5 (4 active, 1 inactive)
-- SELECT COUNT(*) FROM users;                   -- 14 (1 admin, 3 sellers, 4 buyers incl. 1 suspended, 6 applicants)
-- SELECT COUNT(*) FROM seller_applications;     -- 10 (3 verified, 1 renewal pending, 2 pending, 2 needs_correction, 1 rejected, 1 draft)
-- SELECT COUNT(*) FROM permits;                 -- 9
-- SELECT COUNT(*) FROM seller_profiles;         -- 8 (3 public, 5 private)
-- SELECT COUNT(*) FROM products;                -- 12
-- SELECT COUNT(*) FROM schedules;               -- 8
-- SELECT COUNT(*) FROM confirmed_transactions;  -- 6
-- SELECT COUNT(*) FROM reviews;                 -- 5
-- SELECT COUNT(*) FROM reports;                 -- 5 (3 open, 1 resolved, 1 dismissed)
-- SELECT COUNT(*) FROM admin_logs;              -- 7
-- Seller ratings (visible reviews only):
-- SELECT sp.business_name, ROUND(AVG(r.rating),1) AS rating, COUNT(*) AS reviews
--   FROM reviews r
--   JOIN confirmed_transactions t ON t.id = r.transaction_id
--   JOIN seller_profiles sp ON sp.id = t.seller_id
--   WHERE r.status = 'visible'
--   GROUP BY sp.business_name;
-- Expiring permits (next 30 days):
-- SELECT sp.business_name, p.valid_until FROM permits p
--   JOIN seller_applications a ON a.id = p.application_id AND a.status = 'verified'
--   JOIN seller_profiles sp ON sp.user_id = a.user_id
--   WHERE p.valid_until BETWEEN CURRENT_DATE AND CURRENT_DATE + 30;
-- Views and triggers (from 001):
-- SELECT business_name FROM active_sellers ORDER BY 1;              -- 3 rows: Kuya Nilo's Siomai, Prints by Paolo, Thrift by Ria
-- SELECT * FROM seller_rating_summary ORDER BY seller_id;           -- Kuya 5.0 (2), Paolo 4.0 (1), Ria 1.0 (1), others NULL / 0
-- Self-transaction trigger (should fail with an exception):
-- INSERT INTO confirmed_transactions (seller_id, buyer_id)
--   SELECT sp.id, sp.user_id FROM seller_profiles sp WHERE sp.business_name = 'Prints by Paolo';
-- One open application per user (should fail with a unique violation):
-- INSERT INTO seller_applications (user_id, status) SELECT id, 'pending' FROM users WHERE email = 'bea.lim@pup-tiangge.test';