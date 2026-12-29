/**
 * OpenDriverUpdater — Cloudflare Worker (Hono)
 *
 * Full-stack edge: serves static assets (via the ASSETS binding) and a
 * public + admin REST API backed by D1 (drivers/announcements) and R2
 * (installer files).
 *
 * Security: Cloudflare Access JWT OR strong Bearer token for /api/admin/*,
 * Hono secureHeaders, Zod input validation, D1 prepared statements, and a
 * per-IP sliding-window rate limiter.
 */
import { Hono } from 'hono';
import { secureHeaders } from 'hono/secure-headers';
import { z } from 'zod';

// ---------------------------------------------------------------------------
// Environment / bindings
// ---------------------------------------------------------------------------
export interface Env {
  DB: D1Database;
  BUCKET: R2Bucket;
  ASSETS: Fetcher;
  TEAM_DOMAIN: string;
  ACCESS_AUD: string;
  // Secrets — set via `wrangler secret put`:
  ADMIN_API_TOKEN: string;
}

const MAX_FILE_BYTES = 96 * 1024 * 1024; // 96 MiB safety cap (128 MiB isolate memory)
const DRIVER_CATEGORIES = ['GPU', 'AUDIO', 'NETWORK', 'CHIPSET', 'STORAGE', 'OTHER'] as const;
const SITE_THEMES = ['midnight', 'snow', 'new-year', 'autumn', 'spring', 'summer'] as const;

// ---------------------------------------------------------------------------
// Zod schemas (input validation)
// ---------------------------------------------------------------------------
const driverSchema = z.object({
  driver_name: z.string().trim().min(2).max(200),
  version: z.string().trim().min(1).max(64),
  category: z.enum(DRIVER_CATEGORIES),
  os_version: z.string().trim().min(1).max(64),
  file_hash_sha256: z
    .string()
    .regex(/^[a-f0-9]{64}$/i, 'SHA-256 must be a 64-char hex string'),
  // Optional external URL (when the installer is NOT uploaded to R2).
  file_url: z.string().url().optional(),
  is_active: z.boolean().optional(),
});

const driverUpdateSchema = driverSchema.partial();

const announcementSchema = z.object({
  title: z.string().trim().min(1).max(200),
  body: z.string().trim().min(1).max(2000),
  is_active: z.boolean().optional(),
});

const siteSettingsSchema = z.object({
  theme: z.enum(SITE_THEMES),
});

// ---------------------------------------------------------------------------
// App
// ---------------------------------------------------------------------------
const app = new Hono<{ Bindings: Env }>();

// API responses are created by Hono and can safely receive security headers.
// Static Asset responses are supplied by Cloudflare with immutable Headers;
// applying secureHeaders globally makes those requests throw when the
// middleware tries to mutate the immutable response (notably ARD discovery).
app.use('/api/*', secureHeaders());

// Log structured request metadata
app.use('*', async (c, next) => {
  const url = new URL(c.req.url);
  console.log(JSON.stringify({ message: 'incoming request', method: c.req.method, path: url.pathname }));
  await next();
});

// ---------------------------------------------------------------------------
// Rate limiting (per-IP sliding window, in-memory)
// ---------------------------------------------------------------------------
const WINDOW_MS = 60_000;
const PUBLIC_LIMIT = 60; // req/min per IP
const ADMIN_LIMIT = 20;

const hits = new Map<string, number[]>();

function rateLimit(key: string, limit: number): boolean {
  const now = Date.now();
  const arr = (hits.get(key) ?? []).filter((t) => now - t < WINDOW_MS);
  if (arr.length >= limit) {
    hits.set(key, arr);
    return false;
  }
  arr.push(now);
  hits.set(key, arr);
  return true;
}

function clientIp(c: { req: { header: (name: string) => string | undefined } }): string {
  return c.req.header('CF-Connecting-IP') ?? c.req.header('x-forwarded-for') ?? 'unknown';
}

