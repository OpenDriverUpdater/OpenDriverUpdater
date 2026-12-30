import assert from 'node:assert/strict';
import test from 'node:test';
import { app } from '../src/worker.ts';

class FailingD1 {
  prepare() {
    return {
      bind: () => ({
        run: async () => {
          throw new Error('injected D1 write failure');
        },
      }),
    };
  }
}

class FailingDeleteR2 {
  objects = new Map();

  async put(key, value) {
    this.objects.set(key, value);
  }

  async delete() {
    throw new Error('injected R2 delete failure');
  }
}

async function sha256Hex(bytes) {
  const digest = await crypto.subtle.digest('SHA-256', bytes);
  return Array.from(new Uint8Array(digest), (byte) => byte.toString(16).padStart(2, '0')).join('');
}

test('D1 failure plus R2 cleanup failure returns 500, logs cleanup failure, and leaves the object', async () => {
  const archive = new Uint8Array([
    0x50, 0x4b, 0x05, 0x06,
    0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
  ]);
  const bucket = new FailingDeleteR2();
  const logged = [];
  const originalError = console.error;
  console.error = (...args) => logged.push(args.join(' '));

  try {
    const request = new Request('https://odu.crty-dev.com/api/admin/drivers', {
      method: 'POST',
      headers: {
        Authorization: 'Bearer local-test-token',
        'Content-Type': 'application/json',
        'X-File-Base64': Buffer.from(archive).toString('base64'),
        'X-File-Name': 'cleanup-test.zip',
        'X-File-Type': 'application/zip',
      },
      body: JSON.stringify({
        driver_name: 'Cleanup failure test',
        version: '0.0.0-test',
        category: 'OTHER',
        os_version: 'local-test',
        file_hash_sha256: await sha256Hex(archive),
      }),
    });

    const response = await app.fetch(request, {
      DB: new FailingD1(),
      BUCKET: bucket,
      ASSETS: { fetch: async () => new Response('not used', { status: 404 }) },
      TEAM_DOMAIN: '',
      ACCESS_AUD: '',
      ADMIN_API_TOKEN: 'local-test-token',
      ADMIN_ORIGIN: 'https://odu.crty-dev.com',
    });

    assert.equal(response.status, 500);
    assert.equal(bucket.objects.size, 1, 'the object remains when cleanup itself fails');
    const output = logged.join('\n');
    assert.match(output, /driver upload failed/);
    assert.match(output, /failed to clean up R2 object/);
    assert.match(output, /injected R2 delete failure/);
  } finally {
    console.error = originalError;
  }
});
