import { createTab } from './ResponseEncryption.mjs';
const transport = await createTab();
import assert from 'node:assert/strict';
import { createHmac, pbkdf2Sync, randomBytes } from 'node:crypto';
import { spawn, spawnSync } from 'node:child_process';
import { once } from 'node:events';
import { setTimeout as sleep } from 'node:timers/promises';
import https from 'node:https';

process.chdir(new URL('..', import.meta.url).pathname.replace(/^\/(\w:)/, '$1').replaceAll('/', '\\'));
const auditDatabase = process.argv[2];
if (auditDatabase) assert.match(auditDatabase, /^PerformanceAuditTest_\d{8}_\d{4}$/);
const database = auditDatabase || 'PerformanceDb_ServiceManagementTest_20261219';
const instance = process.env.HUB_TEST_INSTANCE || 'MSSQLLocalDB';
assert.match(instance, /^[a-zA-Z0-9_]+$/);
const sqlServer = '(localdb)\\' + instance;
const connection = 'Server=' + sqlServer + ';Database=' + database + ';Integrated Security=True;TrustServerCertificate=True';
const url = 'https://localhost:17428';
// Test harness only: Kestrel's ephemeral localhost certificate is self-signed.
// This agent is used exclusively for requests to the isolated local test server.
const localTestAgent = new https.Agent({ rejectUnauthorized: false });
const realTabs = process.argv[3] === '--real-tabs';
if (realTabs) assert.ok(auditDatabase && process.env.BROWSER_TEST_ROOT, 'Specify an isolated audit test DB and BROWSER_TEST_ROOT');
const origin = realTabs ? 'https://localhost:17429' : 'https://localhost:5173';
const password = randomBytes(24).toString('hex');
const salt = randomBytes(16);
const header = Buffer.alloc(13);
header[0] = 1;
header.writeUInt32BE(2, 1);
header.writeUInt32BE(100000, 5);
header.writeUInt32BE(salt.length, 9);
const passwordHash = Buffer.concat([header, salt, pbkdf2Sync(password, salt, 100000, 32, 'sha512')]).toString('base64');
const suffix = randomBytes(5).toString('hex');
const adminCode = 'TEST-BG-A-' + suffix;
const employeeACode = 'TEST-BG-B-' + suffix;
const employeeBCode = 'TEST-BG-C-' + suffix;
const emailFor = code => code + '@browser-session.example';
let server;
let serverOutput = '';
let testUsers = [];

function sql(query) {
  const result = spawnSync('sqlcmd.exe', ['-I', '-S', sqlServer, '-E', '-C', '-b', '-l', '10',
    '-d', database, '-h', '-1', '-W', '-Q', 'SET NOCOUNT ON; ' + query],
    { encoding: 'utf8', windowsHide: true, timeout: 20000 });
  if (result.status !== 0) throw Error(result.error?.message ?? (result.stdout + result.stderr));
  return result.stdout.trim().split(/\r?\n/).map(line => line.trim()).filter(Boolean);
}

class CookieJar {
  values = new Map();
  copy() {
    const result = new CookieJar();
    result.values = new Map(this.values);
    return result;
  }
  header() { return [...this.values].map(([name, value]) => name + '=' + value).join('; '); }
  apply(response) {
    const cookies = response.cookies;
    for (const value of cookies) {
      const pair = value.split(';', 1)[0];
      const at = pair.indexOf('=');
      if (at < 0) continue;
      const name = pair.slice(0, at), content = pair.slice(at + 1);
      if (!content || /max-age=0/i.test(value) || /expires=Thu, 01 Jan 1970/i.test(value)) this.values.delete(name);
      else this.values.set(name, content);
    }
    return cookies;
  }
}

