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
  // Public, non-secret origin used to protect cookie-authenticated admin writes.
  ADMIN_ORIGIN?: string;
  // Secrets — set via `wrangler secret put`:
  ADMIN_API_TOKEN: string;
}

const MAX_FILE_BYTES = 32 * 1024 * 1024; // 32 MiB buffered-upload cap
const MAX_REQUEST_BODY_BYTES = MAX_FILE_BYTES + (512 * 1024);
// New clients use multipart/form-data, so the binary payload stays in the
// request body and never consumes the HTTP header budget. This smaller limit
// is only for the legacy X-File-Base64 compatibility path.
const MAX_LEGACY_BASE64_CHARS = Math.ceil((4 * 1024 * 1024) / 3) * 4;
const ORPHAN_GRACE_MS = 60 * 60 * 1000;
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

const idempotencyKeySchema = z.string().trim().min(8).max(200).regex(/^[A-Za-z0-9._:-]+$/);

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
export const app = new Hono<{ Bindings: Env }>();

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

function readUint16LE(bytes: Uint8Array, offset: number): number {
  return bytes[offset] | (bytes[offset + 1] << 8);
}

function readUint32LE(bytes: Uint8Array, offset: number): number {
  return (
    bytes[offset] |
    (bytes[offset + 1] << 8) |
    (bytes[offset + 2] << 16) |
    (bytes[offset + 3] << 24)
  ) >>> 0;
}

function hasBytes(bytes: Uint8Array, offset: number, length: number): boolean {
  return offset >= 0 && length >= 0 && offset <= bytes.length - length;
}

export function isValidZip(bytes: Uint8Array): boolean {
  // Local-file, empty-archive, and spanning signatures are accepted, but the
  // end-of-central-directory record must also be present and in bounds.
  if (bytes.length < 22 || !hasBytes(bytes, 0, 4)) return false;
  const signature = readUint32LE(bytes, 0);
  if (signature !== 0x04034b50 && signature !== 0x06054b50 && signature !== 0x08074b50) return false;

  const minOffset = Math.max(0, bytes.length - 65_557);
  for (let offset = bytes.length - 22; offset >= minOffset; offset--) {
    if (readUint32LE(bytes, offset) !== 0x06054b50 || !hasBytes(bytes, offset, 22)) continue;
    const commentLength = readUint16LE(bytes, offset + 20);
    if (offset + 22 + commentLength !== bytes.length) continue;
    const diskNumber = readUint16LE(bytes, offset + 4);
    const centralDisk = readUint16LE(bytes, offset + 6);
    const entriesOnDisk = readUint16LE(bytes, offset + 8);
    const totalEntries = readUint16LE(bytes, offset + 10);
    if (diskNumber !== 0 || centralDisk !== 0 || entriesOnDisk !== totalEntries) continue;
    const centralDirectorySize = readUint32LE(bytes, offset + 12);
    const centralDirectoryOffset = readUint32LE(bytes, offset + 16);
    if (centralDirectoryOffset > offset || centralDirectorySize > offset - centralDirectoryOffset) continue;
    if (centralDirectorySize === 0) {
      if (totalEntries !== 0 || centralDirectoryOffset !== 0 || offset !== 0) continue;
      return true;
    }
    if (totalEntries === 0 || centralDirectoryOffset + centralDirectorySize !== offset) continue;

    let entryOffset = centralDirectoryOffset;
    const end = centralDirectoryOffset + centralDirectorySize;
    let entryCount = 0;
    while (entryOffset < end && entryCount < totalEntries) {
      if (!hasBytes(bytes, entryOffset, 46) || readUint32LE(bytes, entryOffset) !== 0x02014b50) break;
      const nameLength = readUint16LE(bytes, entryOffset + 28);
      const extraLength = readUint16LE(bytes, entryOffset + 30);
      const commentLength = readUint16LE(bytes, entryOffset + 32);
      const entryLength = 46 + nameLength + extraLength + commentLength;
      if (entryLength > end - entryOffset || !hasBytes(bytes, entryOffset, entryLength)) break;
      const localOffset = readUint32LE(bytes, entryOffset + 42);
      if (!hasBytes(bytes, localOffset, 30) || readUint32LE(bytes, localOffset) !== 0x04034b50) break;
      const localNameLength = readUint16LE(bytes, localOffset + 26);
      const localExtraLength = readUint16LE(bytes, localOffset + 28);
      if (!hasBytes(bytes, localOffset, 30 + localNameLength + localExtraLength)) break;
      entryOffset += entryLength;
      entryCount++;
    }
    return entryCount === totalEntries && entryOffset === end;
  }
  return false;
}

