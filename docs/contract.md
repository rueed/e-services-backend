# Project Contract: performance-hub

This file is the single source of truth between the developers and between the backend and the frontend. If something here changes, change this file in the same Pull Request as the code and tell the others before merging.

Last checked against the backend code: 2026-12-16.

## 1. Overview

An internal E-Services portal. An employee logs in once and opens the services available to them. There are two built-in services:

- **Performance**: employees set objectives, managers approve or reject them, then both sides go through a 1 to 5 rating loop.
- **Timesheet**: managers create tasks and assign them to their team, employees log time on them and submit each week for approval.

Admins manage employees, departments, administrators and services, see everyone's objectives, and read the activity log.

| Part | Owner |
|---|---|
| Users, Departments, Roles, Login, Password setup, Services and permissions, Activity log | Jana |
| Objectives (and their ratings), History | Ruaa |
| Timesheet, Tasks, Projects | Sereen |

## 2. Stack and Repos

- Backend: .NET 10 Web API (Controllers), EF Core 10, SQL Server LocalDB. Repo: `performance-hub-backend`
- Frontend: React (Vite). Repo: `performance-hub-frontend`
- Auth: JWT Bearer
- Frontend dev URLs allowed by CORS: `https://localhost:5173`, `https://localhost:5174`
- Backend URLs: `https://localhost:7027` (`Properties/launchSettings.json`)
- Frontend `.env` (never committed): `VITE_API_URL`, `VITE_RECAPTCHA_SITE_KEY`
- Swagger UI is available in Development at `/swagger`

Backend settings go in `appsettings.Development.json` (git-ignored):

| Key | Used for |
|---|---|
| `ConnectionStrings:DefaultConnection` | database |
| `Jwt:Key`, `Jwt:Issuer`, `Jwt:Audience` | tokens |
| `Otp:SecretKey` | hashing OTP codes, at least 32 characters |
| `EmailSettings:SmtpHost`, `SmtpPort`, `SenderEmail`, `AppPassword` | sending OTP emails and the Performance hand-off emails |
| `PerformanceEmails:Enabled` (default true), `BatchWindowSeconds` (default 5), `AppUrl` (link in the email, optional) | objective / evaluation emails between an employee and their manager, one per batch, sent in the background |
| `Recaptcha:SecretKey` | password setup |
| `Development:SkipDatabaseSeeding` | optional, `true` turns off demo data |

`appsettings.Development.json.example` currently contains only the first two rows.

## 3. Git Rules

- Nobody pushes directly to `main`. Every task is a `feature/<name>-<topic>` branch plus a Pull Request, reviewed by a teammate.
- Run `git pull origin main` before starting work and again before opening a PR.
- Tell the team before editing shared files (`AppDbContext.cs`, `Program.cs`) and merge those PRs quickly.
- Only one person creates a migration at a time. Pull `main` first, and never edit a migration that was already applied.
- Never commit secrets: connection strings, JWT key, passwords.

## 4. Access Model

`Admin` is the only stored role. Everything else is derived from data.

| Who | How it is decided |
|---|---|
| Employee | any active account |
| Manager | at least one active user has `ManagerCode` equal to this user's `EmployeeCode` |
| Admin | a row in `UsersRole` with `RoleId = 1` |

- "A manager's team" means active users whose `ManagerCode` equals the manager's `EmployeeCode` (direct reports only).
- There is no `HR` or `Manager` role value. HR screens use the `Admin` role.
- One person can be both an Admin and a Manager. Being an Admin does not give Manager access.
- The last active Admin who has a password cannot be demoted, deactivated or deleted (409).

### Service gates

| Gate | Effect when it fails |
|---|---|
| Service enabled (`ServiceCatalog.IsEnabled`) | 403 on all `/objectives`, `/evaluations`, `/hr/objectives` (Performance) or `/timesheet` (Timesheet) endpoints |
| Submission permission (`ServicesPermission`) | 403 on the submit endpoints only: `submit-drafts`, `resubmit-rejected`, `timesheet/submit` |

- Built-in services are allowed by default. A row with `IsAllowed = false` blocks the employee.
- Custom services are denied by default. The employee needs a row with `IsAllowed = true`. They are catalog entries only and have no functionality behind them yet.

## 5. Authentication and JWT

| Claim | Meaning |
|---|---|
| `userId` | the user's Id |
| `departmentId` | the user's department Id |
| `tokenVersion` | must match `User.TokenVersion` |
| `jti` | session Id (a non-empty GUID), used for logout and the activity log |
| `role` | `Admin`, or absent |

### Browser integration

Use HTTPS on both sides and the same site (for example, two localhost ports or sibling subdomains under the same registrable domain). Use the trusted localhost certificate with the https launch profile. For deployment configure Kestrel HTTPS or terminate TLS at a trusted proxy and forward over HTTPS, preserving the public Host. HTTP API calls are rejected. Production defaults to same-origin access. For a separate frontend set one exact HTTPS origin per configuration entry, e.g. `Cors__TrustedOrigins__0=https://app.example.com`, without paths, wildcards or trailing slashes. A configured list replaces development defaults.

