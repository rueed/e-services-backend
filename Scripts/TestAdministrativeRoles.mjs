import assert from 'node:assert/strict';
import { createHmac, pbkdf2Sync, randomBytes } from 'node:crypto';
import { spawn, spawnSync } from 'node:child_process';
import { once } from 'node:events';
import { setTimeout as sleep } from 'node:timers/promises';
import { fileURLToPath } from 'node:url';
import { readFileSync } from 'node:fs';

process.chdir(fileURLToPath(new URL('../', import.meta.url)));
const database = process.argv[2];
assert.match(database ?? '', /^PerformanceDb_Jana_(?:Role|Employee)Rehearsal_\d{8}_\d{6}_\d{3}$/);
const sqlServer = '(localdb)\\MSSQLLocalDB';
const connection = 'Server=' + sqlServer + ';Database=' + database + ';Integrated Security=True;Encrypt=False';
const url = 'http://127.0.0.1:17396';
const password = randomBytes(24).toString('hex');
const salt = randomBytes(16);
const header = Buffer.alloc(13);
header[0] = 1;
header.writeUInt32BE(2, 1);
header.writeUInt32BE(100000, 5);
header.writeUInt32BE(salt.length, 9);
const hash = Buffer.concat([header, salt, pbkdf2Sync(password, salt, 100000, 32, 'sha512')]).toString('base64');
const suffix = randomBytes(4).toString('hex');
const manager = 'TEST-M-' + suffix;
const report = 'TEST-R-' + suffix;
const pending = 'TEST-P-' + suffix;
const emailFor = code => code + '@roles.example';
let server;
let serverOutput = '';

function sql(query) {
  const result = spawnSync('sqlcmd.exe', ['-I', '-S', sqlServer, '-E', '-C', '-b', '-l', '5',
    '-d', database, '-h', '-1', '-W', '-Q', 'SET NOCOUNT ON; ' + query],
    { encoding: 'utf8', windowsHide: true, timeout: 15000 });
  if (result.status !== 0) throw Error(result.error?.message ?? (result.stdout + result.stderr));
  return result.stdout.trim();
}

async function request(method, path, token, data) {
  const response = await fetch(url + '/api/' + path, {
    method,
    headers: {
      ...(token ? { Authorization: 'Bearer ' + token } : {}),
      ...(data ? { 'Content-Type': 'application/json' } : {}),
    },
    body: data ? JSON.stringify(data) : undefined,
  });
  const body = response.headers.get('content-type')?.includes('json')
    ? await response.json() : await response.text();
  return { status: response.status, body };
}

async function expectStatus(status, method, path, token, data) {
  const response = await request(method, path, token, data);
  assert.equal(response.status, status, method + ' ' + path);
  return response.body;
}

function login(email, credential = password) {
  return expectStatus(200, 'POST', 'auth/login', null, { email, password: credential });
}