export function isValidPortableExecutable(bytes: Uint8Array): boolean {
  if (!hasBytes(bytes, 0, 64) || bytes[0] !== 0x4d || bytes[1] !== 0x5a) return false;
  const peOffset = readUint32LE(bytes, 0x3c);
  if (!hasBytes(bytes, peOffset, 24) || readUint32LE(bytes, peOffset) !== 0x00004550) return false;

  const sectionCount = readUint16LE(bytes, peOffset + 6);
  const optionalHeaderSize = readUint16LE(bytes, peOffset + 20);
  const optionalHeaderOffset = peOffset + 24;
  if (sectionCount === 0 || optionalHeaderSize < 2 || !hasBytes(bytes, optionalHeaderOffset, optionalHeaderSize)) return false;

  const optionalMagic = readUint16LE(bytes, optionalHeaderOffset);
  const minimumOptionalHeaderSize = optionalMagic === 0x010b ? 0x60 : optionalMagic === 0x020b ? 0x70 : -1;
  if (minimumOptionalHeaderSize < 0) return false;
  if (optionalHeaderSize < minimumOptionalHeaderSize) return false;

  const sectionTableOffset = optionalHeaderOffset + optionalHeaderSize;
  return hasBytes(bytes, sectionTableOffset, sectionCount * 40);
}

class InstallerValidationError extends Error {}

function decodeBase64File(value: string, legacy = false): Uint8Array {
  const maxChars = legacy ? MAX_LEGACY_BASE64_CHARS : Math.ceil(MAX_FILE_BYTES / 3) * 4;
  if (!value) throw new InstallerValidationError('Invalid base64 file payload');
  if (value.length > maxChars) throw new InstallerValidationError('Invalid file size');
  if (!/^[A-Za-z0-9+/]*={0,2}$/.test(value)) throw new InstallerValidationError('Invalid base64 file payload');
  let decoded: string;
  try {
    decoded = atob(value);
  } catch {
    throw new InstallerValidationError('Invalid base64 file payload');
  }
  if (decoded.length === 0 || decoded.length > MAX_FILE_BYTES) throw new InstallerValidationError('Invalid file size');
  return Uint8Array.from(decoded, (character) => character.charCodeAt(0));
}

async function sha256Hex(bytes: Uint8Array): Promise<string> {
  const digest = await crypto.subtle.digest('SHA-256', bytes.buffer as ArrayBuffer);
  return Array.from(new Uint8Array(digest), (byte) => byte.toString(16).padStart(2, '0')).join('');
}

// This is a container/type sanity check only. It does not replace ClamAV or
// Authenticode verification performed later by the desktop application.
function detectInstallerExtension(bytes: Uint8Array): 'zip' | 'exe' | null {
  if (isValidZip(bytes)) return 'zip';
  if (isValidPortableExecutable(bytes)) return 'exe';
  return null;
}