- Set fetch `credentials: "include"` or Axios `withCredentials: true` on every API call, including browser-group bootstrap, login and public password setup. Remove bearer headers and stored JWTs. Use JSON with `Content-Type: application/json` for JSON bodies.
- Send `X-CSRF: 1` on every POST, PUT, PATCH and DELETE, including browser-group bootstrap, login, logout, OTP and bodyless requests. This marker forces browser CORS preflight. The API checks the header and supplied Origin. Let the browser supply Origin and handle OPTIONS.
- Before first login in a browser, POST `/api/auth/browser-session-group`. It returns 204 and sets an opaque, server-generated `__Host-EServices-Group` cookie (Secure, HttpOnly, SameSite=Strict, Path=/). The group cookie is shared by tabs and is never readable by JavaScript. Serialize first-time bootstrap across tabs with Web Locks or a BroadcastChannel single-flight; simultaneous first requests without a group cookie cannot know they belong to the same browser group. Bootstrap again after browser-wide logout.
- POST `/api/auth/login` with email and password. Save only the returned user and `sessionId`; never read, copy, log or persist a JWT. The server sets a separate host-only HttpOnly cookie named `__Host-EServices-Session-{sessionId-without-hyphens}` per login, with Secure, SameSite=Strict, Path=/ and expiry exactly eight hours after issuance. Every successful login gets a unique JWT and `jti`; it does not replace or revoke another session. Failed credentials leave existing cookies and sessions intact.
- Keep the selected `sessionId` in per-tab `sessionStorage` or tab-local memory, never in `localStorage`. Send that tab's `X-Session-Id` header on every protected request. The browser attaches HttpOnly cookies; the server uses the selector only to choose the matching session cookie, then validates its JWT, `jti`, account, group cookie and database association. A missing, malformed, stale or mismatched selector returns 401; the API never falls back to another account's cookie. When a tab logs into another account, replace only that tab's selected ID. Other tabs retain their own IDs.
- On startup or reload, call GET `/api/auth/me` with the tab's selected `X-Session-Id`. Its body remains the user DTO and it returns the current `X-Session-Id` response header. A 401 clears only that tab's selection; do not retry without a selector or switch to another account.
- POST `/api/auth/logout` with no body and the initiating tab's `X-Session-Id`. Logout revokes all unexpired sessions in that browser group, across accounts, and clears that group's session cookies and group cookie. Other browser groups/devices are unaffected. On 204, broadcast a browser-wide logout event via BroadcastChannel; receiving tabs clear their selected IDs and do not send duplicate logout requests. Serialize login and logout across tabs with the same Web Lock so cookie set/delete responses cannot race. A login ordered after completed logout must bootstrap a fresh group. Do not increment `TokenVersion` for ordinary logout.
- The group cookie proves group membership and never selects an account. Each request is authorized as the account in its selected JWT. Do not infer a group from IP addresses or browser fingerprints.
- Existing single-cookie sessions cannot be assigned safely to a browser group. After deployment, users must bootstrap and sign in again; legacy `__Host-EServices` cookies are ignored, and existing employee/activity rows are not rewritten.
- Run mutation rehearsal tests only against a disposable database after its approved migration. Never target `PerformanceDb_Jana` with the mutation suite.

### Session validation

- Every protected request requires the tab's `X-Session-Id`, its matching per-session HttpOnly JWT cookie, the browser-group HttpOnly cookie and a live session-to-group database association. The JWT signature, lifetime, `jti`, group claim, account state, token version, role and `RevokedSessions` row are checked. Missing or invalid selection never falls back to another cookie.
- Browser-wide logout atomically marks the group revoked and adds every active group session's `jti` to `RevokedSessions`. It records `Logout` for the initiating account and `Session Revoked` for other affected sessions. It does not increment `TokenVersion`.
- `BrowserSessionGroups` stores a server-generated group ID, a SHA-256 hash of the opaque group cookie, expiry and revocation state. `BrowserGroupSessions` maps each JWT `jti` to its account and browser group. Raw JWTs and raw group secrets are never stored in the database.
- Status changes, role changes and deletion increase `TokenVersion`, which ends all of that user's sessions.
- Manager status is not in the token. Read `isManager` from `/auth/me` or the login response.
- Controllers must take the current user from the token, never from a user id sent by the client.

Admins create accounts without a password. There is no self-registration and no "forgot password" flow: setup works only while the account has no password.

1. `request-otp` emails a 6-digit code. It is valid for 5 minutes, with a 60 second cooldown. The response is the same whether or not the account is eligible.
2. `verify-otp` returns a `verificationGrant`, valid for 5 minutes. A code stops working after 5 wrong attempts.
3. `set-password` needs the grant, a password of at least 8 characters, and a reCAPTCHA token.

### Demo accounts

