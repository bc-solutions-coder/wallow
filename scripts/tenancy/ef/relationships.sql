-- On a disposable PostgreSQL installation at the TenantRelationships migrations.
-- The two valid links must survive a round-trip before the invalid changes are tested.
\set ON_ERROR_STOP on
BEGIN;
DO $$
DECLARE
    owner_id uuid := gen_random_uuid();
    other_id uuid := gen_random_uuid();
    parent_id uuid := gen_random_uuid();
    child_id uuid := gen_random_uuid();
    failed_constraint text;
BEGIN
    INSERT INTO inquiries.inquiries
        (id, tenant_id, name, email, phone, project_type, budget_range, timeline,
         message, status, submitter_ip_address, created_at)
        VALUES (parent_id, owner_id, 'Owner', 'probe@example.invalid', '000', 'test',
                'test', 'test', 'test', 0, '127.0.0.1', now());
    INSERT INTO inquiries.inquiry_comments
        (id, tenant_id, inquiry_id, author_id, author_name, content, is_internal, created_at)
        VALUES (child_id, owner_id, parent_id, 'author', 'Author', 'comment', false, now());
    BEGIN
        UPDATE inquiries.inquiry_comments SET tenant_id = other_id WHERE id = child_id;
        RAISE EXCEPTION 'Cross-tenant comment was accepted';
    EXCEPTION WHEN foreign_key_violation THEN
        GET STACKED DIAGNOSTICS failed_constraint = CONSTRAINT_NAME;
        IF failed_constraint <> 'FK_inquiry_comments_inquiries_tenant_id_inquiry_id' THEN
            RAISE;
        END IF;
    END;

    INSERT INTO storage.buckets
        (id, tenant_id, name, access, max_file_size_bytes, versioning, created_at)
        VALUES (parent_id, owner_id, 'probe', 'Private', 1024, false, now());
    INSERT INTO storage.files
        (id, tenant_id, bucket_id, file_name, content_type, size_bytes, storage_key,
         is_public, uploaded_by, uploaded_at, "Status", "CreatedAt")
        VALUES (child_id, owner_id, parent_id, 'probe', 'text/plain', 1, child_id::text,
                false, gen_random_uuid(), now(), 0, now());
    BEGIN
        UPDATE storage.files SET tenant_id = other_id WHERE id = child_id;
        RAISE EXCEPTION 'Cross-tenant file was accepted';
    EXCEPTION WHEN foreign_key_violation THEN
        GET STACKED DIAGNOSTICS failed_constraint = CONSTRAINT_NAME;
        IF failed_constraint <> 'FK_files_buckets_tenant_id_bucket_id' THEN
            RAISE;
        END IF;
    END;
END $$;
ROLLBACK;
