CREATE TABLE interview_owner_repair_events (
    repair_id uuid PRIMARY KEY,
    old_owner_id text NOT NULL,
    new_owner_id text NOT NULL,
    interview_ids uuid[] NOT NULL,
    performed_by varchar(255) NOT NULL,
    performed_at timestamptz NOT NULL DEFAULT now(),
    CHECK (old_owner_id <> new_owner_id),
    CHECK (cardinality(interview_ids) > 0)
);
