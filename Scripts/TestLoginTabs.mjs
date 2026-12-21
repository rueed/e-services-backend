import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { resolve } from 'node:path';
import { setTimeout as sleep } from 'node:timers/promises';
import { createServer } from '../../performance-hub-frontend/node_modules/vite/dist/node/index.js';

// Build Release, point BROWSER_TEST_ROOT at a playwright-core installation, then run
// node Scripts/TestBrowserSessionGroups.mjs PerformanceAuditTest_YYYYMMDD_HHMM --real-tabs
// HUB_TEST_INSTANCE optionally selects a separate LocalDB instance.
export async function testTabs({
  url, origin, sql, CookieJar, login, expectStatus, employeeACode, employeeBCode, emailFor, password
}) {
  const { chromium } = createRequire(resolve(process.env.BROWSER_TEST_ROOT, 'package.json'))('playwright-core');
  const vite = await createServer({
    root: resolve('../performance-hub-frontend'),
    server: { port: Number(new URL(origin).port), strictPort: true },
    define: { 'import.meta.env.VITE_API_URL': JSON.stringify(url) }
  });
  const selector = page => page.evaluate(() => sessionStorage.getItem('performance-hub.tab-session-id'));

  async function tab(context, code) {
    const page = await context.newPage();
    page.on('response', response => {
      if (response.url().includes('/api/auth/')) console.log(response.url(), response.status());
    });
    await page.goto(origin);
    await page.locator('.login-slide').click();
    await page.locator('#email').fill(emailFor(code));
    await page.locator('#password').fill(password);
    await page.locator('.login-submit').click();
    await page.locator('.home-welcome,.error-text').first().waitFor();
    assert.ok(await page.locator('.home-welcome').count(), await page.locator('body').innerText());
    return page;
  }

  async function verifyAccount(page, code) {
    await page.locator('.home-welcome').waitFor();
    const sessionId = await selector(page);
    assert.match(sessionId, /^[0-9a-f-]{36}$/i);
    const jar = await snapshot(page.context());
    const me = await expectStatus(200, 'GET', 'auth/me', jar, { sessionId });
    assert.equal(me.body.employeeCode, code);
    return sessionId;
  }

  async function snapshot(context) {
    const jar = new CookieJar();
    for (const cookie of await context.cookies(url)) jar.values.set(cookie.name, cookie.value);
    return jar;
  }

  let chrome;
  try {
    await vite.listen();
    chrome = await chromium.launch({ channel: 'chrome' });
    const browser = await chrome.newContext();
    const other = await chrome.newContext();
    const a = await tab(browser, employeeACode);
    const firstId = await selector(a);
    assert.match(firstId, /^[0-9a-f-]{36}$/i);
    const expiry = () => sql("SELECT CONVERT(varchar(33),g.ExpiresAt,126) FROM BrowserSessionGroups g " +
      "JOIN BrowserGroupSessions s ON g.Id=s.BrowserGroupId WHERE s.SessionId='" + firstId + "'")[0];
    const before = expiry();
    assert.ok(before);
    // Expiry is rounded to whole seconds. Probe bootstrap outside the browser's login deadline.
    await sleep(1100);
    const probe = await snapshot(browser);
    await expectStatus(204, 'POST', 'auth/browser-session-group', probe);
    assert.equal(expiry(), before, 'bootstrap renewed the group before login');

    const b = await tab(browser, employeeBCode);
    const secondId = await selector(b);
    await Promise.all([a.reload(), b.reload()]);
    const ids = await Promise.all([verifyAccount(a, employeeACode), verifyAccount(b, employeeBCode)]);
    assert.deepEqual(ids, [firstId, secondId]);
    assert.notEqual(firstId, secondId);
    assert.ok(expiry() > before);
    console.log('PASS real tabs A/B, authenticated renewal and refresh');

    const c = await tab(other, employeeACode);
    const jar = await snapshot(browser);
    const more = await Promise.all([login(jar, employeeACode), login(jar, employeeBCode)]);
    for (const { sessionId, user } of more) {
      ids.push(sessionId);
      const me = await expectStatus(200, 'GET', 'auth/me', jar, { sessionId });
      assert.equal(me.body.employeeCode, user.employeeCode);
    }
    const filter = " WHERE SessionId IN ('" + ids.join("','") + "')";
    assert.equal(sql('SELECT COUNT(DISTINCT BrowserGroupId) FROM BrowserGroupSessions' + filter)[0], '1');
    assert.equal(sql('SELECT COUNT(*) FROM ActivityLogs' + filter + " AND ActivityType='Login Success'")[0], '4');
    console.log('PASS parallel login, shared membership and login activity');

    await a.locator('.hub-user').click();
    const done = a.waitForResponse(r => r.url().endsWith('/api/auth/logout') && r.request().method() === 'POST');
    await a.getByRole('button', { name: 'Logout' }).click();
    assert.equal((await done).status(), 204);
    await b.reload();
    await Promise.all([a, b].map(page => page.locator('.login-slide').waitFor()));
    // Replay the full pre-logout cookie jar so cookie deletion alone cannot satisfy this test.
    for (const sessionId of ids) await expectStatus(401, 'GET', 'auth/me', jar, { sessionId });
    assert.equal(sql('SELECT COUNT(*) FROM RevokedSessions' + filter)[0], '4');
    await c.reload();
    await verifyAccount(c, employeeACode);
    console.log('PASS logout, replay rejection and independent browser');
  } finally {
    await chrome?.close();
    await vite.close();
  }
}
