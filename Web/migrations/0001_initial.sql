-- Baseline D1 schema. Apply migrations in numeric order; do not run schema.sql
-- against an existing production database as a migration substitute.
PRAGMA foreign_keys = ON;

CREATE TABLE IF NOT EXISTS drivers (
  id                TEXT PRIMARY KEY,
  driver_name       TEXT NOT NULL,
  version           TEXT NOT NULL,
  category          TEXT NOT NULL,
  os_version        TEXT NOT NULL,
  file_url          TEXT NOT NULL,
  r2_key            TEXT,
  file_size         INTEGER NOT NULL DEFAULT 0,
  file_hash_sha256  TEXT NOT NULL,
  download_count    INTEGER NOT NULL DEFAULT 0,
  is_active         INTEGER NOT NULL DEFAULT 1,
  created_at        INTEGER NOT NULL,
  updated_at        INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS idx_drivers_category ON drivers (category);
CREATE INDEX IF NOT EXISTS idx_drivers_active ON drivers (is_active);

CREATE TABLE IF NOT EXISTS announcements (
  id TEXT PRIMARY KEY,
  title TEXT NOT NULL,
  body TEXT NOT NULL,
  is_active INTEGER NOT NULL DEFAULT 1,
  created_at INTEGER NOT NULL,
  updated_at INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS idx_announcements_active ON announcements (is_active);

CREATE TABLE IF NOT EXISTS site_settings (
  setting_key TEXT PRIMARY KEY,
  setting_value TEXT NOT NULL,
  updated_at INTEGER NOT NULL
);
INSERT OR IGNORE INTO site_settings (setting_key, setting_value, updated_at)
VALUES ('theme', 'midnight', strftime('%s', 'now') * 1000);