function validateInstaller(bytes: Uint8Array, fileName: string, claimedContentType?: string): '.zip' | '.exe' {
  const extension = fileName.toLowerCase().match(/\.(zip|exe)$/)?.[1] ?? detectInstallerExtension(bytes);
  if (!extension) throw new InstallerValidationError('Only valid .zip and .exe files are allowed');

  const contentType = claimedContentType?.toLowerCase();
  if (contentType) {
    const allowedTypes = extension === 'zip'
      ? ['application/zip', 'application/x-zip-compressed', 'application/octet-stream']
      : ['application/vnd.microsoft.portable-executable', 'application/x-msdownload', 'application/octet-stream'];
    if (!allowedTypes.includes(contentType)) throw new InstallerValidationError('File MIME type does not match the allowed type');
  }

  if (extension === 'zip' && isValidZip(bytes)) return '.zip';
  if (extension === 'exe' && isValidPortableExecutable(bytes)) return '.exe';
  throw new InstallerValidationError('File content does not match the declared installer type');
}

type CreateDriverRequest = {
  metadata: unknown;
  bytes?: Uint8Array;
  fileName?: string;
  contentType?: string;
};

async function readCreateDriverRequest(c: { req: { header: (name: string) => string | undefined; raw: Request } }): Promise<CreateDriverRequest> {
  const contentType = c.req.header('Content-Type')?.toLowerCase() ?? '';
  if (contentType.startsWith('multipart/form-data')) {
    const form = await c.req.raw.formData();
    const metadataRaw = form.get('metadata');
    if (typeof metadataRaw !== 'string') throw new InstallerValidationError('Missing driver metadata');
    const file = form.get('file');
    if (!file || typeof file === 'string' || typeof (file as File).arrayBuffer !== 'function') {
      return { metadata: JSON.parse(metadataRaw) };
    }
    const fileObject = file as File;
    if (fileObject.size > MAX_FILE_BYTES) throw new InstallerValidationError('Invalid file size');
    const bytes = new Uint8Array(await fileObject.arrayBuffer());
    if (bytes.byteLength > MAX_FILE_BYTES) throw new InstallerValidationError('Invalid file size');
    return { metadata: JSON.parse(metadataRaw), bytes, fileName: fileObject.name, contentType: fileObject.type };
  }

  const raw = await c.req.raw.json().catch(() => null) as Record<string, unknown> | null;
  const legacyBase64 = c.req.header('X-File-Base64') ?? (typeof raw?.file_base64 === 'string' ? raw.file_base64 : undefined);
  if (!legacyBase64) return { metadata: raw };
  const bytes = decodeBase64File(legacyBase64, Boolean(c.req.header('X-File-Base64')));
  const encodedName = c.req.header('X-File-Name-B64');
  let fileName = c.req.header('X-File-Name') ?? (typeof raw?.file_name === 'string' ? raw.file_name : '');
  if (!fileName && encodedName) {
    try { fileName = new TextDecoder().decode(Uint8Array.from(atob(encodedName), (ch) => ch.charCodeAt(0))); } catch { fileName = ''; }
  }
  return {
    metadata: raw,
    bytes,
    fileName,
    contentType: c.req.header('X-File-Type') ?? (typeof raw?.file_type === 'string' ? raw.file_type : undefined),
  };
}

function requestId(c: { req: { header: (name: string) => string | undefined } }): string {
  return c.req.header('CF-Ray') ?? crypto.randomUUID();
}

async function recordCleanupFailure(env: Env, requestIdValue: string, r2Key: string, error: string): Promise<void> {
  try {
    await env.DB.prepare(
      `INSERT INTO r2_cleanup_failures (r2_key, request_id, first_seen_at, last_seen_at, attempts, last_error)
       VALUES (?, ?, ?, ?, 1, ?)
       ON CONFLICT(r2_key) DO UPDATE SET last_seen_at = excluded.last_seen_at,
       attempts = r2_cleanup_failures.attempts + 1, last_error = excluded.last_error, request_id = excluded.request_id`,
    ).bind(r2Key, requestIdValue, Date.now(), Date.now(), error.slice(0, 500)).run();
  } catch (recordError) {
    console.error(JSON.stringify({ message: 'failed to persist R2 cleanup failure', request_id: requestIdValue, r2_key: r2Key, error: String(recordError) }));
  }
}