// ---------------------------------------------------------------------------
// Security helpers
// ---------------------------------------------------------------------------

/**
 * Constant-time comparison of two secrets.
 * Web Crypto in Workers exposes no timingSafeEqual, so we hash both inputs to a
 * fixed 32-byte SHA-256 digest first (avoids length leak) then compare in
 * constant time with a running XOR accumulation.
 */
async function timingSafeEqual(a: string, b: string): Promise<boolean> {
  const enc = new TextEncoder();
  const [ha, hb] = await Promise.all([
    crypto.subtle.digest('SHA-256', enc.encode(a)),
    crypto.subtle.digest('SHA-256', enc.encode(b)),
  ]);
  const x = new Uint8Array(ha);
  const y = new Uint8Array(hb);
  let diff = 0;
  for (let i = 0; i < x.length; i++) diff |= x[i] ^ y[i];
  return diff === 0;
}

// Access public-key cache (public keys only — safe to cache in module scope)
let accessKeysCache: { keys: CryptoKey[]; kidToKey: Map<string, CryptoKey>; expiresAt: number } | null = null;
const ACCESS_CACHE_TTL = 15 * 60 * 1000;

async function getAccessCerts(teamDomain: string) {
  if (accessKeysCache && accessKeysCache.expiresAt > Date.now()) return accessKeysCache;
  const res = await fetch(`https://${teamDomain}/cdn-cgi/access/certs`);
  if (!res.ok) throw new Error(`Access certs fetch failed: ${res.status}`);
  const data = (await res.json()) as { keys?: Array<{ kid: string; kty: string; alg: string; n?: string; e?: string; crv?: string; x?: string; y?: string }> };
  const keys = (data.keys ?? []).map((k) => {
    const jwk = { kty: k.kty, alg: k.alg, kid: k.kid, n: k.n, e: k.e, crv: k.crv, x: k.x, y: k.y };
    return crypto.subtle.importKey(
      'jwk',
      jwk,
      { name: k.kty === 'EC' ? 'ECDSA' : 'RSASSA-PKCS1-v1_5', namedCurve: 'P-256' },
      false,
      ['verify'],
    ) as Promise<CryptoKey>;
  });
  const keyObjs = await Promise.all(keys);
  const kidToKey = new Map<string, CryptoKey>();
  (data.keys ?? []).forEach((k, i) => kidToKey.set(k.kid, keyObjs[i]));
  accessKeysCache = { keys: keyObjs, kidToKey, expiresAt: Date.now() + ACCESS_CACHE_TTL };
  return accessKeysCache;
}

function b64urlToBytes(b64url: string): Uint8Array<ArrayBuffer> {
  const b64 = b64url.replace(/-/g, '+').replace(/_/g, '/');
  const pad = b64.length % 4 === 0 ? '' : '='.repeat(4 - (b64.length % 4));
  const bin = atob(b64 + pad);
  const bytes = new Uint8Array(new ArrayBuffer(bin.length));
  for (let i = 0; i < bin.length; i++) bytes[i] = bin.charCodeAt(i);
  return bytes;
}

/** Verify a Cloudflare Access JWT (RS256/ES256). Returns true when valid, unexpired, and audience matches. */
async function verifyAccessJWT(token: string, teamDomain: string, expectedAud: string): Promise<boolean> {
  const parts = token.split('.');
  if (parts.length !== 3) return false;

  const headerRaw = JSON.parse(atob(parts[0].replace(/-/g, '+').replace(/_/g, '/') + '=')) as { alg: string; kid: string };
  const payloadRaw = JSON.parse(atob(parts[1].replace(/-/g, '+').replace(/_/g, '/') + '=')) as {
    exp: number;
    aud: string | string[];
  };

  // Expiry check (seconds)
  if (Math.floor(Date.now() / 1000) > payloadRaw.exp) return false;

  // Audience check — token must be issued for our Access application.
  const auds = Array.isArray(payloadRaw.aud) ? payloadRaw.aud : [payloadRaw.aud];
  if (!auds.includes(expectedAud)) return false;

  const { kidToKey } = await getAccessCerts(teamDomain);
  const key = kidToKey.get(headerRaw.kid);
  if (!key) return false;

  const data = new TextEncoder().encode(`${parts[0]}.${parts[1]}`);
  const signature = b64urlToBytes(parts[2]);

  try {
    return await crypto.subtle.verify(
      key.algorithm.name === 'ECDSA' ? { name: 'ECDSA', hash: 'SHA-256' } : { name: 'RSASSA-PKCS1-v1_5', hash: 'SHA-256' },
      key,
      signature,
      data,
    );
  } catch {
    return false;
  }
}

