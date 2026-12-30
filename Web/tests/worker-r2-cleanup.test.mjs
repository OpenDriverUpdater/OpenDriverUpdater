import assert from 'node:assert/strict';
import test from 'node:test';
import worker, { app, isValidPortableExecutable, isValidZip, reconcileOrphanedR2 } from '../src/worker.ts';

function u16(bytes, offset, value) { bytes[offset] = value & 0xff; bytes[offset + 1] = value >> 8; }
function u32(bytes, offset, value) {
  bytes[offset] = value & 0xff; bytes[offset + 1] = (value >> 8) & 0xff;
  bytes[offset + 2] = (value >> 16) & 0xff; bytes[offset + 3] = (value >> 24) & 0xff;
}

function emptyZip(comment = '') {
  const bytes = new Uint8Array(22 + Buffer.byteLength(comment));
  u32(bytes, 0, 0x06054b50);
  u16(bytes, 20, Buffer.byteLength(comment));
  bytes.set(Buffer.from(comment), 22);
  return bytes;
}

function pe(magic) {
  const bytes = new Uint8Array(512);
  bytes[0] = 0x4d; bytes[1] = 0x5a; u32(bytes, 0x3c, 0x80);
  u32(bytes, 0x80, 0x00004550); u16(bytes, 0x86, 1);
  u16(bytes, 0x94, magic === 0x10b ? 0xe0 : 0xf0); u16(bytes, 0x98, magic);
  return bytes;
}

async function sha256(bytes) {
  const digest = await crypto.subtle.digest('SHA-256', bytes);
  return Array.from(new Uint8Array(digest), (byte) => byte.toString(16).padStart(2, '0')).join('');
}

class MemoryD1 {
  rows = new Map();
  intents = new Map();
  lease = null;
  failWrites = false;
  failBatch = false;
  prepare(sql) {
    const statement = (...args) => ({ _sql: sql, _args: args,
      first: async () => this.first(sql, args),
      all: async () => this.all(sql),
      run: async () => this.run(sql, args) });
    const all = async () => ({ results: [...this.rows.values()].filter((row) => row.r2_key) });
    return { all, first: async () => this.first(sql, []), bind: (...args) => statement(...args) };
  }
  async first(sql, args) {
    if (sql.includes('idempotency_key') && sql.includes('FROM drivers')) return [...this.rows.values()].find((row) => row.idempotency_key === args[0]) ?? null;
    if (sql.includes('SELECT holder')) return this.lease;
    if (sql.includes('SELECT r2_key FROM drivers')) return this.rows.get(args[0]) ?? null;
    return null;
  }
  async all(sql) {
    if (sql.includes('driver_upload_intents')) return { results: [...this.intents.values()].filter((intent) => intent.status === 'pending') };
    return { results: [...this.rows.values()].filter((row) => row.r2_key) };
  }
  async run(sql, args) {
    if (this.failWrites && (sql.includes('INSERT INTO drivers') || sql.includes("SET status = 'completed'"))) throw new Error('injected D1 write failure');
    if (sql.includes('INSERT INTO drivers')) {
      const [id, driver_name, version, category, os_version, file_url, r2_key, file_size, file_hash_sha256, idempotency_key] = args;
      this.rows.set(id, { id, driver_name, version, category, os_version, file_url, r2_key, file_size, file_hash_sha256, idempotency_key });
    } else if (sql.includes('INSERT INTO driver_upload_intents')) {
      const [id, idempotency_key, driver_name, version, category, os_version, file_url, r2_key, file_size, file_hash_sha256, is_active, request_id, , created_at, updated_at] = args;
      this.intents.set(id, { id, idempotency_key, driver_name, version, category, os_version, file_url, r2_key, file_size, file_hash_sha256, is_active, request_id, status: 'pending', created_at, updated_at });
    } else if (sql.includes('INSERT INTO reconciliation_leases')) {
      const [holder, expiresAt, now] = args;
      if (!this.lease || this.lease.expires_at <= now) this.lease = { holder, expires_at: expiresAt };
    } else if (sql.includes('UPDATE driver_upload_intents')) {
      const [updated_at, value, id] = args;
      const intent = this.intents.get(id);
      if (intent) { intent.updated_at = updated_at; if (sql.includes("status = 'completed'")) intent.status = 'completed'; else { intent.status = 'failed'; intent.last_error = value; } }
    } else if (sql.includes('DELETE FROM reconciliation_leases')) {
      if (this.lease?.holder === args[0]) this.lease = null;
    }
    return { success: true };
  }
  async batch(statements) {
    if (this.failBatch) throw new Error('injected D1 batch failure');
    for (const statement of statements) await this.run(statement._sql, statement._args);
    return statements.map(() => ({ success: true }));
  }
}

