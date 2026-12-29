-- OpenDriverUpdater — Cloudflare D1 (SQLite) schema
-- Migration 0001_initial

PRAGMA foreign_keys = ON;

-- Drivers: installer metadata. Files live in R2; this is the searchable index.
CREATE TABLE IF NOT EXISTS drivers (
  id                TEXT PRIMARY KEY,             -- crypto.randomUUID()
  driver_name       TEXT NOT NULL,                -- e.g. "Intel UHD Graphics Driver"
  version           TEXT NOT NULL,                -- e.g. "32.0.101.5768"
  category          TEXT NOT NULL,                -- GPU | AUDIO | NETWORK | CHIPSET | STORAGE | OTHER
  os_version        TEXT NOT NULL,                -- e.g. "Windows 11 x64"
  file_url          TEXT NOT NULL,                -- public installer URL
  r2_key            TEXT,                         -- R2 object key (drivers/<id>/<file>)
  file_size         INTEGER NOT NULL DEFAULT 0,   -- bytes
  file_hash_sha256  TEXT NOT NULL,                -- integrity hash, verified before install
  download_count    INTEGER NOT NULL DEFAULT 0,   -- incremented by POST /api/drivers/:id/download
  is_active         INTEGER NOT NULL DEFAULT 1,   -- 1 = visible on public API
  created_at        INTEGER NOT NULL,             -- unix ms (Date.now())
  updated_at        INTEGER NOT NULL              -- unix ms (Date.now())
);

CREATE INDEX IF NOT EXISTS idx_drivers_category ON drivers (category);
CREATE INDEX IF NOT EXISTS idx_drivers_active   ON drivers (is_active);

-- Announcements: system notices shown to users.
CREATE TABLE IF NOT EXISTS announcements (
  id           TEXT PRIMARY KEY,
  title        TEXT NOT NULL,
  body         TEXT NOT NULL,
  is_active    INTEGER NOT NULL DEFAULT 1,
  created_at   INTEGER NOT NULL,
  updated_at   INTEGER NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_announcements_active ON announcements (is_active);

-- Site-wide appearance controlled from the admin panel.
CREATE TABLE IF NOT EXISTS site_settings (
  setting_key TEXT PRIMARY KEY,
  setting_value TEXT NOT NULL,
  updated_at INTEGER NOT NULL
);

INSERT OR IGNORE INTO site_settings (setting_key, setting_value, updated_at)
VALUES ('theme', 'midnight', strftime('%s', 'now') * 1000);