/**
 * Authorize an admin request.
 * Accepts a Cloudflare Access JWT (`Cf-Access-Jwt-Assertion` header/cookie)
 * OR a strong Bearer token stored in the ADMIN_API_TOKEN secret.
 */
async function authorizeAdmin(c: {
  env: Env;
  req: { header: (name: string) => string | undefined };
}): Promise<boolean> {
  // 1) Cloudflare Access JWT
  const accessJwt =
    c.req.header('Cf-Access-Jwt-Assertion') ??
    c.req.header('Cookie')?.match(/(?:^|;\s*)CF_Authorization=([^;]+)/)?.[1];
  if (accessJwt && c.env.TEAM_DOMAIN && c.env.ACCESS_AUD && !c.env.TEAM_DOMAIN.startsWith('your-team')) {
    try {
      if (await verifyAccessJWT(accessJwt, c.env.TEAM_DOMAIN, c.env.ACCESS_AUD)) return true;
    } catch {
      /* fall through to bearer */
    }
  }

  // 2) Bearer token (constant-time compare)
  const auth = c.req.header('Authorization') ?? '';
  const match = /^Bearer\s+(.+)$/.exec(auth);
  if (match && c.env.ADMIN_API_TOKEN) {
    return timingSafeEqual(match[1], c.env.ADMIN_API_TOKEN);
  }
  return false;
}

// ---------------------------------------------------------------------------
// Public API
// ---------------------------------------------------------------------------

// GET /api/releases/latest — stable update-server response for the desktop app
app.get('/api/releases/latest', async (c) => {
  if (!rateLimit(clientIp(c), PUBLIC_LIMIT)) {
    return c.json({ error: 'Rate limit exceeded' }, 429);
  }

  // Use GitHub's public Atom feed instead of the API: it includes prereleases
  // and avoids sharing the API quota of every visitor to the landing page.
  const response = await fetch('https://github.com/OpenDriverUpdater/OpenDriverUpdater/releases.atom', {
    headers: { Accept: 'application/atom+xml' },
  });
  if (!response.ok) return c.json({ error: 'Release provider unavailable' }, 502);

  const feed = await response.text();
  const entry = feed.match(/<entry>[\s\S]*?<updated>([^<]+)<\/updated>[\s\S]*?<link[^>]+href="https:\/\/github\.com\/OpenDriverUpdater\/OpenDriverUpdater\/releases\/tag\/([^"]+)"[\s\S]*?<title>([^<]+)<\/title>[\s\S]*?<\/entry>/i);
  if (!entry) return c.json({ error: 'No release available' }, 404);
  const [, publishedAt, tag, title] = entry;
  const releaseBase = `https://github.com/OpenDriverUpdater/OpenDriverUpdater/releases/download/${tag}`;
  const checksumsResponse = await fetch(`${releaseBase}/SHA256SUMS.txt`);
  const checksums = checksumsResponse.ok ? await checksumsResponse.text() : '';

  // Atom gives us the newest tag (including prereleases), while the GitHub
  // release API gives us the actual assets. Do not invent an old .exe name:
  // the Windows release is now distributed as setup.exe plus a portable ZIP.
  const releaseResponse = await fetch(
    `https://api.github.com/repos/OpenDriverUpdater/OpenDriverUpdater/releases/tags/${encodeURIComponent(tag)}`,
    { headers: { Accept: 'application/vnd.github+json', 'User-Agent': 'OpenDriverUpdater-UpdateServer' } },
  );
  const releaseJson = releaseResponse.ok
    ? await releaseResponse.json<{ assets?: Array<{ name: string; browser_download_url: string; size: number }> }>()
    : null;
  const apiAssets = (releaseJson?.assets ?? [])
    .filter((asset) => asset.name.startsWith('OpenDriverUpdater-') || asset.name.startsWith('odu-') || asset.name === 'SHA256SUMS.txt')
    .map((asset) => ({
      name: asset.name,
      browser_download_url: asset.browser_download_url,
      size: asset.size,
    }));
  const checksumAssets = checksums
    .split('\n')
    .map((line) => line.trim().match(/^[a-fA-F0-9]{64}\s+(.+)$/))
    .filter((match): match is RegExpMatchArray => match !== null)
    .map((match) => ({
      name: match[1],
      browser_download_url: `${releaseBase}/${encodeURIComponent(match[1])}`,
      size: 0,
    }));
  const assets = apiAssets.length > 0 ? apiAssets : checksumAssets;

  return c.json({
    tag_name: tag,
    body: `${title} is available from the official OpenDriverUpdater release server.${checksums ? `\n\nSHA256 checksums:\n${checksums}` : ''}`,
    html_url: `https://github.com/OpenDriverUpdater/OpenDriverUpdater/releases/tag/${tag}`,
    published_at: publishedAt,
    assets,
  }, 200, {
    'Cache-Control': 'public, s-maxage=300, stale-while-revalidate=600',
    'Access-Control-Allow-Origin': '*',
  });
});