async function request(method, path, jar, { sessionId, data, csrf = true, authorization, cookieJar = jar } = {}) {
  const headers = { Origin: origin, 'X-Response-Key': transport.header };
  const cookie = cookieJar?.header();
  if (cookie) headers.Cookie = cookie;
  if (csrf) headers['X-CSRF'] = '1';
  if (sessionId) headers['X-Session-Id'] = sessionId;
  if (authorization) headers.Authorization = authorization;
  if (data !== undefined) headers['Content-Type'] = 'application/json';
  const response = await new Promise((resolve, reject) => {
    const req = https.request({ hostname: 'localhost', port: 17428, path: '/api/' + path, method, headers, agent: localTestAgent }, res => {
      const chunks = [];
      res.on('data', chunk => chunks.push(chunk));
      res.on('end', () => resolve({ status: res.statusCode, headers: res.headers, text: Buffer.concat(chunks).toString('utf8'), cookies: res.headers['set-cookie'] ?? [] }));
    });
    req.on('error', reject);
    if (data !== undefined) req.write(JSON.stringify(data));
    req.end();
  });
  const cookies = response.cookies;
  if (jar) jar.apply(response);
  const body = response.headers['content-type']?.includes('json')
    ? await transport.open(JSON.parse(response.text)) : response.text;
  return { status: response.status, body, cookies };
}

async function expectStatus(expected, method, path, jar, options = {}) {
  const result = await request(method, path, jar, options);
  assert.equal(result.status, expected, method + ' /api/' + path + ' expected ' + expected + ', got ' +
    result.status + ' ' + JSON.stringify(result.body));
  return result;
}

function claims(token) { return JSON.parse(Buffer.from(token.split('.')[1], 'base64url').toString('utf8')); }
function tokenFromJar(jar, sessionId) { return jar.values.get('__Host-EServices-Session-' + sessionId.replaceAll('-', '').toLowerCase()); }
function cookiePair(cookies, name) { return cookies.find(value => value.startsWith(name + '=')); }
function testToken(jwtKey, existing, changes) {
  const headerPart = existing.split('.')[0];
  const payloadPart = Buffer.from(JSON.stringify({ ...claims(existing), ...changes })).toString('base64url');
  const unsigned = headerPart + '.' + payloadPart;
  return unsigned + '.' + createHmac('sha256', jwtKey).update(unsigned).digest('base64url');
}

function seedAccounts() {
  assert.equal(sql('SELECT DB_NAME();')[0], database, 'wrong SQL target');
  assert.equal(sql("SELECT COUNT(*) FROM dbo.Users WHERE EmployeeCode IN ('" + adminCode + "','" + employeeACode + "','" + employeeBCode + "');")[0], '0');
  if (auditDatabase) sql("IF NOT EXISTS (SELECT 1 FROM dbo.Departments) INSERT dbo.Departments(Name) VALUES ('Audit test');");
  const dept = auditDatabase ? sql("SELECT TOP 1 Id FROM dbo.Departments ORDER BY Id")[0] : sql("SELECT DepartmentId FROM dbo.Users WHERE EmployeeCode='EMP002';")[0];
  assert.ok(dept, 'test database is missing its expected seed department');
  testUsers = [adminCode, employeeACode, employeeBCode];
  sql("SET XACT_ABORT ON; BEGIN TRANSACTION; INSERT dbo.Users(EmployeeCode,FullName,DisplayName,Email,Position,PasswordHash,DepartmentId,IsActive) VALUES " +
    "('" + adminCode + "','Browser Test Admin','Browser Test Admin','" + emailFor(adminCode) + "','Test Admin','" + passwordHash + "'," + dept + ",1)," +
    "('" + employeeACode + "','Browser Test Employee A','Browser Test Employee A','" + emailFor(employeeACode) + "','Test Employee',N'" + passwordHash + "'," + dept + ",1)," +
    "('" + employeeBCode + "','Browser Test Employee B','Browser Test Employee B','" + emailFor(employeeBCode) + "','Test Employee','" + passwordHash + "'," + dept + ",1);" +
    "INSERT dbo.UsersRole(EmployeeCode,RoleId) VALUES ('" + adminCode + "',1); COMMIT TRANSACTION;");
}