try {
  assert.equal(sql("SELECT CONCAT(RoleId, ':', RoleName) FROM dbo.[Role]"), '1:Admin');
  assert.equal(sql("SELECT CONCAT(EmployeeCode, ':', RoleId) FROM dbo.UsersRole"), 'EMP002:1');
  assert.equal(sql("SELECT COUNT(*) FROM sys.tables WHERE schema_id=SCHEMA_ID('dbo') AND name IN ('LegacyRoleArchive','LegacyUsersRoleArchive')"), '0');
  assert.equal(sql("SELECT COUNT(*) FROM sys.tables WHERE schema_id=SCHEMA_ID('dbo') AND name IN ('Timesheets','TimesheetEntry','Projects','AvailableTasks','TaskAssignments','ProjectManagerAssignments')"), '6');
  assert.equal(sql("SELECT COUNT(*) FROM dbo.Users WHERE EmployeeCode IN ('EMP002','ZT159')"), '2');
  assert.equal(sql("SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID('dbo.Role') AND name='Permissions'"), '0');
  assert.throws(() => sql("INSERT dbo.[Role](RoleName) VALUES ('Manager');"), /CK_Role_AdminOnly/);

  const halaEmail = sql("SELECT Email FROM dbo.Users WHERE EmployeeCode='EMP002'");
  const seededPassword = readFileSync('Data/DbSeeder.cs', 'utf8')
    .match(/HashPassword\(u, "([^"]+)"\)/)?.[1];
  sql(`
    DECLARE @departmentId int = (SELECT DepartmentId FROM dbo.Users WHERE EmployeeCode='EMP002');
    INSERT dbo.Users(EmployeeCode, FullName, DisplayName, Email, Position, PasswordHash, DepartmentId, ManagerCode, IsActive)
    VALUES ('${manager}', 'Test manager', 'Test manager', '${emailFor(manager)}', 'Test', '${hash}', @departmentId, NULL, 1),
           ('${report}', 'Test report', 'Test report', '${emailFor(report)}', 'Test', '${hash}', @departmentId, '${manager}', 1),
           ('${pending}', 'Test pending', 'Test pending', '${emailFor(pending)}', 'Test', NULL, @departmentId, NULL, 1);
    INSERT dbo.ServicesPermission(EmployeeCode, Service, IsAllowed) VALUES ('${manager}', 'Timesheet', 0);
  `);

  sql("INSERT dbo.ActivityLogs(UserId,EmployeeCode,SessionId,ActivityType,Result,OccurredAt,ExpiresAt,SessionVersion) " +
    "SELECT Id,EmployeeCode,NEWID(),'Login Success','Success',DATEADD(hour,-9,SYSUTCDATETIME())," +
    "DATEADD(hour,-1,SYSUTCDATETIME()),TokenVersion FROM dbo.Users WHERE EmployeeCode='" + pending + "'");

  const jwtKey = randomBytes(40).toString('hex');
  async function startApi() {
    server = spawn('dotnet.exe', [process.env.ROLE_TEST_API_DLL ?? 'bin/Release/net10.0/PerformanceApi.dll'], {
      windowsHide: true,
      env: {
        ...process.env, ASPNETCORE_ENVIRONMENT: 'Production', ASPNETCORE_URLS: url,
        ConnectionStrings__DefaultConnection: connection,
        Otp__SecretKey: randomBytes(40).toString('hex'), Recaptcha__SecretKey: '',
        Jwt__Issuer: 'role-tests', Jwt__Audience: 'role-tests', Jwt__Key: jwtKey,
      },
    });
    for (const stream of [server.stdout, server.stderr]) {
      stream.on('data', chunk => { serverOutput += chunk; });
    }
    let ready = false;
    for (let attempt = 0; attempt < 75 && server.exitCode === null; attempt++) {
      const response = await request('GET', 'auth/me').catch(() => null);
      if (response?.status === 401) { ready = true; break; }
      await sleep(200);
    }
    assert.ok(ready, serverOutput);
  }
  await startApi();

  const originalLogin = seededPassword && await request('POST', 'auth/login', null,
    { email: halaEmail, password: seededPassword });
  let hala;
  if (originalLogin?.status === 200) {
    console.log('PASS Hala signed in with her existing password on the migrated backup');
    hala = originalLogin.body;
  } else {
    assert.equal(originalLogin?.status, 401);
    console.log('Hala existing password not verified; using a temporary credential on the isolated copy');
    sql("UPDATE dbo.Users SET PasswordHash='" + hash + "' WHERE EmployeeCode='EMP002'");
    hala = await login(halaEmail);
  }
  const originalPasswordVerified = originalLogin?.status === 200;
  const halaId = hala.user.id;
  assert.equal(hala.user.role, 'Admin');
  const jwt = JSON.parse(Buffer.from(hala.token.split('.')[1], 'base64url'));
  assert.equal(jwt.exp - jwt.iat, 8 * 60 * 60);
  await expectStatus(200, 'GET', 'timesheet/my-tasks?workDate=2026-12-15', hala.token);
  await expectStatus(200, 'GET', 'timesheet/week?weekStart=2026-12-13', hala.token);
  const users = await expectStatus(200, 'GET', 'users', hala.token);
  const managerUser = users.find(user => user.employeeCode === manager);
  const pendingId = users.find(user => user.employeeCode === pending).id;
  const reportUser = users.find(user => user.employeeCode === report);
  const department = (await expectStatus(200, 'GET', 'departments', hala.token))
    .find(department => department.id === managerUser.departmentId);
  assert.equal(managerUser.departmentName, department.name);
  assert.equal(reportUser.managerCode, manager);
  assert.equal(reportUser.managerName, managerUser.fullName);
  assert.ok(users.filter(user => user.managerCode == null).length >= 2);
  assert.deepEqual(Object.keys(managerUser).sort(), [
    'id', 'employeeCode', 'fullName', 'displayName', 'email', 'position', 'departmentId',
    'departmentName', 'managerCode', 'managerName', 'managerEmail', 'isActive', 'isManager', 'role',
  ].sort());
  const cycle = await expectStatus(400, 'PUT', 'users/' + managerUser.id, hala.token,
    { ...managerUser, managerCode: report });
  assert.match(cycle, /Circular manager relationship/);
  const managersRole = 'users/' + managerUser.id + '/role';
  const halaRole = 'users/' + halaId + '/role';
  assert.equal(managerUser.isManager, true);
  assert.equal(managerUser.role, null);

  const admins = await expectStatus(200, 'GET', 'admin/administrators', hala.token);
  assert.deepEqual(admins.map(admin => [admin.employeeCode, admin.role]), [['EMP002', 'Admin']]);
  await expectStatus(405, 'POST', 'admin/administrators', hala.token, {});
  await expectStatus(404, 'GET', 'admin/administrators/roles', hala.token);
  await expectStatus(200, 'GET', 'hr/employees', hala.token);
  await expectStatus(200, 'GET', 'departments', hala.token);
  await expectStatus(201, 'POST', 'departments', hala.token, { name: 'Role test ' + suffix });
  await expectStatus(200, 'GET', 'admin/service-permissions', hala.token);
  await expectStatus(201, 'POST', 'admin/service-permissions', hala.token, { name: 'Role service ' + suffix });
  const regular = await login(emailFor(manager));
  const claims = token => JSON.parse(Buffer.from(token.split('.')[1], 'base64url'));
  const session = claims(regular.token);
  assert.match(session.jti, /^[0-9a-f-]{36}$/);
  assert.ok(Math.abs(session.exp - session.iat - 28800) <= 1);
  const logs = 'admin/activity-logs';
  const open = 'activity/service-opened';
  await expectStatus(401, 'GET', logs);
  await expectStatus(403, 'GET', logs, regular.token);
  await expectStatus(403, 'GET', logs + '/export', regular.token);
  await expectStatus(401, 'POST', open, null, { serviceName: 'Performance' });
  await expectStatus(204, 'POST', open, regular.token, { serviceName: 'Timesheet' });
  await expectStatus(403, 'POST', open, regular.token, { serviceName: 'Role service ' + suffix });
  await expectStatus(404, 'POST', open, regular.token, { serviceName: 'unknown-' + suffix });
  const unknown = 'unknown-' + suffix + '@roles.example';
  await expectStatus(401, 'POST', 'auth/login', null, { email: unknown, password });
  await expectStatus(401, 'POST', 'auth/login', null, { email: emailFor(manager), password: 'wrong' });
  for (const filter of ['page=0','pageSize=101','activityType=Bad','result=Bad','fromDate=2026-01-02&toDate=2026-01-01'])
    await expectStatus(400, 'GET', logs + '?' + filter, hala.token);
  const query = '?employeeCode=' + manager + '&fromDate=2000-01-01&toDate=2099-01-01';
  const page = await expectStatus(200, 'GET', logs + query + '&pageSize=2&page=2', hala.token);
  assert.equal(page.currentPage, 2);
  assert.equal(page.records.length, 2);
  assert.equal(page.totalPages, Math.ceil(page.totalRecords / 2));
  const audit = await expectStatus(200, 'GET', logs + query, hala.token);
  assert.deepEqual(audit.records.map(x => x.activityType), ['Login Failed','Login Attempt','Access Denied',
    'Access Denied','Service Opened','Login Success','Login Attempt']);
  assert.equal(audit.records[5].sessionId, session.jti);
  assert.ok(audit.records.every(x => x.occurredAt.endsWith('Z')));
  const csv = await expectStatus(200, 'GET', logs + '/export' + query +
    '&serviceName=Timesheet&activityType=Service%20Opened&result=Success', hala.token);
  assert.equal(csv.trim().split('\n').length, 2);
  assert.ok(csv.includes(session.jti));
  for (const secret of [password, hash, regular.token, unknown, 'unknown-' + suffix])
    assert.equal(sql("SELECT COUNT(*) FROM dbo.ActivityLogs WHERE CHARINDEX('" + secret +
      "', CONCAT(EmployeeCode,EmployeeName,ServiceName,Details,AttemptedIdentifierMasked)) > 0"), '0');
  assert.ok(Number(sql("SELECT COUNT(*) FROM dbo.ActivityLogs WHERE AttemptedIdentifierMasked='u***' AND UserId IS NULL AND ActivityType='Login Failed'")) > 0);
  assert.equal(sql("SELECT COUNT(*) FROM dbo.ActivityLogs e JOIN dbo.ActivityLogs l ON l.SessionId=e.SessionId WHERE e.EmployeeCode='" +
    pending + "' AND e.ActivityType='Session Expired' AND e.OccurredAt=l.ExpiresAt"), '1');
  assert.throws(() => sql("INSERT dbo.ActivityLogs(SessionId,ActivityType,Result,OccurredAt) SELECT SessionId,ActivityType,Result,OccurredAt FROM dbo.ActivityLogs WHERE EmployeeCode='" +
    pending + "' AND ActivityType='Session Expired'"), /duplicate/i);
  console.log('PASS activity authorization, login, masking, service access, filters, CSV and expiry uniqueness');
  const employee = await login(emailFor(report));
  const statusPath = 'admin/services';
  const updatePath = statusPath + '/availability';
  const availability = async () => (await expectStatus(200, 'GET', statusPath, hala.token)).services;
  const toggle = async (serviceName, isEnabled) => {
    const result = await expectStatus(200, 'PUT', updatePath, hala.token, { serviceName, isEnabled });
    assert.equal(result.isEnabled, isEnabled);
  };
  const custom = 'Role service ' + suffix;
  const all = await availability();
  for (const name of ['Performance', 'Timesheet', custom])
    assert.equal(all.find(s => s.name === name)?.isEnabled, true);
  await expectStatus(401, 'GET', statusPath);
  await expectStatus(403, 'GET', statusPath, employee.token);
  await expectStatus(403, 'PUT', updatePath, employee.token, { serviceName: 'Performance', isEnabled: false });
  await expectStatus(400, 'PUT', updatePath, hala.token, { serviceName: 'Performance' });
  await expectStatus(404, 'PUT', updatePath, hala.token, { serviceName: 'missing-' + suffix, isEnabled: false });

  await expectStatus(200, 'PUT', 'admin/service-permissions/' + report, hala.token,
    { service: custom, isAllowed: true });
  const permissionsSnapshot = () => sql('SELECT Id,EmployeeCode,Service,IsAllowed FROM dbo.ServicesPermission ORDER BY Id');
  const originalPermissions = permissionsSnapshot();
  const week = 'timesheet/week?weekStart=2026-12-13';
  const configured = async () => (await expectStatus(200, 'GET', 'services/configured', employee.token))
    .services.some(s => s.name === custom);
  assert.equal(await configured(), true);
  await toggle(custom, false);
  assert.equal(await configured(), false);
  await expectStatus(403, 'POST', open, employee.token, { serviceName: custom });
  await toggle(custom, true);
  assert.equal(await configured(), true);
  await expectStatus(204, 'POST', open, employee.token, { serviceName: custom });
  await expectStatus(403, 'POST', open, regular.token, { serviceName: custom });

  await toggle('performance', false);
  await expectStatus(403, 'GET', 'objectives/mine', employee.token);
  await expectStatus(403, 'GET', 'evaluations/mine', employee.token);
  await expectStatus(403, 'POST', 'objectives', employee.token, {});
  await expectStatus(403, 'GET', 'objectives/team', regular.token);
  await expectStatus(403, 'GET', 'hr/objectives', hala.token);
  await expectStatus(403, 'POST', open, regular.token, { serviceName: 'Performance' });
  assert.ok(!(await expectStatus(200, 'GET', 'services', regular.token)).some(s => s.name === 'Performance'));
  await expectStatus(200, 'GET', week, employee.token);
  await expectStatus(200, 'GET', 'admin/service-permissions', hala.token);

  server.kill();
  await once(server, 'exit');
  await startApi();
  assert.equal((await availability()).find(s => s.name === 'Performance').isEnabled, false);
  await expectStatus(403, 'GET', 'objectives/mine', employee.token);
  await toggle('Performance', true);
  await expectStatus(200, 'GET', 'objectives/mine', employee.token);
  await expectStatus(403, 'GET', 'objectives/team', employee.token);
  await expectStatus(200, 'GET', 'objectives/team', regular.token);

  await toggle('Timesheet', false);
  await expectStatus(403, 'GET', week, employee.token);
  await expectStatus(403, 'GET', 'timesheet/manager/me', regular.token);
  await expectStatus(403, 'GET', week, hala.token);
  await expectStatus(404, 'GET', 'timesheet/projectmanager/projects', hala.token);
  await expectStatus(403, 'POST', 'timesheet/submit', employee.token, { weekStart: '2026-12-13' });
  await expectStatus(200, 'GET', 'objectives/mine', employee.token);
  await toggle('Timesheet', true);
  await expectStatus(200, 'GET', week, employee.token);
  await expectStatus(403, 'POST', 'timesheet/submit', regular.token, { weekStart: '2026-12-13' });
  await expectStatus(200, 'GET', 'timesheet/manager/me', regular.token);
  assert.equal(permissionsSnapshot(), originalPermissions);
  console.log('PASS global availability, direct routes, manager rules, independent overrides and API restart');

  assert.equal(regular.user.role, null);
  assert.equal(regular.user.isManager, true);
  assert.equal(JSON.parse(Buffer.from(regular.token.split('.')[1], 'base64url')).role, undefined);
  await expectStatus(403, 'GET', 'admin/administrators', regular.token);
  await expectStatus(403, 'GET', 'users', regular.token);
  await expectStatus(401, 'GET', 'users');
  await expectStatus(403, 'PUT', managersRole, regular.token);
  await expectStatus(403, 'DELETE', halaRole, regular.token);
  await expectStatus(404, 'PUT', 'users/2147483647/role', hala.token);
  await expectStatus(204, 'PUT', 'users/' + pendingId + '/role', hala.token);
  await expectStatus(409, 'DELETE', halaRole, hala.token);
  await expectStatus(409, 'DELETE', 'users/' + halaId, hala.token);
  await expectStatus(409, 'PUT', 'users/' + halaId + '/status', hala.token, { isActive: false });
  await expectStatus(409, 'PUT', 'users/' + halaId, hala.token, { ...hala.user, role: null });
  await expectStatus(409, 'PUT', 'users/' + halaId, hala.token, { ...hala.user, isActive: false });
  console.log('PASS admin capabilities, read-only list, and passwordless replacement protection');

  await expectStatus(204, 'PUT', managersRole, hala.token);
  await expectStatus(401, 'GET', 'auth/me', regular.token);
  let second = await login(emailFor(manager));
  assert.equal(second.user.role, 'Admin');
  assert.equal(second.user.isManager, true);
  await expectStatus(204, 'PUT', managersRole, hala.token);
  await expectStatus(200, 'GET', 'auth/me', second.token);
  await expectStatus(200, 'GET', 'objectives/team', second.token);
  const services = await expectStatus(200, 'GET', 'services', second.token);
  assert.equal(services.find(service => service.name === 'Timesheet').canSubmit, false);
  assert.equal(services.find(service => service.name === 'Timesheet').canApprove, true);
  await expectStatus(200, 'PUT', 'admin/service-permissions/' + manager, hala.token,
    { service: 'Timesheet', isAllowed: false });

  const results = await Promise.all([
    request('DELETE', managersRole, hala.token),
    request('PUT', 'users/' + halaId + '/status', second.token, { isActive: false }),
  ]);
  assert.equal(results.filter(result => result.status === 204).length, 1);
  assert.ok(results.some(result => [401, 403, 409].includes(result.status)));
  assert.equal(sql(`
    SELECT COUNT(*) FROM dbo.UsersRole AS assignment
    JOIN dbo.Users AS employee ON employee.EmployeeCode=assignment.EmployeeCode
    WHERE employee.IsActive=1 AND employee.PasswordHash IS NOT NULL AND assignment.RoleId=1
  `), '1');
  if (results[1].status === 204) {
    await expectStatus(401, 'GET', 'auth/me', hala.token);
    await expectStatus(200, 'PUT', 'users/' + halaId, second.token, { ...hala.user, isActive: true });
    await expectStatus(401, 'GET', 'auth/me', hala.token);
    await expectStatus(204, 'DELETE', managersRole, (await login(halaEmail, originalPasswordVerified ? seededPassword : password)).token);
  }
  await expectStatus(401, 'GET', 'auth/me', second.token);
  const demoted = await login(emailFor(manager));
  assert.equal(demoted.user.role, null);
  assert.equal(demoted.user.isManager, true);
  assert.equal(demoted.user.id, managerUser.id);
  const deviceB = await login(emailFor(manager));
  const logoutId = claims(demoted.token).jti;
  assert.notEqual(logoutId, claims(deviceB.token).jti);
  for (const device of [demoted, deviceB])
    await expectStatus(200, 'GET', 'auth/me', device.token);

  for (const change of [{ exp: Math.floor(Date.now() / 1000) - 2, nbf: 0 },
                        { jti: undefined }, { jti: 'invalid' }, { jti: '00000000-0000-0000-0000-000000000000' }]) {
    const payload = Buffer.from(JSON.stringify({ ...claims(deviceB.token), ...change })).toString('base64url');
    const input = deviceB.token.split('.')[0] + '.' + payload;
    const signature = createHmac('sha256', jwtKey).update(input).digest('base64url');
    await expectStatus(401, 'GET', 'auth/me', input + '.' + signature);
  }

  sql("ALTER TABLE dbo.RevokedSessions ADD CONSTRAINT CK_TestFailure CHECK (SessionId <> '" + logoutId + "')");
  try {
    await expectStatus(500, 'POST', 'auth/logout', demoted.token);
    await expectStatus(200, 'GET', 'auth/me', demoted.token);
    assert.equal(sql("SELECT COUNT(*) FROM dbo.ActivityLogs WHERE ActivityType='Logout' AND SessionId='" + logoutId + "'"), '0');
  } finally {
    sql('ALTER TABLE dbo.RevokedSessions DROP CONSTRAINT CK_TestFailure');
  }
  const attempts = await Promise.all(Array.from({ length: 5 }, () => request('POST', 'auth/logout', demoted.token)));
  assert.deepEqual(attempts.map(r => r.status).sort(), [204, 401, 401, 401, 401]);
  assert.equal(sql("SELECT COUNT(*) FROM dbo.RevokedSessions WHERE SessionId='" + logoutId + "'"), '1');
  await expectStatus(401, 'POST', 'auth/logout', demoted.token);
  await expectStatus(401, 'GET', 'auth/me', demoted.token);
  await expectStatus(200, 'GET', 'auth/me', deviceB.token);
  const deviceA = await login(emailFor(manager));
  assert.notEqual(claims(deviceA.token).jti, logoutId);
  assert.equal(claims(deviceA.token).tokenVersion, claims(demoted.token).tokenVersion);
  await expectStatus(200, 'GET', 'auth/me', deviceA.token);
  console.log('PASS independent sessions, concurrent logout, failed persistence, expiration and jti checks');
  await expectStatus(401, 'GET', 'auth/me', demoted.token);
  const h = await login(halaEmail, originalPasswordVerified ? seededPassword : password);
  const newCode = 'TEST-C-' + suffix;
  const employeeData = {
    employeeCode: newCode, fullName: 'Test Created Admin', displayName: 'New admin',
    email: emailFor(newCode), position: 'Test', departmentId: h.user.departmentId,
  };
  await expectStatus(400, 'POST', 'users', h.token, { ...employeeData, role: 'Manager' });
  assert.equal(sql("SELECT COUNT(*) FROM dbo.Users WHERE EmployeeCode='" + newCode + "'"), '0');
  const created = await expectStatus(201, 'POST', 'users', h.token, { ...employeeData, role: 'Admin' });
  assert.equal(created.role, 'Admin');
  assert.equal(sql("SELECT COUNT(*) FROM dbo.UsersRole WHERE EmployeeCode='" + newCode + "' AND RoleId=1"), '1');
  const defaultCode = 'TEST-N-' + suffix;
  const regularCreated = await expectStatus(201, 'POST', 'users', h.token,
    { ...employeeData, employeeCode: defaultCode, email: emailFor(defaultCode), managerCode: report });
  assert.equal(regularCreated.role, null);
  await expectStatus(204, 'PUT', 'users/' + regularCreated.id + '/status', h.token, { isActive: false });
  const hierarchy = await expectStatus(200, 'GET', 'users', h.token);
  const inactive = hierarchy.find(user => user.id === regularCreated.id);
  assert.equal(inactive.isActive, false);
  assert.equal(inactive.managerCode, report);
  assert.equal(hierarchy.find(user => user.employeeCode === report).managerCode, manager);

  const createdPath = 'users/' + created.id;
  const { role: ignoredRole, isActive: ignoredStatus, ...profile } = created;
  const edited = await expectStatus(200, 'PUT', createdPath, h.token, { ...profile, position: 'Edited' });
  assert.equal(edited.role, 'Admin');
  assert.equal(edited.isActive, true);
  await expectStatus(400, 'PUT', createdPath, h.token, { ...edited, role: 'Employee' });
  assert.equal((await expectStatus(200, 'PUT', createdPath, h.token, { ...edited, role: null })).role, null);
  assert.equal((await expectStatus(200, 'PUT', createdPath, h.token, { ...profile, role: 'Admin' })).role, 'Admin');
  const managerPath = 'users/' + managerUser.id;
  await expectStatus(403, 'PUT', managerPath + '/status', (await login(emailFor(manager))).token, { isActive: false });
  await expectStatus(400, 'PUT', managerPath + '/status', h.token, {});
  const beforeStatus = await login(emailFor(manager));
  for (const device of [deviceA, deviceB])
    await expectStatus(200, 'GET', 'auth/me', device.token);
  await expectStatus(204, 'PUT', managerPath + '/status', h.token, { isActive: false });
  for (const device of [deviceA, deviceB]) {
    await expectStatus(401, 'GET', 'auth/me', device.token);
    assert.equal(sql("SELECT COUNT(*) FROM dbo.ActivityLogs WHERE ActivityType='Session Revoked' AND Details='Account deactivated' AND SessionId='" + claims(device.token).jti + "'"), '1');
  }
  assert.equal(sql("SELECT COUNT(*) FROM dbo.ActivityLogs WHERE SessionId='" + logoutId + "' AND ActivityType IN ('Session Expired','Session Revoked')"), '0');
  await expectStatus(401, 'GET', 'auth/me', beforeStatus.token);
  await expectStatus(401, 'POST', 'auth/login', null, { email: emailFor(manager), password });
  await expectStatus(204, 'PUT', managerPath + '/status', h.token, { isActive: true });
  await expectStatus(401, 'GET', 'auth/me', beforeStatus.token);
  const beforeDelete = await login(emailFor(manager));
  const objective = { title: 'Historical ' + suffix, description: 'Keep after deletion',
    startDate: '2026-12-01', endDate: '2027-01-01' };
  await expectStatus(200, 'POST', 'objectives', beforeDelete.token, objective);
  await expectStatus(204, 'DELETE', managerPath, h.token);
  await expectStatus(204, 'DELETE', managerPath, h.token);
  await expectStatus(401, 'GET', 'auth/me', beforeDelete.token);
  await expectStatus(401, 'POST', 'auth/login', null, { email: emailFor(manager), password });
  await expectStatus(404, 'PUT', managerPath + '/status', h.token, { isActive: true });
  await expectStatus(404, 'PUT', managerPath, h.token, { ...managerUser, isActive: true });
  await expectStatus(404, 'PUT', managersRole, h.token);
  await expectStatus(404, 'GET', managerPath, h.token);
  const afterDeletion = await expectStatus(200, 'GET', 'users', h.token);
  assert.ok(!afterDeletion.some(user => user.id === managerUser.id));
  const orphan = afterDeletion.find(user => user.employeeCode === report);
  assert.equal(orphan.managerCode, manager);
  assert.equal(orphan.managerName, managerUser.fullName);
  console.log('PASS Admin hierarchy data, department names, multiple roots and levels, inactive nodes, missing parent, safe fields and cycle protection');
  const permissions = await expectStatus(200, 'GET', 'admin/service-permissions', h.token);
  assert.ok(!permissions.employees.some(user => user.employeeCode === manager));
  await expectStatus(404, 'GET', 'admin/service-permissions/' + manager, h.token);
  await expectStatus(400, 'PUT', createdPath, h.token, { ...profile, managerCode: manager });
  assert.equal(sql("SELECT COUNT(*) FROM dbo.Users WHERE EmployeeCode='" + manager +
    "' AND IsDeleted=1 AND IsActive=0 AND DeletedAt IS NOT NULL AND PasswordHash='" + hash + "'"), '1');
  assert.equal(sql("SELECT COUNT(*) FROM dbo.Users WHERE EmployeeCode='" + report + "' AND ManagerCode='" + manager + "'"), '1');
  assert.equal(sql("SELECT COUNT(*) FROM dbo.ServicesPermission WHERE EmployeeCode='" + manager +
    "' AND Service='Timesheet' AND IsAllowed=0"), '1');
  assert.equal(sql("SELECT COUNT(*) FROM dbo.Objectives WHERE UserId=" + managerUser.id +
    " AND Title='Historical " + suffix + "'"), '1');
  assert.throws(() => sql("UPDATE dbo.Users SET IsActive=1 WHERE EmployeeCode='" + manager + "'"), /CK_Users_DeletionState/);
  for (const [token, reason] of [[regular.token, 'Role changed'],
      [beforeStatus.token, 'Account deactivated'], [beforeDelete.token, 'Soft deletion']]) {
    const events = sql("SELECT COUNT(*) FROM dbo.ActivityLogs WHERE SessionId='" + claims(token).jti +
      "' AND ActivityType='Session Revoked' AND Details='" + reason + "'");
    assert.equal(events, '1', reason);
  }
  assert.equal(sql("SELECT COUNT(*) FROM dbo.ActivityLogs WHERE SessionId='" + claims(demoted.token).jti +
    "' AND ActivityType='Logout' AND EmployeeCode='" + manager + "'"), '1');
  console.log('PASS transactional employee creation, omitted and explicit role edits, activate/deactivate, soft-delete retention and visibility');
  await expectStatus(400, 'POST', 'auth/login', null, {});
  await expectStatus(400, 'POST', 'auth/password-setup/request-otp', null, {});
  await expectStatus(400, 'POST', 'auth/password-setup/verify-otp', null, {});
  await expectStatus(400, 'POST', 'auth/password-setup/set-password', null, {});
  const rejected = await expectStatus(400, 'POST', 'auth/password-setup/set-password', null, {
    email: emailFor(pending), verificationGrant: 'A'.repeat(64),
    password, confirmPassword: password, recaptchaToken: 'test-recaptcha',
  });
  assert.equal(rejected.message, 'reCAPTCHA verification failed.');
  console.log('PASS concurrent demotion and deactivation, role and status token revocation, hierarchy, individual override, logout, and request validation');
} finally {
  if (server && server.exitCode === null) {
    server.kill();
    await once(server, 'exit');
  }
}
