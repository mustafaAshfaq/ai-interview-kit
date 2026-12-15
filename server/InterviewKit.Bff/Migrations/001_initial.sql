CREATE TABLE interview_templates (
    template_version text PRIMARY KEY,
    snapshot jsonb NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE interview_template_items (
    template_version text NOT NULL REFERENCES interview_templates(template_version),
    item_id text NOT NULL,
    item jsonb NOT NULL,
    PRIMARY KEY (template_version, item_id)
);

CREATE TABLE interviews (
    id uuid PRIMARY KEY,
    owner_id text NOT NULL,
    template_version text NOT NULL REFERENCES interview_templates(template_version),
    candidate_name varchar(200) NOT NULL,
    interviewer_name varchar(200) NOT NULL DEFAULT '',
    started_at timestamptz NOT NULL,
    active_item_id text NOT NULL,
    remaining_seconds integer NOT NULL DEFAULT 3600 CHECK (remaining_seconds BETWEEN 0 AND 3600),
    revision bigint NOT NULL DEFAULT 1 CHECK (revision > 0),
    UNIQUE (id, template_version),
    FOREIGN KEY (template_version, active_item_id)
        REFERENCES interview_template_items(template_version, item_id)
);

CREATE TABLE interview_evidence (
    interview_id uuid NOT NULL,
    template_version text NOT NULL,
    item_id text NOT NULL,
    notes text NOT NULL DEFAULT '',
    score smallint NULL CHECK (score IS NULL OR score BETWEEN 1 AND 5),
    PRIMARY KEY (interview_id, item_id),
    FOREIGN KEY (interview_id, template_version)
        REFERENCES interviews(id, template_version) ON DELETE CASCADE,
    FOREIGN KEY (template_version, item_id)
        REFERENCES interview_template_items(template_version, item_id)
);

CREATE INDEX interviews_owner_started_idx
    ON interviews(owner_id, started_at DESC);