async function acquireReconciliationLease(env: Env, now: number): Promise<string | null> {
  const holder = crypto.randomUUID();
  const expiresAt = now + 5 * 60 * 1000;
  await env.DB.prepare(
    `INSERT INTO reconciliation_leases (lease_name, holder, expires_at)
     VALUES ('r2-reconciliation', ?, ?)
     ON CONFLICT(lease_name) DO UPDATE SET holder = excluded.holder, expires_at = excluded.expires_at
     WHERE reconciliation_leases.expires_at <= ?`,
  ).bind(holder, expiresAt, now).run();
  const lease = await env.DB.prepare(
    `SELECT holder FROM reconciliation_leases WHERE lease_name = 'r2-reconciliation'`,
  ).first<{ holder: string }>();
  return lease?.holder === holder ? holder : null;
}

async function releaseReconciliationLease(env: Env, holder: string): Promise<void> {
  await env.DB.prepare(
    `DELETE FROM reconciliation_leases WHERE lease_name = 'r2-reconciliation' AND holder = ?`,
  ).bind(holder).run();
}

export async function reconcileOrphanedR2(env: Env, now = Date.now()): Promise<number> {
  const leaseHolder = await acquireReconciliationLease(env, now);
  if (!leaseHolder) return 0;

  try {
    const [driverRows, intentRows] = await Promise.all([
      env.DB.prepare('SELECT r2_key FROM drivers WHERE r2_key IS NOT NULL').all<{ r2_key: string }>(),
      env.DB.prepare(
        `SELECT id, r2_key, request_id, created_at, updated_at
         FROM driver_upload_intents WHERE status = 'pending'`,
      ).all<{ id: string; r2_key: string; request_id: string; created_at: number; updated_at: number }>(),
    ]);
    const activeKeys = new Set((driverRows.results ?? []).map((row) => row.r2_key));
    const pendingIntents = intentRows.results ?? [];
    const pendingKeys = new Set(pendingIntents.map((intent) => intent.r2_key));
    const listedObjects = new Map<string, R2Object>();
    let cursor: string | undefined;
    do {
      const page = await env.BUCKET.list({ prefix: 'drivers/', limit: 1000, include: ['customMetadata'], ...(cursor ? { cursor } : {}) });
      for (const object of page.objects) listedObjects.set(object.key, object);
      cursor = page.truncated ? page.cursor : undefined;
    } while (cursor);

    let removed = 0;
    for (const intent of pendingIntents) {
      const object = listedObjects.get(intent.r2_key);
      const objectUploadedAt = object?.customMetadata?.uploaded_at ? Number(object.customMetadata.uploaded_at) : object?.uploaded.getTime() ?? 0;
      const ageStart = Math.max(intent.updated_at, Number.isFinite(objectUploadedAt) ? objectUploadedAt : 0);
      if (now - ageStart < ORPHAN_GRACE_MS) continue;

      if (activeKeys.has(intent.r2_key)) {
        await env.DB.prepare(`UPDATE driver_upload_intents SET status = 'completed', updated_at = ? WHERE id = ?`)
          .bind(now, intent.id).run();
        continue;
      }

      if (object) {
        try {
          await env.BUCKET.delete(object.key);
          removed++;
        } catch (error) {
          await recordCleanupFailure(env, intent.request_id, object.key, String(error));
          continue;
        }
      }
      await env.DB.prepare(
        `UPDATE driver_upload_intents SET status = 'failed', updated_at = ?, last_error = ? WHERE id = ?`,
      ).bind(now, object ? 'Expired orphan removed' : 'Expired intent without R2 object', intent.id).run();
    }

    for (const object of listedObjects.values()) {
      if (activeKeys.has(object.key) || pendingKeys.has(object.key)) continue;
      const uploadedAt = object.customMetadata?.uploaded_at ? Number(object.customMetadata.uploaded_at) : object.uploaded.getTime();
      if (!Number.isFinite(uploadedAt) || now - uploadedAt < ORPHAN_GRACE_MS) continue;
      try {
        await env.BUCKET.delete(object.key);
        removed++;
      } catch (error) {
        await recordCleanupFailure(env, crypto.randomUUID(), object.key, String(error));
      }
    }
    return removed;
  } finally {
    await releaseReconciliationLease(env, leaseHolder);
  }
}

