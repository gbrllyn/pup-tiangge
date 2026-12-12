\set ON_ERROR_STOP on

UPDATE users
SET role = 'admin'
WHERE email = lower(trim(:'admin_email')) AND status = 'active' AND role IN ('buyer', 'admin')
RETURNING id AS administrator_id \gset

\echo Administrator account ID: :administrator_id