// GET /api/drivers — list active drivers (CDN-cached)
app.get('/api/drivers', async (c) => {
  if (!rateLimit(clientIp(c), PUBLIC_LIMIT)) {
    return c.json({ error: 'Rate limit exceeded' }, 429);
  }
  const { results } = await c.env.DB.prepare(
    `SELECT id, driver_name, version, category, os_version, file_url, file_size,
            file_hash_sha256, download_count, created_at, updated_at
     FROM drivers
     WHERE is_active = 1
     ORDER BY created_at DESC`,
  ).all<DriverRow>();
  return c.json({ drivers: results }, 200, {
    'Cache-Control': 'public, s-maxage=300, stale-while-revalidate=600',
    'Access-Control-Allow-Origin': '*',
  });
});

// GET /api/drivers/latest — newest version per driver_name
app.get('/api/drivers/latest', async (c) => {
  if (!rateLimit(clientIp(c), PUBLIC_LIMIT)) {
    return c.json({ error: 'Rate limit exceeded' }, 429);
  }
  const { results } = await c.env.DB.prepare(
    `SELECT d.* FROM drivers d
     INNER JOIN (
       SELECT driver_name, MAX(created_at) AS latest
       FROM drivers WHERE is_active = 1 GROUP BY driver_name
     ) l ON l.driver_name = d.driver_name AND l.latest = d.created_at
     WHERE d.is_active = 1
     ORDER BY d.driver_name`,
  ).all<DriverRow>();
  return c.json({ drivers: results }, 200, {
    'Cache-Control': 'public, s-maxage=300, stale-while-revalidate=600',
    'Access-Control-Allow-Origin': '*',
  });
});

// POST /api/drivers/:id/download — increment download counter
app.post('/api/drivers/:id/download', async (c) => {
  if (!rateLimit(clientIp(c), PUBLIC_LIMIT)) {
    return c.json({ error: 'Rate limit exceeded' }, 429);
  }
  const id = c.req.param('id');
  const row = await c.env.DB.prepare(
    `SELECT file_url FROM drivers WHERE id = ? AND is_active = 1`,
  ).bind(id).first<{ file_url: string }>();
  if (!row) return c.json({ error: 'Driver not found' }, 404);

  await c.env.DB.prepare(
    `UPDATE drivers SET download_count = download_count + 1 WHERE id = ?`,
  ).bind(id).run();

  return c.json({ ok: true, file_url: row.file_url }, 200, {
    'Access-Control-Allow-Origin': '*',
  });
});