Seeded in Development when the `Users` table is empty. Password for all: `Demo@123`.

| Email | Access |
|---|---|
| `admin@demo.com` | Admin, also manager of `rola@demo.com` and `hani@demo.com` |
| `itadmin@demo.com` | Admin, not a manager (no direct reports) |
| `pm@demo.com` | Project Manager: owns all 6 demo projects, assigns them to the managers and reviews their Project overtime |
| `ceo@demo.com` | Manager of the admin and both managers |
| `manager@demo.com` | Manager (Engineering) |
| `sara@demo.com` | Manager (Marketing) |
| `noor@demo.com`, `maya@demo.com`, `omar@demo.com`, `lina@demo.com` | Employees of `manager@demo.com` |
| `khaled@demo.com`, `huda@demo.com`, `yazan@demo.com` | Employees of `sara@demo.com` |

## 6. Entities

### User
| Field | Type | Notes |
|---|---|---|
| Id | int | PK |
| EmployeeCode | string(50) | unique, cannot be changed through the API |
| FullName, DisplayName, Position | string(150) | required |
| Email | string(200) | unique, required |
| PasswordHash | string? | null until password setup, never returned |
| TokenVersion | int | see section 5 |
| DepartmentId | int | FK to Department |
| ManagerCode | string(50)? | FK to `User.EmployeeCode` |
| ManagerName, ManagerEmail | string? | copied from the manager |
| IsActive | bool | default true |
| IsDeleted, DeletedAt | bool, datetime? | soft delete |

### Department
`Id`, `Name` (string(100), unique).

### Role, UsersRole
`Role` has one row: `1 = Admin`. `UsersRole` links `EmployeeCode` to `RoleId`.

### ServiceCatalog (class `ConfiguredService`)
`Name` (PK, string(100), case-insensitive), `IsEnabled` (global operational switch, default true), `Restricted` (whether employee selections control access, default false for new services).

### ServicesPermission
`Id`, `EmployeeCode`, `Service`, `IsAllowed`. Unique per (EmployeeCode, Service).

### PasswordSetupToken
`Id`, `UserId`, `OtpHash`, `CreatedAt`, `ExpiresAt`, `AttemptCount`, `IsVerified`, `VerifiedAt`, `ConsumedAt`.

