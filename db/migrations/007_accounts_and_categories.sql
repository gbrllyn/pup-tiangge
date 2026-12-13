ALTER TABLE users
    ADD COLUMN session_version INTEGER NOT NULL DEFAULT 0,
    ADD COLUMN google_subject TEXT UNIQUE;

INSERT INTO categories (name, short_name, icon, description) VALUES
('Food & Beverages',         'Food',     'soup',       'Meals, snacks, drinks, and desserts'),
('Clothing & Apparel',       'Clothing', 'shirt',      'Shirts, jackets, uniforms, and other wearable clothing'),
('Jewelry & Accessories',    'Jewelry',  'gem',        'Bags, jewelry, keychains, and similar accessories'),
('School Supplies',          'School',   'pencil',     'Notebooks, pens, paper, and other study items'),
('Arts & Crafts',            'Crafts',   'palette',    'Crocheted, painted, or otherwise handmade items'),
('Beauty & Personal Care',   'Beauty',   'sparkles',   'Skincare, cosmetics, and hygiene products'),
('Electronics & Gadgets',    'Gadgets',  'smartphone', 'Gadgets, chargers, and phone accessories'),
('Preloved & Thrift',        'Thrift',   'recycle',    'Secondhand and thrifted goods'),
('Customized & Printing',    'Printing', 'printer',    'Made-to-order items, printing, and binding'),
('Other Goods and Services', 'Others',   'package',    'Items that do not fit the other categories')
ON CONFLICT (name) DO NOTHING;
