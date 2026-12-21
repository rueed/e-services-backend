import { createTab } from '../ResponseEncryption.mjs';
import { spawn } from 'node:child_process';
import { createInterface } from 'node:readline';
import https from 'node:https';
import assert from 'node:assert/strict';

const host = spawn('dotnet', ['Scripts/Encryption/bin/Release/net10.0/Encryption.dll'],
  { stdio: ['ignore', 'pipe', 'inherit'], windowsHide: true });
const timeout = setTimeout(() => host.kill(), 30000);
try {
  let url, pin;
  for await (const line of createInterface({ input: host.stdout })) {
    if (line.startsWith('READY ')) {
      [, url, pin] = line.split(' ');
      break;
    }
  }
  assert.ok(url);
  const a = await createTab(), b = await createTab();
  function call(path, key = a.header, method = 'GET', extra = {}) {
    const headers = { Origin: 'https://localhost:5173', ...extra };
    if (key) headers['X-Response-Key'] = key;
    return new Promise((resolve, reject) => {
      const req = https.request(url + '/api/' + path, { method, headers, agent: false, rejectUnauthorized: false }, res => {
        assert.equal(res.socket.getPeerCertificate().fingerprint256.replaceAll(':', ''), pin);
        let body = '';
        res.on('data', chunk => body += chunk);
        res.on('end', () => resolve({ status: res.statusCode, headers: res.headers, body }));
      });
      req.on('error', reject);
      req.end(method === 'POST' ? '{}' : undefined);
    });
  }
  for (const key of ['', 'bad', '!'.repeat(392), 'A'.repeat(392)]) {
    const invalid = await call('test', key);
    assert.equal(invalid.status, 400);
    assert.equal(invalid.body, '');
    assert.ok(!invalid.headers['set-cookie']);
  }
  const [one, two, other] = await Promise.all([call('test'), call('test'), call('test', b.header)]);
  assert.equal(one.status, 201);
  assert.match(one.headers['set-cookie'][0], /httponly/i);
  assert.equal(one.headers['x-session-id'], 'selector');
  assert.equal(one.headers['access-control-allow-credentials'], 'true');
  assert.equal(one.headers['cache-control'], 'no-store');
  assert.ok(!one.body.includes('private'));
  assert.notEqual(one.body, two.body);
  assert.deepEqual(await a.open(JSON.parse(one.body)), { value: 'private' });
  assert.deepEqual(await b.open(JSON.parse(other.body)), { value: 'private' });
  await assert.rejects(b.open(JSON.parse(one.body)));
  const parts = JSON.parse(one.body).data.split('.');
  parts[4] = (parts[4][0] === 'A' ? 'B' : 'A') + parts[4].slice(1);
  await assert.rejects(a.open({ data: parts.join('.') }));
  const error = await call('error');
  assert.equal(error.status, 400);
  assert.equal((await a.open(JSON.parse(error.body))).message, 'test error');
  const partial = await call('partial');
  assert.equal(partial.status, 500);
  assert.deepEqual(await a.open(JSON.parse(partial.body)), { message: 'Something went wrong.' });
  const login = await call('auth/login', a.header, 'POST', { 'X-CSRF': '1', 'Content-Type': 'application/json' });
  assert.equal(login.status, 400);
  assert.ok((await a.open(JSON.parse(login.body))).errors);
  assert.equal((await call('auth/login', a.header, 'POST')).status, 403);
  assert.equal((await call('auth/me')).status, 401);
  const preflight = await call('auth/login', '', 'OPTIONS', {
    'Access-Control-Request-Method': 'POST', 'Access-Control-Request-Headers': 'x-response-key,x-csrf,content-type'
  });
  assert.equal(preflight.status, 204);
  assert.match(preflight.headers['access-control-allow-headers'], /x-response-key/i);
  const empty = await call('empty');
  assert.equal(empty.status, 204);
  assert.equal(empty.body, '');
  assert.equal((await call('file')).body, 'download');
  console.log('PASS: bootstrap, Web Crypto, independent tabs, integrity, cookies, CORS, CSRF, auth, errors, 204, download');
} finally {
  clearTimeout(timeout);
  host.kill();
}
