-- Earlier reviews describe shops, so keep their reviews and report references.
CREATE TABLE product_likes (
    id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    product_id integer NOT NULL REFERENCES products(id) ON DELETE CASCADE,
    user_id integer NOT NULL REFERENCES users(id) ON DELETE CASCADE,
    created_at timestamptz NOT NULL DEFAULT now()
);
CREATE UNIQUE INDEX ux_product_likes_product_user ON product_likes(product_id, user_id);
CREATE INDEX idx_product_likes_user ON product_likes(user_id);

CREATE TABLE product_reviews (
    id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    product_id integer NOT NULL REFERENCES products(id) ON DELETE CASCADE,
    user_id integer NOT NULL REFERENCES users(id) ON DELETE CASCADE,
    rating integer NOT NULL CHECK (rating BETWEEN 1 AND 5),
    comment varchar(1000),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now()
);
CREATE UNIQUE INDEX ux_product_reviews_product_user ON product_reviews(product_id, user_id);
CREATE INDEX idx_product_reviews_product_created ON product_reviews(product_id, created_at DESC, id DESC);
CREATE INDEX idx_product_reviews_user ON product_reviews(user_id);

GRANT SELECT, INSERT, DELETE ON product_likes TO tiangge_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON product_reviews TO tiangge_app;
GRANT USAGE, SELECT ON SEQUENCE product_likes_id_seq, product_reviews_id_seq TO tiangge_app;