function expectedAdminOrigin(origin: string | undefined, configuredOrigin: string | undefined): boolean {
  if (!origin || origin === 'null' || !configuredOrigin) return false;
  try {
    return new URL(origin).origin === new URL(configuredOrigin).origin;
  } catch {
    return false;
  }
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
    ? await releaseResponse.json<{
        body?: string | null;
        prerelease?: boolean;
        assets?: Array<{ name: string; browser_download_url: string; size: number }>;
      }>()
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
    release_notes: releaseJson?.body ?? null,
    prerelease: releaseJson?.prerelease ?? null,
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

  const isStateChanging = ['POST', 'PUT', 'PATCH', 'DELETE'].includes(c.req.method);
  const hasBearer = /^Bearer\s+.+$/i.test(c.req.header('Authorization') ?? '');
  const hasAccessCookie = /(?:^|;\s*)CF_Authorization=([^;]+)/.test(c.req.header('Cookie') ?? '');
  if (isStateChanging && hasAccessCookie && !hasBearer && !expectedAdminOrigin(c.req.header('Origin'), c.env.ADMIN_ORIGIN)) {
    return c.json({ error: 'Origin not allowed for cookie-authenticated admin write' }, 403);
  }

  const ok = await authorizeAdmin(c);
  if (!ok) return c.json({ error: 'Unauthorized' }, 401);
  await next();
});

