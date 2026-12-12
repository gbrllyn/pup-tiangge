CREATE TABLE product_images (
    id SERIAL PRIMARY KEY,
    product_id INT NOT NULL REFERENCES products(id) ON DELETE CASCADE,
    upload_id UUID NOT NULL REFERENCES uploads(id) ON DELETE CASCADE UNIQUE
);
CREATE INDEX idx_product_images_product ON product_images(product_id, id);
GRANT SELECT, INSERT, UPDATE, DELETE ON product_images TO tiangge_app;
GRANT USAGE, SELECT ON SEQUENCE product_images_id_seq TO tiangge_app;
