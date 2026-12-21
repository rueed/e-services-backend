// Run through TestBrowserSessionGroups.mjs PerformanceAuditTest_YYYYMMDD_NNNN after migrations.
import assert from 'node:assert/strict';

export async function testAudit({ sql, expectStatus, browser, admin1, employee1, adminCode, employeeACode, suffix, password, passwordHash }) {
  const path = 'admin/audit-logs';
  const actorId = Number(JSON.parse(Buffer.from(admin1.token.split('.')[1], 'base64url')).userId);
  const call = async (method, route, data, status = 200) =>
    (await expectStatus(status, method, route, browser, { sessionId: admin1.sessionId, data })).body;
  const list = () => call('GET', path + '?pageSize=100&search=' + adminCode);
  await expectStatus(401, 'GET', path, null);
  await expectStatus(403, 'GET', path, browser, { sessionId: employee1.sessionId });
  await call('GET', path + '?pageSize=101', undefined, 400);
  const dept = await call('POST', 'departments', { name: 'Team ' + suffix }, 201);
  await call('PUT', 'departments/' + dept.id, { name: 'New ' + suffix });
  const code = 'AUD-' + suffix;
  const person = { employeeCode: code, fullName: 'Test User', displayName: 'Test', email: code + '@example.com',
    position: 'Analyst', departmentId: dept.id, performedByUserId: -1, password };
  const user = await call('POST', 'users', person, 201);
  assert.equal(sql("SELECT COUNT(*) FROM ServicesPermission WHERE EmployeeCode='" + code + "'")[0], '0');
  const route = 'users/' + user.id;
  const edit = { ...person, position: 'Lead', managerCode: employeeACode,
    departmentId: Number(sql('SELECT MIN(Id) FROM Departments')[0]) };
  await call('PUT', route, edit);
  await call('PUT', route, edit);
  for (const isActive of [false, true]) await call('PUT', route + '/status', { isActive }, 204);
  for (const method of ['PUT', 'DELETE']) await call(method, route + '/role', undefined, 204);
  const key = 'Audit' + suffix;
  const permissions = 'admin/service-permissions';
  const services = 'admin/services/';
  const created = await call('POST', permissions, { name: key }, 201);
  assert.deepEqual([created.isEnabled, created.restricted, created.isDeleted, created.selectedEmployeeCount], [true, false, false, 0]);
  assert.equal(sql("SELECT COUNT(*) FROM ServicesPermission WHERE Service='" + key + "'")[0], '0');
  await call('PUT', services + key + '/name', { displayName: 'Label ' + suffix });
  const toggle = restricted => call('PUT', services + 'restriction', { serviceName: key, restricted });
  const check = async (selected, open, enabled = true) => {
    const directory = await call('GET', permissions);
    const settings = directory.services.find(x => x.serviceId === key);
    assert.equal(settings.selectedEmployeeCount, Number(selected));
    assert.equal(settings.restricted, !open);
    for (const employee of directory.employees) {
      const state = employee.services.find(x => x.serviceId === key);
      const picked = employee.employeeCode === code && selected;
      assert.equal(state.isSelected, picked);
      assert.equal(state.hasAccess, employee.isActive && enabled && (open || picked));
    }
    const mine = (await call('GET', 'services/configured')).services;
    assert.equal(mine.some(x => x.serviceId === key), enabled && open);
  };
  await check(false, true);

  const select = isAllowed => call('PUT', permissions + '/' + code, { service: key, isAllowed });
  await Promise.all([select(true), select(true)]);
  await check(true, true);
  assert.equal((await toggle(true)).selectedEmployeeCount, 1);
  await check(true, false);
  assert.equal((await toggle(false)).selectedEmployeeCount, 1);
  await check(true, true);
  for (const isEnabled of [false, true]) {
    const settings = await call('PUT', services + 'availability', { serviceName: key, isEnabled });
    assert.equal(settings.selectedEmployeeCount, 1);
    await check(true, true, isEnabled);
  }
  await select(false);
  await check(false, true);
  const count = (await list()).totalCount;
  await call('DELETE', 'users/' + actorId + '/role', undefined, 409);
  await call('DELETE', services + 'Performance', undefined, 409);
  await call('POST', permissions, { name: key }, 409);
  sql("ALTER TABLE dbo.AuditLogs WITH NOCHECK ADD CONSTRAINT RejectAudit" + suffix +
      " CHECK (PerformedByEmployeeCode <> '" + adminCode + "')");
  try {
    await call('PUT', services + key + '/name', { displayName: 'Rollback ' + suffix }, 500);
    await call('PUT', permissions + '/' + code, { service: key, isAllowed: true }, 500);
    await call('PUT', route + '/status', { isActive: false }, 500);
  } finally { sql('ALTER TABLE dbo.AuditLogs DROP CONSTRAINT RejectAudit' + suffix); }
  assert.equal(sql("SELECT DisplayName FROM dbo.ServiceCatalog WHERE Name='" + key + "'")[0], 'Label ' + suffix);
  assert.equal(sql("SELECT COUNT(*) FROM dbo.ServicesPermission WHERE Service='" + key + "'")[0], '0');
  assert.equal(sql("SELECT IsActive FROM dbo.Users WHERE EmployeeCode='" + code + "'")[0], '1');
  assert.equal((await list()).totalCount, count);
  await call('DELETE', services + key, undefined, 204);
  await call('DELETE', route, undefined, 204);
  await call('DELETE', route, undefined, 204);
  const { items, totalCount } = await list();
  const actions = ['Department Created','Department Updated','Employee Created','Employee Updated','Manager Changed',
    'Department Changed','Employee Deactivated','Employee Activated','Role Assigned','Role Removed','Service Created',
    'Service Renamed','Service Unrestricted','Service Restricted','Service Disabled','Service Enabled',
    'Employee Access Granted','Employee Access Revoked','Service Deleted','Employee Deleted'];
  assert.deepEqual(items.map(x => x.action).sort(), actions.sort());
  assert.equal(totalCount, actions.length);
  assert.ok(items.every(x => x.performedByEmployeeCode === adminCode && x.performedByUserId === actorId &&
    x.performedByName === 'Browser Test Admin' && x.occurredAt.endsWith('Z') && x.result === 'Success'));
  const changed = items.find(x => x.action === 'Employee Updated');
  assert.deepEqual(changed.oldValues, { Position: 'Analyst' });
  assert.deepEqual(changed.newValues, { Position: 'Lead' });
  const grant = items.find(x => x.action === 'Employee Access Granted');
  assert.equal(grant.entityId, key);
  assert.ok(grant.details.includes(code));
  assert.deepEqual(grant.newValues, { IsSelected: true });
  assert.deepEqual(await call('GET', path + '/' + changed.id), changed);
  const day = changed.occurredAt.slice(0, 10);
  const filtered = await call('GET', path + '?action=Employee%20Updated&entityType=Employee&search=' + code +
    '&fromDate=' + day + '&toDate=' + day + '&pageSize=1');
  assert.deepEqual(filtered.items, [changed]);
  for (const secret of [password, passwordHash, admin1.token, ...browser.values.values()])
    assert.ok(!JSON.stringify(items).includes(secret));
  assert.doesNotMatch(JSON.stringify(items), /password|tokenVersion|secretHash|cookie|otpCode/i);
  const builtin = permissions + '/' + employeeACode;
  for (const isAllowed of [true, true, false])
    await call('PUT', builtin, { service: 'Performance', isAllowed });
  const records = (await list()).items.filter(x => x.entityId === 'Performance');
  assert.deepEqual(records.map(x => x.action), ['Employee Access Revoked', 'Employee Access Granted']);
  assert.ok(records.every(x => x.details.includes(employeeACode)));
  assert.equal(sql("SELECT COUNT(*) FROM ActivityLogs WHERE EmployeeCode='" + adminCode +
    "' AND ActivityType='Service Permission Changed' AND ServiceName='Performance'")[0], '2');
  const extra = 'Counts' + suffix;
  await call('POST', permissions, { name: extra }, 201);
  const countUser = await call('POST', 'users', { ...person, employeeCode: extra, email: extra + '@example.com' }, 201);
  const set = () => call('PUT', permissions + '/' + extra, { service: extra, isAllowed: true });
  assert.equal((await set()).selectedEmployeeCount, 1);
  await call('PUT', 'users/' + countUser.id + '/status', { isActive: false }, 204);
  assert.equal((await set()).selectedEmployeeCount, 0);
  await call('DELETE', 'users/' + countUser.id, undefined, 204);
  for (const endpoint of ['admin/services', permissions]) {
    const catalog = (await call('GET', endpoint)).services;
    assert.equal(catalog.find(x => x.serviceId === extra).selectedEmployeeCount, 0);
  }
  assert.equal(sql("SELECT COUNT(*) FROM ServicesPermission WHERE Service='" + extra + "' AND IsAllowed=1")[0], '1');
  await call('DELETE', services + extra, undefined, 204);
  console.log('PASS new defaults, open and restricted access, preserved selections and inactive/deleted exclusion');
  console.log('PASS built-in selection, service activity and last-active-Admin protection');
  console.log('PASS administrative audit actions, concurrent grants, filters, authorization, redaction and rollback');
}