### RevokedSession
`SessionId` (PK, the token's `jti`), `UserId`, `RevokedAt`, `ExpiresAt`. One row per logged-out session.

### Objective
| Field | Type | Notes |
|---|---|---|
| Id | int | PK |
| EmployeeCode | string(50) | the owner, FK to Users.EmployeeCode (Restrict) |
| Title, Description | string | |
| StartDate, EndDate | datetime | |
| Weight | int? | percent, 1 to 100, required when an objective is created or edited (null on older objectives). The objectives submitted or resubmitted together can add up to 100% at most |
| Progress | int | not used by any endpoint |
| Status | enum ObjectiveStatus | section 7 |
| RejectionReason | string? | cleared on resubmit and approve |
| ReviewedByEmployeeCode | string(50)? | manager who approved or rejected, FK to Users.EmployeeCode (Restrict) |
| SelfRating | int? | 1 to 5 |
| ManagerRating | int? | 1 to 5 |
| ManagerAccepted | bool? | true if the manager accepted the self rating |
| ManagerComment | string? | required when the manager changes the rating |
| EmployeeReviewMessage | string? | message sent with a review request |
| ManagerReply | string? | the manager's latest reply to a review request, once the rating is final |
| EvaluationStatus | enum EvaluationStatus | section 7 |
| SelfRatingMissed | bool | the employee missed the self-assessment deadline and the manager rated alone (section 7, Evaluation deadlines) |
| CreatedAt, UpdatedAt | datetime (UTC) | |

### PerformanceYear
`Id`, `Name` (unique, e.g. "2027"), `StartDate`, `EndDate` (date only, inclusive), `CreatedAt`. Set up by HR in Performance › Settings › Year Setup. Years never overlap; the year that contains today is the current one. Objectives have `PerformanceYearId` (FK, Restrict: a year with objectives cannot be deleted) and `Version` (1, 2, 3, … one per revision).

Assessment windows (Performance › Settings › Assessment Setup): `SelfAssessmentStart`, `SelfAssessmentEnd`, `ManagerAssessmentStart`, `ManagerAssessmentEnd` (date only, inclusive, nullable). All four or none. The windows are not tied to the year's own dates: they may start before, during or after the year's end (usually at or after it, since they rate the year's final version). The manager window starts on or after the self window starts and ends on or after it ends.

### EvaluationNotice
`Id`, `PerformanceYearId` (FK, Cascade), `EmployeeCode`, `Kind` (`Self3`, `Self1`, `Manager3`, `Manager1`, `HrOverdue`, stored as text), `SentAt`. Unique `(PerformanceYearId, EmployeeCode, Kind)`: each deadline email is sent once. It is a send log only; there is no separate Assessment entity. The deadlines work on the Evaluation columns of Objectives, plus `Objective.SelfRatingMissed` (bool: the manager rated it alone after the self deadline).

### HistoryEntry
`Id`, `EmployeeCode` (objective owner), `ObjectiveId`, `ObjectiveTitle` (snapshot), `Action`, `ActorEmployeeCode`, `Note`, `CreatedAt`.

Objective and HistoryEntry link people by `Users.EmployeeCode` (like UsersRole and ServicesPermission): every one of these columns is a foreign key to it with `DeleteBehavior.Restrict`. API responses for objectives still include the numeric `userId` (and `reviewedByUserId`) next to the codes, read through the relationship, because the frontend matches them to employees by id.

`HistoryAction`: `Created`, `Submitted`, `Approved`, `Rejected`, `SelfRated`, `ManagerApproved`, `ManagerReEvaluated`, `EmployeeSignedOff`, `EmployeeRequestedReview`.

### ActivityLog
Append-only. `Id`, `UserId`, `EmployeeCode`, `EmployeeName`, `SessionId`, `ActivityType`, `ServiceName`, `OccurredAt`, `Result`, `Details`, `AttemptedIdentifierMasked`.

- `ActivityType`: `Login Attempt`, `Login Success`, `Login Failed`, `Logout`, `Session Expired`, `Session Revoked`, `Service Opened`, `Access Denied`, `Service Permission Changed`, `Service Management Changed`
- `Service Permission Changed` records the administrator as the event user and the affected service in `ServiceName`. `Details` records the restriction or selection action and, for employee selection changes, the affected employee code. Repeating an already-saved state does not add a duplicate event.
- `Service Management Changed` records an administrator rename or soft deletion against the immutable service ID; existing audit rows are never rewritten.
- `Result`: `Attempt`, `Success`, `Failed`, `Denied`

### Project, ProjectManagerAssignment
- Project: `Id`, `Name`, `Description`, `TotalHours`, `StartDate`, `EndDate`, `CreatedBy`, `CreatedAt`, `IsActive`
- ProjectManagerAssignment: `ProjectId` + `ManagerId` (PK), `AssignedBy`, `AssignedAt`

### AvailableTask, TaskAssignment
- AvailableTask: `Id`, `Name` (max 200), `Description` (max 500), `StartDate`, `EndDate`, `IsActive`, `CreatedByManagerId`, `ProjectId`
- TaskAssignment: `TaskId` + `EmployeeId` (PK), `AssignedBy`, `AssignedAt`

### TimeSheet, TimeSheetEntry
- TimeSheet (one per employee per day): `Id`, `EmployeeId`, `WorkDate`, `WeekStartDate`, `Status`, `SubmittedAt`, `ReviewedAt`, `ApprovedBy` (the reviewer, also set on rejection)
- TimeSheetEntry (one per task per day): `Id`, `TimesheetId`, `TaskId`, `Minutes`

## 7. Performance Flow

### Objective status

```
Draft -> PendingApproval -> Approved
              |    ^
              v    |
            Rejected (employee edits, then resubmits)
```

- Employees submit drafts together, at least **3** at once, and only one time per version. After that they cannot create new objectives in that version.
- Objectives belong to the current performance year. Without a year that contains today, employees cannot write objectives and the objective lists are empty.
- Inside a year there is **no limit on versions**. Once the latest version is approved, the employee can **Revise** (until the year's end date, and not once the year's self-assessment window has opened): new objectives go into the next version, which is submitted, approved or rejected and evaluated from zero like any set. Earlier versions keep their ratings in the database and the history.
- The Objectives pages and endpoints work on each employee's **current set**: their latest version in the current (calendar) year (`ObjectiveCycle.InCurrentSets`). Evaluation works on the evaluation year instead (see Evaluation deadlines).
- Only `Draft` and `Rejected` objectives can be edited.
- The manager approves or rejects **all** of an employee's pending objectives together. Rejecting requires a reason.
- All rejected objectives are resubmitted together.
- `InProgress` and `Completed` exist in the enum, but nothing sets them.

### Evaluation status (per objective, only after `Approved`)

```
NotRated --self rating--> PendingManagerReview
                            |          ^
       first time: accept   |          | request review (no limit)
       or new rating+comment|          |
       later: reply only    v          |
                        AwaitingEmployeeResponse --sign off--> Resolved
```

- The manager decides once: accept the self rating or set a new one with a comment. After that `ManagerRating` is final and `/review` returns 400.
- Either decision waits for the employee. Only the employee's sign-off reaches `Resolved`.
- A later review request is answered with `/reply`: a message only (`ManagerReply`, history `ManagerReplied`). The rating and `ManagerAccepted` do not change.

### Evaluation deadlines (`EvaluationWindows`)
HR's windows on the year add deadlines to the Evaluation flow above. The flow itself does not change. A year without windows works as before: no limits, no deadline emails.
- **Evaluation year** (`ObjectiveCycle.EvaluationYearAsync`): the year whose self-assessment window opened most recently. It becomes the evaluation year when its self window opens and stays so, also after its own end date, until the next year's self window opens. Before any self window opened it is the calendar year. So in January employees can write the new year's objectives on the Objectives page while rating last year's on the Evaluations page.
- Every evaluation action works on the latest objective version in the evaluation year (`InEvaluationSets`): self, review, reply, sign-off, request-review and every list (`/evaluations/mine`, `/evaluations/team`, `windows`, `summary`, `team-rating-gap`). An older version or another year returns 404.
- Revise stays blocked for a year once its self window opens.
- Self-rating (`PUT /evaluations/objectives/{id}/self`) only inside the self window. Before it opens: 400 "The self-assessment opens on …". After it closes: 400 "The self-assessment deadline (…) has passed …".
- After the self window closes, an approved objective still `NotRated` can be rated by the manager alone: `PUT …/review` with a rating (1–5, comment optional). It sets `SelfRatingMissed = true` and history `ManagerRatedAlone`, emails the employee (`RatedWithoutSelf`) and goes to `AwaitingEmployeeResponse`. From there: sign off, ask for review, reply, as usual. The pages show "Employee did not submit a self-assessment before the deadline."
- The manager can review at any time, also before the manager window opens and after it closes (late). The manager window only sets the deadline for the reminders and the HR notice.
- Once the self window opens, objectives of that year can't be revised any more (`/objectives/cycle`: `canRevise: false`, `assessmentStarted: true`).
- `EvaluationDeadlineWorker` (at startup, then every `Evaluations:CheckIntervalMinutes`, default 60) queues on the Performance email queue. It covers employees whose latest version is all approved:
  - the employee, 3 days and 1 day before the self window closes, listing the objectives they have not rated
  - one email per manager, 3 days and 1 day before the manager window closes, listing every team member with objectives still to rate
  - every Admin (HR), the day after the manager window closes, listing the employees whose manager did not rate everything. A notice only: no auto-fill or reassignment.
  - A missed 3-day reminder is sent at the next check, unless the 1-day point has come.
- The windows can't be removed once a manager rated an objective alone in that year (`missedCount` > 0).

## 8. Timesheet Rules

- Work days are Sunday to Thursday, and `weekStart` is always a Sunday.
- Entries can be added, changed or deleted only for **today**.
- A task can be added once per day, and only if it is assigned to the employee, active and not ended.
- A day can have at most 8 hours. To submit a week, each of the 5 days must have **exactly** 8 hours.
- Week status: `Draft -> Submitted -> Approved` or `Rejected`. Only `Draft` and `Rejected` weeks can be edited or submitted.
- A manager creates tasks only under active projects assigned to them, with a start date of today or later and an end date after it.
- Managers manage only tasks they created. Deleting a task sets `IsActive = false`.

## 9. API Endpoints

All routes start with `/api`. "Logged in" means any active user. "Manager" endpoints work on the manager's own team only.

### Auth
| Method | Route | Access | Purpose |
| POST | `/auth/browser-session-group` | public, CSRF protected | establish/reuse the HttpOnly browser-group cookie; returns 204 |
| POST | `/auth/login` | public, CSRF protected | `{ email, password }`, returns `{ sessionId, user }` and sets a unique HttpOnly JWT cookie |
| POST | `/auth/logout` | logged in, CSRF protected | revoke all active sessions in the current browser group; returns 204 |
| GET | `/auth/me` | logged in | current user; requires and returns `X-Session-Id` |
| POST | `/auth/password-setup/request-otp` | public | `{ email }` |
| POST | `/auth/password-setup/verify-otp` | public | `{ email, otp }`, returns `{ message, verificationGrant }` |
| POST | `/auth/password-setup/set-password` | public | `{ email, verificationGrant, password, confirmPassword, recaptchaToken }` |

`user` is a `UserDto`: `id`, `employeeCode`, `fullName`, `displayName`, `email`, `position`, `departmentId`, `managerCode`, `managerName`, `managerEmail`, `isActive`, `isManager`, `role` (`"Admin"` or `null`).

### Users
| Method | Route | Access | Purpose |
|---|---|---|---|
| GET | `/users` | Admin | all users that are not deleted, with `departmentName` |
| GET | `/users/my-team` | Manager | direct reports (403 if there are none) |
| GET | `/users/{id}` | Admin, the user, or their manager | one user |
| POST | `/users` | Admin | `{ employeeCode, fullName, displayName, email, position, departmentId, managerCode?, role? }` |
| PUT | `/users/{id}` | Admin | same without `employeeCode`, plus `isActive?` |
| PUT | `/users/{id}/status` | Admin | `{ isActive }` |
| PUT | `/users/{id}/role` | Admin | make the user an Admin, no body |
| DELETE | `/users/{id}/role` | Admin | remove the Admin role |
| DELETE | `/users/{id}` | Admin | soft delete |

In `PUT /users/{id}`, leaving out `role` keeps the current role, while sending `role: null` removes Admin. Circular manager relationships are rejected.

### Departments
| Method | Route | Access | Purpose |
|---|---|---|---|
| GET | `/departments` | logged in | list |
| POST | `/departments` | Admin | `{ name }` |
| PUT | `/departments/{id}` | Admin | `{ name }` |

There is no delete endpoint.

### Objectives
| Method | Route | Access | Purpose |
|---|---|---|---|
| GET | `/objectives/mine` | logged in | my current set (latest version in the current year) |
| GET | `/objectives/cycle` | logged in | `{ year, version, canRevise, assessmentStarted }` |
| GET | `/performance-years` | Admin | years with `isCurrent`, `objectiveCount`, the four window dates and `missedCount` (objectives rated alone after a missed self deadline) |
| POST | `/performance-years` | Admin | `{ name, startDate, endDate }`; no overlaps, unique name |
| PUT | `/performance-years/{id}` | Admin | same body |
| DELETE | `/performance-years/{id}` | Admin | only a year without objectives |
| PUT | `/performance-years/{id}/assessment-windows` | Admin | `{ selfAssessmentStart, selfAssessmentEnd, managerAssessmentStart, managerAssessmentEnd }`, all four or all null; can't be cleared once `missedCount` > 0 |
| GET | `/evaluations/mine` | logged in | my objectives in the evaluation year (latest version); used by My Evaluations |
| GET | `/evaluations/team` | Manager | my active team's objectives in the evaluation year; used by Team Evaluations |
| GET | `/evaluations/windows` | logged in | the evaluation year: `{ year, windows }`; windows null when not set, else the 4 dates, `selfNotOpenYet`, `selfOpen`, `selfClosed`, `managerOpen`, `managerClosed`, `selfMissedMessage` |
| GET | `/evaluations/summary` | Admin | evaluation year, one count per employee: `{ year, windows, total, selfSubmitted, selfMissed, selfPending, waitingOnManager, managerOverdue, completed }` (counts only when windows are set). The same people as the deadline emails; `managerOverdue` is the HR-notice list |
| POST | `/objectives` | logged in | create a draft: `{ title, description, startDate, endDate }` |
| PUT | `/objectives/{id}` | owner | edit, same body |
| POST | `/objectives/submit-drafts` | logged in + submission permission | `{ ids: [] }` |
| POST | `/objectives/resubmit-rejected` | logged in + submission permission | no body |
| GET | `/objectives/team` | Manager | the team's objectives |
| POST | `/objectives/team/{userId}/approve` | Manager | approve all pending |
| POST | `/objectives/team/{userId}/reject` | Manager | `{ reason }` |

### Evaluations
| Method | Route | Access | Purpose |
|---|---|---|---|
| GET | `/evaluations/team-members` | Manager | `[{ id, fullName, email }]` |
| GET | `/evaluations/team-rating-gap` | Manager | `{ averageGap, objectiveCount }`: average of \|self rating - manager rating\| over my active team's objectives that have both (`averageGap` is null when `objectiveCount` is 0) |
| GET | `/evaluations/objectives/pending-evaluation` | logged in | my approved objectives with no self rating: `{ count, items }` |
| PUT | `/evaluations/objectives/{id}/self` | owner | `{ rating }` |
| PUT | `/evaluations/objectives/{id}/review` | Manager | first decision only: no `rating` accepts the self rating; `{ rating, comment }` changes it. 400 once `ManagerRating` is set. After the self deadline, on an unrated objective: `{ rating, comment? }` rates it alone |
| PUT | `/evaluations/objectives/{id}/reply` | Manager | `{ message }`, after a review request on a final rating; the rating stays |
| PUT | `/evaluations/objectives/{id}/signoff` | owner | accept the manager's final rating |
| PUT | `/evaluations/objectives/{id}/request-review` | owner | `{ message }` |

### History
| Method | Route | Access | Purpose |
|---|---|---|---|
| GET | `/history/mine` | logged in | my history |
| GET | `/history/user/{userId}` | the user, their manager, or Admin | a user's history |

### HR dashboard
| Method | Route | Access | Purpose |
|---|---|---|---|
| GET | `/hr/employees` | Admin | active employees who are not Admins |
| GET | `/hr/objectives` | Admin | all objectives of those employees |

There are no `/dashboard` endpoints. The frontend calculates the totals and charts.

### Services and activity
| Method | Route | Access | Purpose |
|---|---|---|---|
| GET | `/services` | logged in | accessible built-in services, including `serviceId`, `name`, `restricted`, `isSelected`, `hasAccess`, `canSubmit`, and `canApprove` |
| GET | `/services/configured` | logged in | accessible custom services with `serviceId`, `name`, `restricted`, `isSelected`, `hasAccess`, and `status` |
| POST | `/activity/service-opened` | logged in | `{ serviceName }`, logs the visit; 204, 403 or 404 |

### Administration
Selected employee counts include only active, non-deleted employees with an allowed permission. Access to an enabled, unrestricted service does not require a selection.

| Method | Route | Access | Purpose |
|---|---|---|---|
| GET | `/admin/administrators` | Admin | list Admins |
| GET | `/admin/services` | Admin | `{ services: [{ serviceId, name, displayName, isEnabled, restricted, selectedEmployeeCount }] }`; `serviceId` and `name` remain the immutable service key |
| PUT | `/admin/services/availability` | Admin | `{ serviceName, isEnabled }` |
| PUT | `/admin/services/restriction` | Admin | `{ serviceName, restricted }`; saves restriction status immediately and preserves selections |
| PUT | `/admin/services/{serviceId}/name` | Admin | `{ displayName }`; renames the visible label while preserving the service ID, permission rows, routes and functional key |
| DELETE | `/admin/services/{serviceId}` | Admin | Soft-deletes a manually added service; built-in `Performance` and `Timesheet` IDs return `409`; permissions and activity history are retained |
| GET | `/admin/service-permissions` | Admin | service settings and every non-deleted employee's selected and effective access state per service |
| POST | `/admin/service-permissions` | Admin | add a custom service, initially enabled and unrestricted with zero selections: `{ name }`; the supplied name becomes both the immutable service ID and initial display name |
| GET | `/admin/service-permissions/{employeeCode}` | Admin | built-in employee selection/effective-access state plus legacy `performance` and `timesheet` access flags |
| PUT | `/admin/service-permissions/{employeeCode}` | Admin | idempotently save one selection: `{ service, isAllowed }`; response includes service ID, restriction, selected count, selection and effective access |
| GET | `/admin/audit-logs` | Admin | Filter and page administrative changes |
| GET | `/admin/audit-logs/{id}` | Admin | Read one historical change |
| GET | `/admin/activity-logs` | Admin | paged log |
| GET | `/admin/activity-logs/export` | Admin | CSV, same filters |

Activity log filters: `employeeCode`, `activityType`, `serviceName`, `result`, `fromDate`, `toDate`. The list also takes `page` and `pageSize` (1 to 100, default 25) and returns `{ records, totalRecords, currentPage, pageSize, totalPages }`.

`serviceId` is the stable key stored in `ServiceCatalog.Name` and `ServicesPermission.Service`. `displayName` is the editable label. Rename and delete operations address the stable key. Renaming updates only the display label; soft deletion hides a custom service from active catalog responses without deleting its permission rows or historical Activity Logs.

### Timesheet: employee
| Method | Route | Access | Purpose |
|---|---|---|---|
| GET | `/timesheet/my-tasks?workDate=` | logged in | tasks assigned to me |
| GET | `/timesheet/week?weekStart=` | logged in | my week |
| POST | `/timesheet/entries` | logged in | `{ taskId, workDate }` |
| DELETE | `/timesheet/entries/{entryId}` | owner | remove an entry |
| PUT | `/timesheet/day` | logged in | `{ workDate, entries: [{ entryId, hours, minutes }] }` |
| POST | `/timesheet/submit` | logged in + submission permission | `{ weekStart }` |
| GET | `/timesheet/history?fromDate=&toDate=` | logged in | my weeks |

In the `week` and `history` responses, `projectId` and `projectName` actually hold the **task** id and name.

### Timesheet: manager
| Method | Route | Access | Purpose |
|---|---|---|---|
| GET | `/timesheet/manager/me` | Manager | `{ id }` |
| GET | `/timesheet/manager/projects` | Manager | active projects assigned to me |
| GET | `/timesheet/manager/tasks?projectId=` | Manager | my current tasks in a project (started and not ended) |
| POST | `/timesheet/manager/tasks` | Manager | `{ name, description?, startDate, endDate, projectId }` |
| DELETE | `/timesheet/manager/tasks/{taskId}` | Manager | deactivate a task |
| GET | `/timesheet/manager/employees` | Manager | my team: `[{ id, name }]` |
| GET | `/timesheet/manager/tasks/{taskId}/employees` | Manager | assigned employee ids |
| POST | `/timesheet/manager/tasks/{taskId}/assign` | Manager | `{ employeeIds: [] }`, only adds |
| GET | `/timesheet/manager/submitted-weeks?status=` | Manager | team weeks, default `Submitted` |
| GET | `/timesheet/manager/week?employeeId=&weekStart=` | Manager | an employee's week |
| POST | `/timesheet/manager/approve` | Manager | `{ employeeId, weekStart }` |
| POST | `/timesheet/manager/reject` | Manager | `{ employeeId, weekStart }`, no reason |

The `projectmanager/*` actions (create, delete and assign projects) are marked `[NonAction]`, so they are **not reachable**. Projects and their manager assignments have to be added directly in the database.

## 10. Permission Summary

| Action | Employee | Manager | Admin |
|---|---|---|---|
| Create and submit my own objectives and timesheet | yes | yes | yes |
| See team objectives and history | no | own team | all |
| Approve or reject objectives, rate objectives | no | own team | no |
| Create and assign tasks, review timesheets | no | own team | no |
| Manage users, departments, admins and services | no | no | yes |
| Read the activity log | no | no | yes |

Submitting also depends on the service gates in section 4.

### Service access

- `IsEnabled` is the global operational switch. A disabled service is unavailable regardless of restriction or selection.
- When `Restricted` is false, every active, non-deleted employee has access to an enabled service. Selection remains saved and visible but does not affect effective access.
- When `Restricted` is true, an employee has access only when their `ServicesPermission` row has `IsAllowed = true`. Missing or false rows mean unselected and denied.
- Admin role does not bypass service restrictions. Admin-only service management APIs remain available to Admins.
- The service-permissions PUT and restriction PUT save independently; clients do not need a bulk save. Responses distinguish `isSelected` from `hasAccess` and report `selectedEmployeeCount`.

## 11. Conventions

- JSON is camelCase and enums are sent as strings. Timesheet dates are `yyyy-MM-dd`.
- Status codes: 400 validation or business rule, 401 not logged in or session ended, 403 not allowed, 404 not found, 409 conflict, 500 unexpected.
- Error bodies are not uniform yet. The frontend must handle all of these:

| Shape | Where |
|---|---|
| `{ "title": "..." }` | objectives, evaluations |
| `{ "message": "..." }` | timesheet, admin, password setup, unexpected errors |
| plain string | login, users, departments, some password setup and permission errors |
| ProblemDetails with `errors` | automatic DTO validation |

- Never return `PasswordHash`. New endpoints should return DTOs. Departments still return entities.
- Each developer runs a local database. Share schema changes only through EF migrations.

## 12. Known Gaps

Places where the code does less than expected. Decide on each one, then update this file.

1. `EndDate` after `StartDate` and a non-empty `Title` are not validated for objectives.
2. An employee can send a new self rating at any time while the objective is `Approved`, even after `Resolved`. This reopens the review.
3. Objectives cannot be deleted, and drafts left out of the one-time submission can never be submitted.
4. `Progress`, `InProgress` and `Completed` are unused.
5. Reviewing a timesheet week that does not exist or is not `Submitted` returns 500 instead of 400.
6. Projects cannot be managed through the API (section 9).

## 13. Decisions and Open Questions

How the code currently answers the original questions:

| Question | Current behavior |
|---|---|
| Can HR approve or reject objectives? | No, only the employee's manager |
| Is there self-registration? | No, an Admin creates the account and the employee sets a password by OTP |
| Can a rejected objective be reopened? | Yes, by editing and resubmitting |

Still open:

1. Can employees start a new set of objectives for a new period? Right now they submit only once.
2. Should there be a "forgot password" flow?
3. Should rejecting a timesheet require a reason, as it does for objectives?

### Administrative Audit Trail

Both GET routes use the existing authenticated browser session and require Admin. Missing or invalid sessions return 401, other roles return 403. Responses are marked no-store. There are no audit mutation endpoints.

- GET /api/admin/audit-logs accepts page (default 1), pageSize (default 25, range 1-100), search (up to 200 characters), action, entityType, fromDate and toDate. Search matches part of the actor name or code, entity name or ID, or affected employee details. Action and entity type are exact filters. Dates are inclusive UTC calendar days in YYYY-MM-DD format. Invalid ranges, pagination and malformed dates return 400.
- The response contains page, pageSize, totalCount and items sorted by occurredAt descending, then id descending. GET /api/admin/audit-logs/{id} returns one item or 404.

Example item for a restricted, enabled service

```json
{
  "id": 42,
  "performedByUserId": 7,
  "performedByEmployeeCode": "E007",
  "performedByName": "Example Admin",
  "action": "Employee Access Granted",
  "entityType": "Service",
  "entityId": "Travel",
  "entityName": "Travel Requests",
  "oldValues": { "IsSelected": false, "HasAccess": false },
  "newValues": { "IsSelected": true, "HasAccess": true },
  "occurredAt": "2026-12-20T12:00:00Z",
  "result": "Success",
  "details": "E023 — Example Employee"
}
```

Snapshots are JSON objects with case-sensitive field names. Creation has null oldValues. Updates contain only changed fields. A single save can produce multiple distinct actions. Unchanged selections produce no record. HasAccess appears only when effective access changes. Service identity uses the immutable key. Employee and department IDs are decimal strings. Employee details retain the employee code. Names reflect the time of the operation.

- Employee actions include Employee Created, Employee Updated, Employee Deleted, Employee Activated, Employee Deactivated, Role Assigned, Role Removed, Manager Changed and Department Changed.
- Service actions include Service Created, Service Renamed, Service Deleted, Service Restricted, Service Unrestricted, Service Enabled, Service Disabled, Employee Access Granted and Employee Access Revoked.
- Department actions include Department Created and Department Updated. Department deletion is unsupported.

Only committed changes are recorded. AuditLogs is independent of authentication and service ActivityLogs. An audit persistence error rolls back the administrative transaction.