class MemoryR2 {
  objects = new Map();
  failNextDelete = false;
  async put(key, value, options = {}) { this.objects.set(key, { value, customMetadata: options.customMetadata, uploaded: new Date() }); }
  async delete(key) {
    if (this.failNextDelete) { this.failNextDelete = false; throw new Error('injected R2 delete failure'); }
    this.objects.delete(key);
  }
  async list() { return { objects: [...this.objects.entries()].map(([key, object]) => ({ key, ...object })), truncated: false }; }
}

function env(db, bucket) {
  return { DB: db, BUCKET: bucket, ASSETS: { fetch: async () => new Response('not used', { status: 404 }) },
    TEAM_DOMAIN: '', ACCESS_AUD: '', ADMIN_API_TOKEN: 'local-test-token', ADMIN_ORIGIN: 'https://odu.crty-dev.com' };
}
function metadata(hash) {
  return { driver_name: 'Test driver', version: '0.0.0-test', category: 'OTHER', os_version: 'local-test', file_hash_sha256: hash };
}
function multipartRequest(bytes, hash, key, filename = 'installer.zip') {
  const form = new FormData();
  form.append('metadata', JSON.stringify(metadata(hash)));
  form.append('file', new Blob([bytes], { type: 'application/zip' }), filename);
  return new Request('https://odu.crty-dev.com/api/admin/drivers', {
    method: 'POST', headers: { Authorization: 'Bearer local-test-token', 'Idempotency-Key': key }, body: form,
  });
}

test('ZIP validation accepts empty/commented archives and rejects malformed candidates', () => {
  assert.equal(isValidZip(emptyZip()), true);
  assert.equal(isValidZip(emptyZip('comment with fake PK\\x05\\x06 marker')), true);
  const wrongCount = emptyZip(); u16(wrongCount, 8, 1); u16(wrongCount, 10, 1);
  assert.equal(isValidZip(wrongCount), false);
  const badDirectory = emptyZip(); u32(badDirectory, 12, 46); u16(badDirectory, 8, 1); u16(badDirectory, 10, 1);
  assert.equal(isValidZip(badDirectory), false);
});

test('PE validation accepts PE32 and PE32+ and rejects unknown optional headers', () => {
  assert.equal(isValidPortableExecutable(pe(0x10b)), true);
  assert.equal(isValidPortableExecutable(pe(0x20b)), true);
  assert.equal(isValidPortableExecutable(pe(0x999)), false);
});

test('release endpoint adds complete website notes without changing desktop response fields', async (t) => {
  const repo = 'https://github.com/OpenDriverUpdater/OpenDriverUpdater/releases';
  const tag = 'v9.9.9-alpha';
  const date = '2027-01-02T03:04:05Z';
  const file = `OpenDriverUpdater-${tag}-win-x64-setup.exe`;
  const checksum = `${'a'.repeat(64)}  ${file}`;
  const notes = `Unsigned alpha.\n${'Full release details '.repeat(20)}Final note.`;
  const asset = { name: file, size: 12345, browser_download_url: `${repo}/download/${tag}/${file}` };
  t.mock.method(globalThis, 'fetch', async (url) => {
    if (url === `${repo}.atom`) {
      return new Response(`<entry><updated>${date}</updated><link href="${repo}/tag/${tag}"/><title>Test release</title></entry>`);
    }
    if (url === `${repo}/download/${tag}/SHA256SUMS.txt`) return new Response(checksum);
    if (url === `https://api.github.com/repos/OpenDriverUpdater/OpenDriverUpdater/releases/tags/${tag}`) {
      return Response.json({ body: notes, prerelease: true, assets: [asset] });
    }
    throw new Error(`Unexpected fetch: ${url}`);
  });
  const response = await app.fetch(new Request('https://odu.crty-dev.com/api/releases/latest'));
  assert.equal(response.status, 200);
  assert.deepEqual(await response.json(), {
    tag_name: tag,
    body: `Test release is available from the official OpenDriverUpdater release server.\n\nSHA256 checksums:\n${checksum}`,
    release_notes: notes,
    prerelease: true,
    html_url: `${repo}/tag/${tag}`,
    published_at: date,
    assets: [asset],
  });
});

test('multipart upload supports Unicode filenames and idempotency without header payloads', async () => {
  const archive = emptyZip(); const db = new MemoryD1(); const bucket = new MemoryR2();
  const key = 'retry-unicode-001';
  const first = await app.fetch(multipartRequest(archive, await sha256(archive), key, 'sürücü paketi.zip'), env(db, bucket));
  assert.equal(first.status, 201); assert.equal(bucket.objects.size, 1);
  const retry = await app.fetch(multipartRequest(archive, await sha256(archive), key, 'sürücü paketi.zip'), env(db, bucket));
  assert.equal(retry.status, 200); assert.equal((await retry.json()).replayed, true); assert.equal(bucket.objects.size, 1);
});