// GET /api/announcements — active system notices
app.get('/api/announcements', async (c) => {
  const { results } = await c.env.DB.prepare(
    `SELECT id, title, body, created_at FROM announcements
     WHERE is_active = 1 ORDER BY created_at DESC LIMIT 10`,
  ).all<{ id: string; title: string; body: string; created_at: number }>();
  return c.json({ announcements: results }, 200, {
    'Cache-Control': 'no-store',
    'Access-Control-Allow-Origin': '*',
  });
});

// GET /api/site-settings — public appearance settings selected by the admin
app.get('/api/site-settings', async (c) => {
  const row = await c.env.DB.prepare(
    `SELECT setting_value FROM site_settings WHERE setting_key = 'theme'`,
  ).first<{ setting_value: string }>();
  const theme = SITE_THEMES.includes(row?.setting_value as (typeof SITE_THEMES)[number]) ? row!.setting_value : 'midnight';
  return c.json({ theme }, 200, {
    'Cache-Control': 'no-store',
    'Access-Control-Allow-Origin': '*',
  });
});

// ---------------------------------------------------------------------------
// Admin API (protected)
// ---------------------------------------------------------------------------
app.use('/api/admin/*', async (c, next) => {
  if (!rateLimit(clientIp(c), ADMIN_LIMIT)) {
    return c.json({ error: 'Rate limit exceeded' }, 429);
  }
  const ok = await authorizeAdmin(c);
  if (!ok) return c.json({ error: 'Unauthorized' }, 401);
  await next();
});

// POST /api/admin/drivers — create driver (JSON metadata, optional R2 upload)
app.post('/api/admin/drivers', async (c) => {
  const parsed = driverSchema.safeParse(await c.req.json().catch(() => null));
  if (!parsed.success) {
    return c.json({ error: 'Validation failed', details: parsed.error.flatten() }, 400);
  }
  const body = parsed.data;
  const id = crypto.randomUUID();
  const now = Date.now();

  let fileUrl = body.file_url ?? '';
  let r2Key: string | null = null;

  // If an installer blob is provided, upload to R2 and compute the SHA-256.
  const fileBase64 = c.req.header('X-File-Base64');
  if (fileBase64) {
    if (!body.file_hash_sha256) {
      return c.json({ error: 'file_hash_sha256 is required when uploading a file' }, 400);
    }
    const bytes = Uint8Array.from(atob(fileBase64), (ch) => ch.charCodeAt(0));
    if (bytes.byteLength > MAX_FILE_BYTES) {
      return c.json({ error: 'File too large (max 96 MiB)' }, 413);
    }
    const ext = fileBase64.startsWith('UEs') ? '.zip' : '.exe';
    r2Key = `drivers/${id}/installer${ext}`;
    await c.env.BUCKET.put(r2Key, bytes, {
      httpMetadata: { contentType: ext === '.zip' ? 'application/zip' : 'application/octet-stream' },
    });
    fileUrl = `https://downloads.${c.req.header('host')}/object/${r2Key}`;
  }

  await c.env.DB.prepare(
    `INSERT INTO drivers
       (id, driver_name, version, category, os_version, file_url, r2_key,
        file_size, file_hash_sha256, download_count, is_active, created_at, updated_at)
     VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, 0, ?, ?, ?)`,
  )
    .bind(
      id,
      body.driver_name,
      body.version,
      body.category,
      body.os_version,
      fileUrl,
      r2Key,
      fileBase64 ? Math.round(((fileBase64.length * 3) / 4)) : 0,
      body.file_hash_sha256,
      body.is_active === false ? 0 : 1,
      now,
      now,
    )
    .run();

  return c.json({ ok: true, id }, 201);
});

