-- Phase 1 upload safety: make retries idempotent and persist cleanup failures.
ALTER TABLE drivers ADD COLUMN idempotency_key TEXT;
CREATE UNIQUE INDEX IF NOT EXISTS idx_drivers_idempotency_key ON drivers (idempotency_key);

CREATE TABLE IF NOT EXISTS r2_cleanup_failures (
  r2_key        TEXT PRIMARY KEY,
  request_id    TEXT NOT NULL,
  first_seen_at INTEGER NOT NULL,
  last_seen_at  INTEGER NOT NULL,
  attempts      INTEGER NOT NULL DEFAULT 1,
  last_error    TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS driver_upload_intents (
  id                TEXT PRIMARY KEY,
  idempotency_key   TEXT UNIQUE,
  driver_name       TEXT NOT NULL,
  version           TEXT NOT NULL,
  category          TEXT NOT NULL,
  os_version        TEXT NOT NULL,
  file_url          TEXT NOT NULL,
  r2_key            TEXT NOT NULL UNIQUE,
  file_size         INTEGER NOT NULL,
  file_hash_sha256  TEXT NOT NULL,
  is_active         INTEGER NOT NULL DEFAULT 1,
  request_id        TEXT NOT NULL,
  status            TEXT NOT NULL CHECK (status IN ('pending', 'completed', 'failed')),
  last_error        TEXT,
  created_at        INTEGER NOT NULL,
  updated_at        INTEGER NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_driver_upload_intents_pending
  ON driver_upload_intents (status, updated_at);

CREATE TABLE IF NOT EXISTS reconciliation_leases (
  lease_name  TEXT PRIMARY KEY,
  holder      TEXT NOT NULL,
  expires_at  INTEGER NOT NULL
);