async function bootstrap(jar) {
  const r = await expectStatus(204, 'POST', 'auth/browser-session-group', jar);
  const groupCookie = cookiePair(r.cookies, '__Host-EServices-Group');
  assert.ok(groupCookie);
  assert.match(groupCookie, /; secure/i);
  assert.match(groupCookie, /; httponly/i);
  assert.match(groupCookie, /; samesite=strict/i);
  assert.match(groupCookie, /; path=\//i);
  assert.doesNotMatch(groupCookie, /; domain=/i);
}

async function login(jar, code, credential = password) {
  const r = await request('POST', 'auth/login', jar, { data: { email: emailFor(code), password: credential } });
  assert.equal(r.status, 200, 'login failed for synthetic account ' + code);
  assert.ok(r.body.sessionId);
  assert.ok(!('token' in r.body));
  const sessionCookieName = '__Host-EServices-Session-' + r.body.sessionId.replaceAll('-', '').toLowerCase();
  const pair = cookiePair(r.cookies, sessionCookieName);
  assert.ok(pair, 'login did not set the per-session HttpOnly cookie');
  assert.match(pair, /; secure/i);
  assert.match(pair, /; httponly/i);
  assert.match(pair, /; samesite=strict/i);
  assert.match(pair, /; path=\//i);
  assert.doesNotMatch(pair, /; domain=/i);
  const token = pair.slice(sessionCookieName.length + 1).split(';', 1)[0];
  const parsed = claims(token);
  assert.equal(parsed.jti, r.body.sessionId);
  assert.ok(parsed.exp - parsed.iat >= 8 * 60 * 60 - 1 && parsed.exp - parsed.iat <= 8 * 60 * 60,
    'JWT lifetime should be eight hours (allowing Unix-second iat truncation)');
  assert.equal(Date.parse(pair.match(/expires=([^;]+)/i)[1]), parsed.exp * 1000);
  assert.ok(!JSON.stringify(r.body).includes(token));
  return { ...r.body, token, browserGroupId: parsed.browserGroupId, cookies: r.cookies };
}

async function startApi(jwtKey) {
  server = spawn('dotnet.exe', ['bin/Release/net10.0/PerformanceApi.dll'], {
    windowsHide: true,
    env: {
      ...process.env,
      ASPNETCORE_ENVIRONMENT: 'Development',
      Logging__LogLevel__Default: 'Warning',
      Logging__LogLevel__Microsoft: 'Warning',
      ASPNETCORE_URLS: url,
      Development__SkipDatabaseSeeding: 'true',
      Cors__TrustedOrigins__0: origin,
      ConnectionStrings__DefaultConnection: connection,
      Jwt__Issuer: 'browser-session-tests',
      Jwt__Audience: 'browser-session-tests',
      Jwt__Key: jwtKey.toString('utf8'),
      Otp__SecretKey: randomBytes(32).toString('base64'),
      Recaptcha__SecretKey: ''
    }
  });
  for (const stream of [server.stdout, server.stderr]) stream.on('data', chunk => { serverOutput += chunk; });
  let ready = false;
  for (let attempt = 0; attempt < 100 && server.exitCode === null; attempt++) {
    const response = await request('GET', 'auth/me', null).catch(error => {
      if (attempt > 30) throw error;
      return null;
    });
    if (response?.status === 401) { ready = true; break; }
    if (response && response.status !== 401) throw Error('Unexpected readiness status ' + response.status);
    await sleep(200);
  }
  assert.ok(ready, serverOutput);
}

async function run(jwtKey) {
  seedAccounts();
  await startApi(jwtKey);

  if (realTabs) {
    const { testTabs } = await import('./TestLoginTabs.mjs');
    return testTabs({ url, origin, sql, CookieJar, login, expectStatus, employeeACode, employeeBCode, emailFor, password });
  }

  const browser = new CookieJar();
  await bootstrap(browser);
  const admin1 = await login(browser, adminCode);
  await bootstrap(browser);
  const employee1 = await login(browser, employeeACode);
  if (auditDatabase) {
    const { testAudit } = await import('./TestAuditTrail.mjs');
    await testAudit({ sql, request, expectStatus, browser, admin1, employee1, adminCode, employeeACode, suffix, password, passwordHash });
  }
  const admin2 = await login(browser, adminCode);
  assert.equal(admin1.browserGroupId, employee1.browserGroupId);
  assert.equal(employee1.browserGroupId, admin2.browserGroupId);
  assert.notEqual(admin1.sessionId, admin2.sessionId);
  for (const session of [admin1, employee1, admin2])
    assert.equal(sql("SELECT COUNT(*) FROM dbo.ActivityLogs WHERE SessionId='" + session.sessionId + "' AND ActivityType='Login Success';")[0], '1');
  for (const session of [admin1, employee1, admin2]) {
    const me = await expectStatus(200, 'GET', 'auth/me', browser, { sessionId: session.sessionId });
    assert.equal(me.body.employeeCode, session.user.employeeCode);
  }
  await expectStatus(200, 'GET', 'admin/services', browser, { sessionId: admin1.sessionId });
  await expectStatus(200, 'GET', 'admin/service-permissions', browser, { sessionId: admin1.sessionId });
  await expectStatus(403, 'GET', 'admin/services', browser, { sessionId: employee1.sessionId });
  await expectStatus(200, 'GET', 'services/configured', browser, { sessionId: employee1.sessionId });
  console.log('PASS different accounts in same browser, repeated account sessions, cross-account authorization, service management');

  const failed = await request('POST', 'auth/login', browser, {
    data: { email: emailFor(employeeACode), password: 'incorrect ' + password }
  });
  assert.equal(failed.status, 401);
  assert.equal(failed.cookies.length, 0);
  await expectStatus(200, 'GET', 'auth/me', browser, { sessionId: admin1.sessionId });
  await expectStatus(200, 'GET', 'auth/me', browser, { sessionId: employee1.sessionId });
  console.log('PASS failed login leaves other browser sessions intact');

  const invalid = randomBytes(16).toString('hex');
  await expectStatus(401, 'GET', 'auth/me', browser, { sessionId: invalid });
  await expectStatus(401, 'GET', 'auth/me', browser, { sessionId: 'not-a-guid' });
  const mismatchedJar = new CookieJar();
  mismatchedJar.values.set('__Host-EServices-Group', browser.values.get('__Host-EServices-Group'));
  mismatchedJar.values.set('__Host-EServices-Session-' + employee1.sessionId.replaceAll('-', '').toLowerCase(), tokenFromJar(browser, employee1.sessionId));
  await expectStatus(401, 'GET', 'auth/me', mismatchedJar, { sessionId: admin1.sessionId });
  await expectStatus(401, 'GET', 'auth/me', browser, {
    authorization: 'Bearer ' + admin1.token
  });
  console.log('PASS invalid and mismatched selectors are rejected without fallback');

  await expectStatus(403, 'POST', 'auth/login', browser, {
    csrf: false, data: { email: emailFor(employeeBCode), password }
  });
  await expectStatus(403, 'POST', 'auth/logout', browser, {
    csrf: false, sessionId: admin1.sessionId
  });
  await expectStatus(200, 'GET', 'auth/me', browser, { sessionId: admin1.sessionId });
  console.log('PASS CSRF checks are enforced for login and session-specific logout');

  const otherBrowser = new CookieJar();
  await bootstrap(otherBrowser);
  const independentDevice = await login(otherBrowser, adminCode);
  assert.notEqual(independentDevice.browserGroupId, admin1.browserGroupId);

  const logout = await expectStatus(204, 'POST', 'auth/logout', browser, { sessionId: admin1.sessionId });
  assert.ok(logout.cookies.some(value => value.startsWith('__Host-EServices-Group=') && /expires=thu, 01 jan 1970/i.test(value)));
  for (const session of [admin1, employee1, admin2])
    await expectStatus(401, 'GET', 'auth/me', browser, { sessionId: session.sessionId });
  await expectStatus(200, 'GET', 'auth/me', otherBrowser, { sessionId: independentDevice.sessionId });
  assert.equal(sql("SELECT COUNT(*) FROM dbo.RevokedSessions WHERE SessionId IN ('" +
    [admin1.sessionId, employee1.sessionId, admin2.sessionId].join("','") + "');")[0], '3');
  assert.equal(sql("SELECT COUNT(*) FROM dbo.ActivityLogs WHERE SessionId='" + admin1.sessionId + "' AND ActivityType='Logout';")[0], '1');
  assert.equal(sql("SELECT COUNT(*) FROM dbo.ActivityLogs WHERE SessionId IN ('" + employee1.sessionId + "','" + admin2.sessionId + "') AND ActivityType='Session Revoked';")[0], '2');
  console.log('PASS browser-wide logout revokes both accounts and repeated sessions but preserves another device');

  const raceBrowser = new CookieJar();
  await bootstrap(raceBrowser);
  const raceOld = await login(raceBrowser, employeeBCode);
  const concurrent = await Promise.all([
    login(raceBrowser, adminCode),
    request('POST', 'auth/logout', raceBrowser, { sessionId: raceOld.sessionId })
  ]);
  const racingLogin = concurrent[0];
  const racingLogout = concurrent[1];
  assert.equal(racingLogout.status, 204);
  const raceSessionRevoked = sql("SELECT COUNT(*) FROM dbo.RevokedSessions WHERE SessionId='" + racingLogin.sessionId + "';")[0] === '1';
  assert.equal(raceSessionRevoked, racingLogin.browserGroupId === raceOld.browserGroupId,
    'login/logout serialization must either revoke the pre-logout group session or place post-logout login in a fresh group');
  const raceLoginJar = new CookieJar();
  for (const setCookie of concurrent[0].cookies) {
    const pair = setCookie.split(';', 1)[0], equals = pair.indexOf('=');
    if (equals > 0) raceLoginJar.values.set(pair.slice(0, equals), pair.slice(equals + 1));
  }
  assert.equal((await request('GET', 'auth/me', raceLoginJar, { sessionId: racingLogin.sessionId })).status,
    raceSessionRevoked ? 401 : 200);
  console.log('PASS concurrent login/logout is group-serialized and has no unexpectedly valid old-group session');

  const concurrentBrowser = new CookieJar();
  await bootstrap(concurrentBrowser);
  const [concurrentA, concurrentB] = await Promise.all([
    login(concurrentBrowser, employeeACode), login(concurrentBrowser, employeeBCode)
  ]);
  assert.equal(concurrentA.browserGroupId, concurrentB.browserGroupId);
  const simultaneous = await Promise.all([
    request('POST', 'auth/logout', concurrentBrowser, { sessionId: concurrentA.sessionId }),
    request('POST', 'auth/logout', concurrentBrowser, { sessionId: concurrentB.sessionId })
  ]);
  assert.deepEqual(simultaneous.map(value => value.status).sort(), [204, 401]);
  assert.equal(sql("SELECT COUNT(*) FROM dbo.RevokedSessions WHERE SessionId IN ('" + concurrentA.sessionId + "','" + concurrentB.sessionId + "');")[0], '2');
  console.log('PASS concurrent logout has one winner and revokes the complete group');

  const expiryBrowser = new CookieJar();
  await bootstrap(expiryBrowser);
  const expiring = await login(expiryBrowser, employeeBCode);
  const expCookieName = '__Host-EServices-Session-' + expiring.sessionId.replaceAll('-', '').toLowerCase();
  expiryBrowser.values.set(expCookieName, testToken(jwtKey, tokenFromJar(expiryBrowser, expiring.sessionId), {
    exp: Math.floor(Date.now() / 1000) - 5
  }));
  await expectStatus(401, 'GET', 'auth/me', expiryBrowser, { sessionId: expiring.sessionId });

  const versioned = await login(expiryBrowser, employeeACode);
  sql("UPDATE dbo.Users SET TokenVersion=TokenVersion+1 WHERE EmployeeCode='" + employeeACode + "';");
  await expectStatus(401, 'GET', 'auth/me', expiryBrowser, { sessionId: versioned.sessionId });
  console.log('PASS JWT expiration and account-wide TokenVersion revocation');

  for (const code of testUsers)
    assert.ok(Number(sql("SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EmployeeCode='" + code +
      "' AND ActivityType='Login Success' AND SessionId IS NOT NULL;")[0]) > 0);
}

const jwtKey = randomBytes(40).toString('hex');
try {
  await run(jwtKey);
} catch (error) {
  console.error(error.stack || error);
  if (error.cause) console.error('CAUSE ' + (error.cause.stack || error.cause));
  if (serverOutput) console.error('API HOST OUTPUT\n' + serverOutput);
  process.exitCode = 1;
} finally {
  if (server && server.exitCode === null) {
    server.kill();
    await once(server, 'exit');
  }
  if (testUsers.length) {
    const users = "'" + testUsers.join("','") + "'";
    try {
      sql("DELETE FROM dbo.UsersRole WHERE EmployeeCode IN (" + users + "); UPDATE dbo.Users SET IsActive=0,IsDeleted=1,DeletedAt=SYSUTCDATETIME(),TokenVersion=TokenVersion+1 WHERE EmployeeCode IN (" + users + ") AND IsDeleted=0;");
      console.log('CLEANUP synthetic accounts soft-deleted; session and Activity Log history retained in the isolated database');
    } catch (error) {
      console.error('Synthetic account cleanup failed: ' + (error.message || error));
      process.exitCode = 1;
    }
  }
}

