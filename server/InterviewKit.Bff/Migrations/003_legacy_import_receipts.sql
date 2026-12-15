CREATE TABLE interview_import_receipts (
    owner_id text NOT NULL,
    import_id uuid NOT NULL,
    source_fingerprint char(64) NOT NULL,
    interview_id uuid NULL UNIQUE REFERENCES interviews(id) ON DELETE CASCADE,
    created_at timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (owner_id, import_id)
);