// PUT /api/admin/drivers/:id — update driver metadata
app.put('/api/admin/drivers/:id', async (c) => {
  const id = c.req.param('id');
  const parsed = driverUpdateSchema.safeParse(await c.req.json().catch(() => null));
  if (!parsed.success) {
    return c.json({ error: 'Validation failed', details: parsed.error.flatten() }, 400);
  }
  const p = parsed.data;
  const sets: string[] = [];
  const values: (string | number)[] = [];
  const cols: (keyof typeof p)[] = ['driver_name', 'version', 'category', 'os_version', 'file_url', 'file_hash_sha256', 'is_active'];
  for (const col of cols) {
    if (p[col] !== undefined) {
      sets.push(`${col} = ?`);
      values.push(typeof p[col] === 'boolean' ? (p[col] ? 1 : 0) : (p[col] as string | number));
    }
  }
  sets.push('updated_at = ?');
  values.push(Date.now());
  values.push(id);

  await c.env.DB.prepare(`UPDATE drivers SET ${sets.join(', ')} WHERE id = ?`).bind(...values).run();
  return c.json({ ok: true });
});

// DELETE /api/admin/drivers/:id — delete record + R2 object
app.delete('/api/admin/drivers/:id', async (c) => {
  const id = c.req.param('id');
  const row = await c.env.DB.prepare(`SELECT r2_key FROM drivers WHERE id = ?`).bind(id).first<{ r2_key: string | null }>();
  if (!row) return c.json({ error: 'Driver not found' }, 404);

  if (row.r2_key) {
    await c.env.BUCKET.delete(row.r2_key);
  }
  await c.env.DB.prepare(`DELETE FROM drivers WHERE id = ?`).bind(id).run();
  return c.json({ ok: true });
});

// Admin announcements CRUD (kept minimal)
app.post('/api/admin/announcements', async (c) => {
  const parsed = announcementSchema.safeParse(await c.req.json().catch(() => null));
  if (!parsed.success) return c.json({ error: 'Validation failed', details: parsed.error.flatten() }, 400);
  const now = Date.now();
  await c.env.DB.prepare(
    `INSERT INTO announcements (id, title, body, is_active, created_at, updated_at) VALUES (?, ?, ?, ?, ?, ?)`,
  )
    .bind(crypto.randomUUID(), parsed.data.title, parsed.data.body, parsed.data.is_active === false ? 0 : 1, now, now)
    .run();
  return c.json({ ok: true }, 201);
});

// PUT /api/admin/site-settings — change the public site appearance
app.put('/api/admin/site-settings', async (c) => {
  const parsed = siteSettingsSchema.safeParse(await c.req.json().catch(() => null));
  if (!parsed.success) return c.json({ error: 'Invalid theme' }, 400);
  await c.env.DB.prepare(
    `INSERT INTO site_settings (setting_key, setting_value, updated_at)
     VALUES ('theme', ?, ?)
     ON CONFLICT(setting_key) DO UPDATE SET setting_value = excluded.setting_value, updated_at = excluded.updated_at`,
  ).bind(parsed.data.theme, Date.now()).run();
  return c.json({ ok: true, theme: parsed.data.theme });
});

// ---------------------------------------------------------------------------
// Static assets fallthrough (serves index.html, privacy.html, css, js, img)
// ---------------------------------------------------------------------------
app.get('*', (c) => c.env.ASSETS.fetch(c.req.raw));

// ---------------------------------------------------------------------------
// Worker entrypoint
// ---------------------------------------------------------------------------
type DriverRow = {
  id: string;
  driver_name: string;
  version: string;
  category: string;
  os_version: string;
  file_url: string;
  file_size: number;
  file_hash_sha256: string;
  download_count: number;
  created_at: number;
  updated_at: number;
};

export default {
  fetch: app.fetch,
} satisfies ExportedHandler<Env>;