// POST /api/admin/drivers — create driver (JSON metadata or multipart upload)
app.post('/api/admin/drivers', async (c) => {
  const contentLength = Number(c.req.header('Content-Length'));
  if (Number.isFinite(contentLength) && contentLength > MAX_REQUEST_BODY_BYTES) {
    return c.json({ error: 'Invalid file size' }, 413);
  }

  let request: CreateDriverRequest;
  try {
    request = await readCreateDriverRequest(c);
  } catch (error) {
    if (error instanceof InstallerValidationError) {
      return c.json({ error: error.message }, error.message === 'Invalid file size' ? 413 : 400);
    }
    return c.json({ error: 'Invalid request body' }, 400);
  }

  const parsed = driverSchema.safeParse(request.metadata);
  if (!parsed.success) return c.json({ error: 'Validation failed', details: parsed.error.flatten() }, 400);
  const body = parsed.data;
  const idempotencyHeader = c.req.header('Idempotency-Key');
  const idempotencyKey = idempotencyHeader ? idempotencyKeySchema.safeParse(idempotencyHeader).data : null;
  if (idempotencyHeader && !idempotencyKey) return c.json({ error: 'Invalid Idempotency-Key' }, 400);
  if (idempotencyKey) {
    const existing = await c.env.DB.prepare('SELECT id, file_url FROM drivers WHERE idempotency_key = ?')
      .bind(idempotencyKey).first<{ id: string; file_url: string }>();
    if (existing) return c.json({ ok: true, id: existing.id, file_url: existing.file_url, replayed: true }, 200);
  }

  const id = crypto.randomUUID();
  const now = Date.now();
  const currentRequestId = requestId(c);
  let fileUrl = body.file_url ?? '';
  let r2Key: string | null = null;

  if (request.bytes) {
    let uploaded = false;
    let intentCreated = false;
    try {
      const bytes = request.bytes;
      const ext = validateInstaller(bytes, request.fileName ?? '', request.contentType);
      const actualHash = await sha256Hex(bytes);
      if (actualHash !== body.file_hash_sha256.toLowerCase()) {
        return c.json({ error: 'SHA-256 does not match the uploaded file' }, 400);
      }

      r2Key = `drivers/${id}/installer${ext}`;
      await c.env.DB.prepare(
        `INSERT INTO driver_upload_intents
           (id, idempotency_key, driver_name, version, category, os_version, file_url, r2_key,
            file_size, file_hash_sha256, is_active, request_id, status, created_at, updated_at)
         VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, 'pending', ?, ?)`,
      ).bind(
        id, idempotencyKey, body.driver_name, body.version, body.category, body.os_version,
        `https://downloads.${c.req.header('host')}/object/${r2Key}`, r2Key, bytes.byteLength,
        actualHash, body.is_active === false ? 0 : 1, currentRequestId, now, now,
      ).run();
      intentCreated = true;

      await c.env.BUCKET.put(r2Key, bytes, {
        httpMetadata: { contentType: ext === '.zip' ? 'application/zip' : 'application/octet-stream' },
        customMetadata: { request_id: currentRequestId, uploaded_at: String(now) },
      });
      uploaded = true;
      fileUrl = `https://downloads.${c.req.header('host')}/object/${r2Key}`;

      const insertDriver = c.env.DB.prepare(
        `INSERT INTO drivers
           (id, driver_name, version, category, os_version, file_url, r2_key,
            file_size, file_hash_sha256, idempotency_key, download_count, is_active, created_at, updated_at)
         VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, 0, ?, ?, ?)`,
      ).bind(
        id, body.driver_name, body.version, body.category, body.os_version, fileUrl, r2Key,
        bytes.byteLength, actualHash, idempotencyKey, body.is_active === false ? 0 : 1, now, now,
      );
      const completeIntent = c.env.DB.prepare(
        `UPDATE driver_upload_intents SET status = 'completed', updated_at = ? WHERE id = ?`,
      ).bind(now, id);
      await c.env.DB.batch([insertDriver, completeIntent]);

      return c.json({ ok: true, id }, 201);
    } catch (error) {
      if (r2Key && uploaded) {
        try {
          await c.env.BUCKET.delete(r2Key);
        } catch (cleanupError) {
          const cleanupMessage = cleanupError instanceof Error ? cleanupError.message : String(cleanupError);
          console.error(JSON.stringify({ message: 'failed to clean up R2 object after driver upload failure', request_id: currentRequestId, r2_key: r2Key, error: cleanupMessage }));
          await recordCleanupFailure(c.env, currentRequestId, r2Key, cleanupMessage);
        }
      }
      if (!intentCreated && r2Key) {
        console.error(JSON.stringify({ message: 'upload intent was not created; R2 upload was not attempted', request_id: currentRequestId, r2_key: r2Key }));
      }
      if (error instanceof InstallerValidationError) {
        return c.json({ error: error.message }, error.message === 'Invalid file size' ? 413 : 400);
      }
      const errorMessage = error instanceof Error ? error.message : String(error);
      console.error(JSON.stringify({ message: 'driver upload failed', request_id: currentRequestId, r2_key: r2Key, error: errorMessage }));
      return c.json({ error: 'Driver upload failed' }, 500);
    }
  }

  await c.env.DB.prepare(
    `INSERT INTO drivers
       (id, driver_name, version, category, os_version, file_url, r2_key,
        file_size, file_hash_sha256, idempotency_key, download_count, is_active, created_at, updated_at)
     VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, 0, ?, ?, ?)`,
  ).bind(
    id, body.driver_name, body.version, body.category, body.os_version, fileUrl, r2Key,
    0, body.file_hash_sha256.toLowerCase(), idempotencyKey, body.is_active === false ? 0 : 1, now, now,
  ).run();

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

// POST /api/admin/reconcile-r2 — repair stale R2 objects without touching active drivers
app.post('/api/admin/reconcile-r2', async (c) => {
  const removed = await reconcileOrphanedR2(c.env);
  return c.json({ ok: true, removed });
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
  scheduled(_controller: ScheduledController, env: Env, ctx: ExecutionContext) {
    ctx.waitUntil(reconcileOrphanedR2(env));
  },
} satisfies ExportedHandler<Env>;
