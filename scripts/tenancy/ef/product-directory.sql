-- Run on a disposable migrated database as the Wallow schema owner.
-- psql -X -v ON_ERROR_STOP=1 -f scripts/tenancy/ef/product-directory.sql
BEGIN;
SET LOCAL search_path = identity, pg_catalog;

DO $probe$
DECLARE
    north uuid := gen_random_uuid();
    south uuid := gen_random_uuid();
    orders uuid := gen_random_uuid();
    support uuid := gen_random_uuid();
    foreign_product uuid := gen_random_uuid();
    person uuid := gen_random_uuid();
    registration uuid := gen_random_uuid();
    rejected int := 0;
BEGIN
    IF to_regclass('identity.organizations') IS NOT NULL THEN
        RAISE EXCEPTION 'Retired organization directory still exists';
    END IF;

    INSERT INTO tenants (id, name, slug, is_active, created_at)
        VALUES (north, 'North', north::text, true, now()), (south, 'South', south::text, true, now());
    INSERT INTO products (id, tenant_id, name, slug, is_active, is_default) VALUES
        (orders, north, 'Orders', 'orders', true, true),
        (support, north, 'Support', 'support', true, false),
        (foreign_product, south, 'Orders', 'orders', true, true);
    INSERT INTO users (id, first_name, last_name, is_active, created_at, mfa_enabled,
        "HasPassword", "MfaFailedAttempts", "MfaLockoutCount", email_confirmed, phone_number_confirmed,
        two_factor_enabled, lockout_enabled, access_failed_count)
        VALUES (person, 'Directory', 'Probe', true, now(), false, false, 0, 0, false, false, false, false, 0);
    INSERT INTO memberships (id, user_id, tenant_id, status, is_owner, created_at)
        VALUES (gen_random_uuid(), person, north, 'Active', false, now());
    INSERT INTO registered_clients (id, tenant_id, product_id, client_id, name, kind, status, created_by_user_id, created_at)
        VALUES (registration, north, orders, registration::text, 'Probe', 'Application', 'Active', person, now());

    BEGIN
        INSERT INTO products (id, tenant_id, name, slug, is_active, is_default)
            VALUES (gen_random_uuid(), gen_random_uuid(), 'Ghost', 'ghost', true, false);
    EXCEPTION WHEN foreign_key_violation THEN rejected := rejected + 1; END;
    BEGIN
        INSERT INTO products (id, tenant_id, name, slug, is_active, is_default)
            VALUES (north, north, 'Duplicate ID', 'duplicate-id', true, false);
    EXCEPTION WHEN check_violation THEN rejected := rejected + 1; END;
    BEGIN
        INSERT INTO products (id, tenant_id, name, slug, is_active, is_default)
            VALUES (gen_random_uuid(), north, 'Duplicate slug', 'orders', true, false);
    EXCEPTION WHEN unique_violation THEN rejected := rejected + 1; END;
    BEGIN
        UPDATE products SET tenant_id = south WHERE id = support;
    EXCEPTION WHEN check_violation THEN rejected := rejected + 1; END;
    BEGIN
        INSERT INTO registered_clients (id, tenant_id, product_id, client_id, name, kind, status, created_by_user_id, created_at)
            VALUES (gen_random_uuid(), north, foreign_product, gen_random_uuid()::text, 'Foreign', 'Application', 'Active', person, now());
    EXCEPTION WHEN foreign_key_violation THEN rejected := rejected + 1; END;
    BEGIN
        INSERT INTO registered_clients (id, tenant_id, product_id, client_id, name, kind, status, created_by_user_id, created_at)
            VALUES (gen_random_uuid(), north, gen_random_uuid(), gen_random_uuid()::text, 'Missing', 'Application', 'Active', person, now());
    EXCEPTION WHEN foreign_key_violation THEN rejected := rejected + 1; END;
    BEGIN
        UPDATE registered_clients SET product_id = support WHERE id = registration;
    EXCEPTION WHEN check_violation THEN rejected := rejected + 1; END;
    BEGIN
        UPDATE registered_clients SET tenant_id = south, product_id = foreign_product WHERE id = registration;
    EXCEPTION WHEN check_violation THEN rejected := rejected + 1; END;
    BEGIN
        INSERT INTO memberships (id, user_id, tenant_id, status, is_owner, created_at)
            VALUES (gen_random_uuid(), person, gen_random_uuid(), 'Active', false, now());
    EXCEPTION WHEN foreign_key_violation THEN rejected := rejected + 1; END;
    BEGIN
        INSERT INTO memberships (id, user_id, tenant_id, status, is_owner, created_at)
            VALUES (gen_random_uuid(), gen_random_uuid(), north, 'Active', false, now());
    EXCEPTION WHEN foreign_key_violation THEN rejected := rejected + 1; END;
    BEGIN
        INSERT INTO product_admissions (tenant_id, product_id, user_id, role, granted_by, granted_at)
            VALUES (north, foreign_product, person, 'customer', person, now());
    EXCEPTION WHEN foreign_key_violation THEN rejected := rejected + 1; END;
    BEGIN
        INSERT INTO product_admissions (tenant_id, product_id, user_id, role, granted_by, granted_at)
            VALUES (south, foreign_product, person, 'customer', person, now());
    EXCEPTION WHEN foreign_key_violation THEN rejected := rejected + 1; END;
    IF rejected <> 12 THEN
        RAISE EXCEPTION 'Rejected only % of 12 invalid writes', rejected;
    END IF;

    INSERT INTO memberships (id, user_id, tenant_id, status, is_owner, created_at)
        VALUES (gen_random_uuid(), person, south, 'Active', false, now());
    INSERT INTO product_admissions (tenant_id, product_id, user_id, role, granted_by, granted_at) VALUES
        (north, orders, person, 'customer', person, now()),
        (south, foreign_product, person, 'customer', person, now());
    DELETE FROM memberships WHERE tenant_id = north AND user_id = person;
    IF EXISTS (SELECT FROM product_admissions WHERE tenant_id = north AND user_id = person)
        OR NOT EXISTS (SELECT FROM product_admissions WHERE tenant_id = south AND user_id = person)
        OR NOT EXISTS (SELECT FROM users WHERE id = person) THEN
        RAISE EXCEPTION 'Removing one membership changed unrelated access';
    END IF;
    RAISE NOTICE 'Rejected all 12 invalid writes and preserved unrelated access';
END $probe$;
ROLLBACK;
