CREATE TABLE IF NOT EXISTS public.tiangge_review_migrations (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK_tiangge_review_migrations" PRIMARY KEY ("MigrationId")
);


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public.tiangge_review_migrations WHERE "MigrationId" = '20261213164113_AddAnonymousProductReviews') THEN
    ALTER TABLE public.product_reviews ADD is_anonymous boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM public.tiangge_review_migrations WHERE "MigrationId" = '20261213164113_AddAnonymousProductReviews') THEN
    INSERT INTO public.tiangge_review_migrations ("MigrationId", "ProductVersion")
    VALUES ('20261213164113_AddAnonymousProductReviews', '10.0.16');
    END IF;
END $EF$;