test('request and file limits return 413 before upload', async () => {
  const db = new MemoryD1(); const bucket = new MemoryR2();
  const tooLargeRequest = new Request('https://odu.crty-dev.com/api/admin/drivers', {
    method: 'POST', headers: { Authorization: 'Bearer local-test-token', 'Content-Length': String(33 * 1024 * 1024) }, body: '{}',
  });
  const response = await app.fetch(tooLargeRequest, env(db, bucket));
  assert.equal(response.status, 413);
  assert.equal(bucket.objects.size, 0);

  const form = new FormData();
  form.append('metadata', JSON.stringify(metadata('0'.repeat(64))));
  form.append('file', new Blob([new Uint8Array((32 * 1024 * 1024) + 1)], { type: 'application/zip' }), 'too-large.zip');
  const fileResponse = await app.fetch(new Request('https://odu.crty-dev.com/api/admin/drivers', {
    method: 'POST', headers: { Authorization: 'Bearer local-test-token' }, body: form,
  }), env(db, bucket));
  assert.equal(fileResponse.status, 413);
  assert.equal(bucket.objects.size, 0);
});

test('failed upload intent prevents R2 upload', async () => {
  const archive = emptyZip(); const db = new MemoryD1(); const bucket = new MemoryR2();
  db.failWrites = true;
  const response = await app.fetch(multipartRequest(archive, await sha256(archive), 'intent-failure-001'), env(db, bucket));
  assert.equal(response.status, 500);
  assert.equal(bucket.objects.size, 0);
});

test('legacy admin upload without filename infers the validated type', async () => {
  const archive = emptyZip(); const db = new MemoryD1(); const bucket = new MemoryR2();
  const request = new Request('https://odu.crty-dev.com/api/admin/drivers', {
    method: 'POST', headers: { Authorization: 'Bearer local-test-token', 'Content-Type': 'application/json', 'X-File-Base64': Buffer.from(archive).toString('base64') },
    body: JSON.stringify(metadata(await sha256(archive))),
  });
  const response = await app.fetch(request, env(db, bucket));
  assert.equal(response.status, 201); assert.match([...bucket.objects.keys()][0], /\.zip$/);
});

test('D1 failure plus R2 cleanup failure leaves an object that reconciliation removes', async () => {
  const archive = emptyZip(); const db = new MemoryD1(); db.failBatch = true; const bucket = new MemoryR2(); bucket.failNextDelete = true;
  const logged = []; const originalError = console.error; console.error = (...args) => logged.push(args.join(' '));
  try {
    const response = await app.fetch(multipartRequest(archive, await sha256(archive), 'cleanup-failure-001'), env(db, bucket));
    assert.equal(response.status, 500); assert.equal(bucket.objects.size, 1); assert.match(logged.join('\n'), /failed to clean up R2 object/);
    assert.equal(await reconcileOrphanedR2(env(db, bucket), Date.now() + 61 * 60 * 1000), 1); assert.equal(bucket.objects.size, 0);
  } finally { console.error = originalError; }
});

test('reconciliation never removes an active driver object and respects the grace period', async () => {
  const db = new MemoryD1(); const bucket = new MemoryR2();
  db.rows.set('active', { id: 'active', r2_key: 'drivers/active/installer.zip' });
  bucket.objects.set('drivers/active/installer.zip', { uploaded: new Date(0), customMetadata: { uploaded_at: '0' } });
  bucket.objects.set('drivers/orphan/installer.zip', { uploaded: new Date(0), customMetadata: { uploaded_at: '0' } });
  bucket.objects.set('drivers/new/installer.zip', { uploaded: new Date(), customMetadata: { uploaded_at: String(Date.now()) } });
  assert.equal(await reconcileOrphanedR2(env(db, bucket), Date.now()), 1);
  assert.equal(bucket.objects.has('drivers/active/installer.zip'), true);
  assert.equal(bucket.objects.has('drivers/orphan/installer.zip'), false);
  assert.equal(bucket.objects.has('drivers/new/installer.zip'), true);
});

test('reconciliation preserves passive driver references and uses a lease for concurrent runs', async () => {
  const db = new MemoryD1(); const bucket = new MemoryR2();
  db.rows.set('passive', { id: 'passive', r2_key: 'drivers/passive/installer.zip' });
  bucket.objects.set('drivers/passive/installer.zip', { uploaded: new Date(0), customMetadata: { uploaded_at: '0' } });
  const first = await reconcileOrphanedR2(env(db, bucket), Date.now() + 61 * 60 * 1000);
  const second = await reconcileOrphanedR2(env(db, bucket), Date.now() + 61 * 60 * 1000);
  assert.equal(first, 0); assert.equal(second, 0);
  assert.equal(bucket.objects.has('drivers/passive/installer.zip'), true);
});

test('scheduled handler invokes reconciliation without production bindings', async () => {
  const db = new MemoryD1(); const bucket = new MemoryR2();
  let waited = false;
  let scheduledPromise;
  worker.scheduled({}, env(db, bucket), { waitUntil(promise) { waited = true; scheduledPromise = promise; return promise; } });
  await scheduledPromise;
  assert.equal(waited, true);
});
