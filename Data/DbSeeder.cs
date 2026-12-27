using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PerformanceApi.Models;
using PerformanceApi.Services;
using TimeSheetSystem.Models;

namespace PerformanceApi.Data;

// Demo data for Development. Runs only when the Users table is empty.
// Password for every account: Demo@123 (except hani@demo.com, who has none yet).
//
// Every objective goes through the Batch class at the bottom, which follows the same steps as
// ObjectivesController and EvaluationsController. That keeps the status, ratings, comments and
// History of each employee consistent with each other.
//
//   Account             Case
//   ------------------  ------------------------------------------------------------------
//   ceo@demo.com        Manager of the managers, no manager of their own, no objectives
//   admin@demo.com      Admin who is also a manager. Objectives approved, not rated yet
//   itadmin@demo.com    Admin who is not a manager (nobody reports to them), no objectives
//   pm@demo.com         Project Manager: owns every project, no team of their own
//   manager@demo.com    Engineering manager. Evaluation finished, approved as is
//   sara@demo.com       Marketing manager. Rated, waiting for the CEO's review
//   ziad@demo.com       Sales manager. Re-evaluated by the CEO, has to respond
//
//   Objectives
//   sami@demo.com       Nothing written yet
//   dana@demo.com       2 drafts (one more is needed to submit)
//   nadia@demo.com      4 drafts, ready to submit
//   omar@demo.com       Waiting for approval, first time
//   tariq@demo.com      Rejected, edited and sent again: waiting for approval
//   reem@demo.com       Waiting for approval, 5 objectives, just sent
//   rola@demo.com       Waiting for approval, the manager is the Admin
//   lina@demo.com       Rejected, has to edit and resubmit
//   adam@demo.com       Rejected twice
//
//   Evaluations (objectives approved)
//   huda@demo.com       Not rated yet
//   hadi@demo.com       Not rated yet: late, due today, due soon and not started objectives
//   maya@demo.com       Rated, waiting for the manager's review
//   khaled@demo.com     Re-evaluated, has to sign off or ask for review
//   rana@demo.com       Asked for another review, back with the manager
//   fadi@demo.com       Re-evaluated a second time, has to respond again
//   noor@demo.com       Finished: approved as is
//   yazan@demo.com      Finished: re-evaluated, then signed off
//   salma@demo.com      Finished: asked for a review, then the manager accepted the rating
//   basel@demo.com      Finished: every step (rejected, resubmitted, two reviews), low ratings
//
//   Accounts
//   hani@demo.com       No password yet (first-time password setup)
//   laith@demo.com      Not allowed to submit Performance
//   mona@demo.com       Not allowed to submit Timesheet. Objectives approved, not rated yet
//   inactive@demo.com   Deactivated, with a finished evaluation
//   deleted@demo.com    Soft deleted
//
//   Projects and Timesheet
//   pm@demo.com creates 6 projects and assigns them: Employee Portal and Mobile App to manager@demo.com,
//   Brand Refresh to sara@demo.com, CRM Rollout to ziad@demo.com, Hiring Process Upgrade to
//   admin@demo.com and Company Operations to ceo@demo.com. Each manager adds tasks to their project and
//   assigns them to their team (the CEO's team is the other managers, itadmin@demo.com and pm@demo.com).
//   Everyone with tasks filled last week (Sunday to Thursday, 8 hours a day) except mona@demo.com
//   (not allowed to submit Timesheet) and hani@demo.com (never signed in). Within each team the weeks
//   rotate: waiting for review, approved, rejected.
//
//   Overtime (Normal: manager only. Project: manager, then the Project Manager)
//   Every active employee with a manager has at least one request. Some cases:
//   noor@demo.com       Normal, waiting for the manager. Also a Project one approved last month
//   reem@demo.com       Normal, waiting for the manager (Sales)
//   maya@demo.com       Normal, returned by the manager: has to fix and resubmit
//   yazan@demo.com      Normal, returned, then resubmitted: waiting for the manager again
//   khaled@demo.com     Normal, approved as Paid
//   huda@demo.com       Normal, approved as Time Off
//   omar@demo.com       Project, waiting for the manager
//   tariq@demo.com      Project, approved by the manager: waiting for the Project Manager
//   fadi@demo.com       Project, returned by the Project Manager: back with the manager
//   rana@demo.com       Project, approved by both
//   lina@demo.com       Project, every step: returned by the PM, reapproved, then approved
public static class DbSeeder
{
    public static void Seed(AppDbContext db)
    {
        if (db.Users.Any()) return;

        // all or nothing: a failure half way must not leave a partly seeded database
        using var transaction = db.Database.BeginTransaction();

        // ---------------------------------------------------------------- departments
        int Dept(string name)
        {
            var d = new Department { Name = name };
            db.Departments.Add(d);
            db.SaveChanges();
            return d.Id;
        }

        var hrDept = Dept("HR");
        var engDept = Dept("Engineering");
        var mktDept = Dept("Marketing");
        var mgmtDept = Dept("Management");
        var salesDept = Dept("Sales");

        // ---------------------------------------------------------------- users
        var hasher = new PasswordHasher<User>();

        User NewUser(string employeeCode, string name, string position, string email, int deptId,
            User? manager = null, bool hasPassword = true)
        {
            var u = new User
            {
                EmployeeCode = employeeCode,
                FullName = name,
                DisplayName = name,
                Email = email,
                Position = position,
                DepartmentId = deptId,
                ManagerCode = manager?.EmployeeCode,
                ManagerName = manager?.FullName,
                ManagerEmail = manager?.Email,
                IsActive = true,
            };
            if (hasPassword) u.PasswordHash = hasher.HashPassword(u, "Demo@123");
            db.Users.Add(u);
            db.SaveChanges();
            return u;
        }

        var ceo = NewUser("EMP001", "Rami CEO", "Chief Executive Officer", "ceo@demo.com", mgmtDept);
        var admin = NewUser("EMP002", "Hala HR", "HR Administrator", "admin@demo.com", hrDept, ceo);
        var eng = NewUser("EMP003", "Manager Demo", "Engineering Manager", "manager@demo.com", engDept, ceo);
        var mkt = NewUser("EMP004", "Sara Manager", "Marketing Manager", "sara@demo.com", mktDept, ceo);

        var noor = NewUser("EMP005", "Noor Ahmad", "Software Engineer", "noor@demo.com", engDept, eng);
        var maya = NewUser("EMP006", "Maya Saleh", "Software Engineer", "maya@demo.com", engDept, eng);
        var omar = NewUser("EMP007", "Omar Khalil", "Software Engineer", "omar@demo.com", engDept, eng);
        var lina = NewUser("EMP008", "Lina Haddad", "UI/UX Designer", "lina@demo.com", engDept, eng);
        var khaled = NewUser("EMP009", "Khaled Nasser", "Marketing Specialist", "khaled@demo.com", mktDept, mkt);
        var huda = NewUser("EMP010", "Huda Yousef", "Brand Designer", "huda@demo.com", mktDept, mkt);
        var yazan = NewUser("EMP011", "Yazan Obeidat", "Marketing Specialist", "yazan@demo.com", mktDept, mkt);

        NewUser("EMP012", "Sami Qasem", "Junior Developer", "sami@demo.com", engDept, eng);
        var dana = NewUser("EMP013", "Dana Rashed", "QA Engineer", "dana@demo.com", engDept, eng);
        var tariq = NewUser("EMP014", "Tariq Zaid", "DevOps Engineer", "tariq@demo.com", engDept, eng);
        var rana = NewUser("EMP015", "Rana Issa", "Data Engineer", "rana@demo.com", engDept, eng);
        var fadi = NewUser("EMP016", "Fadi Mansour", "Mobile Developer", "fadi@demo.com", engDept, eng);

        var salma = NewUser("EMP017", "Salma Odeh", "Content Writer", "salma@demo.com", mktDept, mkt);
        var basel = NewUser("EMP018", "Basel Hamdan", "SEO Specialist", "basel@demo.com", mktDept, mkt);
        var nadia = NewUser("EMP019", "Nadia Farah", "Event Coordinator", "nadia@demo.com", mktDept, mkt);

        var sales = NewUser("EMP020", "Ziad Sales", "Sales Manager", "ziad@demo.com", salesDept, ceo);
        var reem = NewUser("EMP021", "Reem Salem", "Account Executive", "reem@demo.com", salesDept, sales);
        var hadi = NewUser("EMP022", "Hadi Barakat", "Sales Representative", "hadi@demo.com", salesDept, sales);
        var adam = NewUser("EMP023", "Adam Suleiman", "Sales Representative", "adam@demo.com", salesDept, sales);

        var rola = NewUser("EMP024", "Rola Nimer", "HR Specialist", "rola@demo.com", hrDept, admin);
        NewUser("EMP025", "Hani Awad", "Recruiter", "hani@demo.com", hrDept, admin, hasPassword: false);

        var laith = NewUser("EMP026", "Laith Karam", "Support Agent", "laith@demo.com", salesDept, sales);
        var mona = NewUser("EMP027", "Mona Jaber", "Support Agent", "mona@demo.com", salesDept, sales);
        var inactive = NewUser("EMP028", "Inactive Employee", "Software Engineer", "inactive@demo.com", engDept, eng);
        var deleted = NewUser("EMP029", "Deleted Employee", "Marketing Specialist", "deleted@demo.com", mktDept, mkt);
        // Admin with no direct reports, so the admin pages can be tried without the manager pages
        var itAdmin = NewUser("EMP030", "Yousef Admin", "IT Administrator", "itadmin@demo.com", mgmtDept, ceo);
        // Project Manager: every manager reports to them for projects, so the PM can assign them projects.
        // Nobody reports to them as a line manager.
        var pm = NewUser("EMP031", "Faris Jabri", "Project Manager", "pm@demo.com", engDept, ceo);
        foreach (var m in new[] { ceo, admin, eng, mkt, sales })
            m.ProjectManagerCode = pm.EmployeeCode;
        db.SaveChanges();

        // two Admins: one who manages a team (EMP002) and one who manages nobody (EMP030).
        // The SimplifyAdministrativeRoles migration and Scripts/TestAdministrativeRoles.mjs expect EMP002
        // as the only Admin, but they run on a copy of the real database, not on this demo data.
        db.UsersRoles.AddRange(
            new UsersRole { EmployeeCode = admin.EmployeeCode, RoleId = 1 },
            new UsersRole { EmployeeCode = itAdmin.EmployeeCode, RoleId = 1 });

        // Missing and false rows are unselected. Only restricted services require a selection.
        // Performance and Timesheet are restricted (AddServiceRestrictions), and that migration selects them
        // for the users that already exist. Do the same here, except for the two blocked demo cases.
        var blocked = new[] { (laith, "Performance"), (mona, "Timesheet") };
        foreach (var u in db.Users.Local.Where(u => u != deleted))
            foreach (var service in new[] { "Performance", "Timesheet" })
                db.ServicesPermissions.Add(new ServicesPermission
                {
                    EmployeeCode = u.EmployeeCode, Service = service, IsAllowed = !blocked.Contains((u, service))
                });

        // Overtime is added to the service catalog the way an admin adds a service in Service Management:
        // enabled and open to everyone. Admins can then restrict, disable, rename or delete it there,
        // and the dashboard follows the catalog.
        if (!db.ConfiguredServices.IgnoreQueryFilters().Any(s => s.Name == "Overtime"))
            db.ConfiguredServices.Add(new ConfiguredService
            {
                Name = "Overtime", DisplayName = "Overtime", IsEnabled = true, Restricted = false
            });
        db.SaveChanges();

        // ---------------------------------------------------------------- objectives
        // Obj(title, description, start, end): start and end are days from today.
        // The first number in every step is "days ago", so History always looks recent.
        static Goal Obj(string title, string description, int start, int end) => new(title, description, start, end);
        Batch New(User employee, User manager, double daysAgo, params Goal[] goals) =>
            new(db, employee, manager, daysAgo, goals);

        // --- drafts (nothing sent yet) ---
        New(dana, eng, 2,
            Obj("Automate regression tests", "Cover the 20 most used screens.", 5, 80),
            Obj("Shorten the test cycle", "Go from 3 days to 1 day per release.", 5, 60));

        New(nadia, mkt, 1,
            Obj("Organize the annual customer event", "At least 150 guests and 3 sponsors.", 10, 120),
            Obj("Build a supplier list", "Compare prices for 10 venues and 10 caterers.", 3, 45),
            Obj("Reduce event costs by 10%", "Compared with last year's budget.", 10, 120),
            Obj("Collect feedback after every event", "Reach a 40% response rate.", 10, 130));

        // --- waiting for approval ---
        New(omar, eng, 5,
            Obj("Set up CI pipeline", "Automate build and tests.", -2, 25),
            Obj("Learn Docker", "Containerize the API.", -2, 40),
            Obj("Improve test coverage", "Raise coverage above 80%.", -2, 35))
            .Submit(2);

        New(tariq, eng, 14,
            Obj("Move backups to the cloud", "Daily backups, tested with one restore a month.", -5, 50),
            Obj("Add monitoring alerts", "Alerts for CPU, memory and failed jobs.", -5, 40),
            Obj("Write a disaster recovery plan", "Agreed with the team and tested once.", -5, 70))
            .Submit(12).Reject(9, "Please add how you will measure each one.").Submit(1);

        New(reem, sales, 1,
            Obj("Close 12 new accounts", "At least 4 of them in the first month.", 0, 90),
            Obj("Visit 15 key clients", "One visit a week, with a short report.", 0, 100),
            Obj("Raise the renewal rate", "From 78% to 85%.", 0, 90),
            Obj("Keep the CRM up to date", "Every deal updated within 24 hours.", 0, 90),
            Obj("Complete the negotiation course", "Finish it and share a summary with the team.", 0, 45))
            .Submit(0.02);

        New(rola, admin, 6,
            Obj("Organize the employee files", "All files digital by the end of the period.", -3, 60),
            Obj("Plan monthly training sessions", "One session a month with an attendance list.", -3, 90),
            Obj("Shorten the onboarding", "From 10 days to 5 days.", -3, 45))
            .Submit(3);

        // --- rejected ---
        New(lina, eng, 15,
            Obj("Redesign the admin pages", "New layout for the admin area.", -10, 15),
            Obj("Create a design system", "Shared components and tokens.", -10, 15),
            Obj("Audit accessibility", "Check color contrast and keyboard navigation.", -10, 15))
            .Submit(10).Reject(8, "Too broad, split it into smaller goals.");

        New(adam, sales, 25,
            Obj("Double the sales in the north", "Open 2 new cities.", -15, 60),
            Obj("Make 40 calls a day", "Tracked in the CRM.", -15, 60),
            Obj("Learn the new product line", "Pass the product test with 90%.", -15, 30))
            .Submit(22).Reject(19, "Doubling the sales is not realistic for one quarter.")
            .Submit(12).Reject(7, "Better, but the first objective still has no clear target.");

        // --- approved, not rated yet ---
        New(huda, mkt, 30,
            Obj("Brand guidelines v2", "Update logo and colors guide.", -25, 35),
            Obj("Redesign packaging", "New packaging for the product line.", -20, 40),
            Obj("Social media style guide", "Define templates per platform.", -15, 45))
            .Submit(27).Approve(24);

        New(admin, ceo, 35,
            Obj("Improve hiring process", "Cut time-to-hire to 30 days.", -30, 40),
            Obj("Employee satisfaction survey", "Run the survey and share the results.", -25, 35),
            Obj("Update onboarding checklist", "Refresh the new-hire checklist.", -20, 30))
            .Submit(30).Approve(27);

        New(mona, sales, 4,
            Obj("Answer tickets faster", "Average first reply under 2 hours.", 0, 90),
            Obj("Update the help articles", "Review the 30 most read articles.", 0, 60),
            Obj("Improve customer satisfaction", "Raise the survey score from 4.1 to 4.5.", 0, 90))
            .Submit(3).Approve(1);

        // one objective for every deadline label on the dashboard
        New(hadi, sales, 70,
            Obj("Win back 5 lost clients", "Contact every client lost this year.", -60, -6),
            Obj("Prepare the price comparison", "Compare us with 4 competitors.", -50, 0),
            Obj("Train the new representative", "Join them on their first 10 visits.", -40, 5),
            Obj("Reach the quarterly target", "120,000 JOD in closed deals.", -30, 45),
            Obj("Launch the partner program", "Sign the first 3 partners.", 15, 110))
            .Submit(66).Approve(63);

        // --- rated, waiting for the manager's review ---
        New(maya, eng, 45,
            Obj("Migrate to .NET 10", "Upgrade the old services.", -40, 10),
            Obj("Improve onboarding docs", "Rewrite the setup guide.", -35, 15),
            Obj("Set up logging dashboard", "Centralize service logs.", -30, 20))
            .Submit(42).Approve(38).SelfRate(3, 4, 4, 3);

        New(mkt, ceo, 45,
            Obj("Expand regional campaigns", "Launch in 2 new regions.", -40, 10),
            Obj("Rebuild brand tracking", "Stand up a brand-health dashboard.", -35, 15),
            Obj("Mentor the marketing team", "Pair each specialist with a growth goal.", -30, 20))
            .Submit(41).Approve(37).SelfRate(4, 4, 3, 4);

        // --- re-evaluated, waiting for the employee ---
        New(khaled, mkt, 50,
            Obj("Launch the winter campaign", "Plan and launch on 3 channels.", -45, 5),
            Obj("Grow newsletter", "Reach 2,000 subscribers.", -40, 20),
            Obj("Run social media ads", "Launch paid campaigns on 2 platforms.", -35, 25))
            .Submit(47).Approve(43).SelfRate(10, 3, 4, 5)
            .ReEvaluate(3, "Solid work overall, but a few targets slipped on timing and budget.", 4, 3, 4);

        New(sales, ceo, 60,
            Obj("Grow the yearly revenue by 15%", "Compared with last year.", -55, 20),
            Obj("Hire 2 sales representatives", "Both fully trained within the period.", -50, 10),
            Obj("Introduce weekly pipeline reviews", "One short meeting every Sunday.", -50, 30))
            .Submit(57).Approve(54).SelfRate(8, 5, 4, 5)
            .ReEvaluate(1, "Great hiring. Revenue is at 11%, so I lowered that one.", 3, 5, 5);

        // --- asked for another review, back with the manager ---
        New(rana, eng, 55,
            Obj("Build the data warehouse", "Daily load from 4 systems.", -50, 10),
            Obj("Clean the customer data", "Remove duplicates and fix missing fields.", -45, 5),
            Obj("Document the data model", "One page for every table.", -40, 25))
            .Submit(52).Approve(48).SelfRate(12, 5, 4, 4)
            .ReEvaluate(7, "The warehouse loads only 3 of the 4 systems so far.", 3, 4, 4)
            .RequestReview(2, "The fourth system went live last week. Could you look again?");

        // --- second re-evaluation, waiting for the employee again ---
        New(fadi, eng, 62,
            Obj("Release the Android app", "Published in the store with a 4+ rating.", -58, 8),
            Obj("Reduce app crashes", "Crash-free sessions above 99%.", -55, 12),
            Obj("Add offline mode", "The main screens work without internet.", -50, 30),
            Obj("Support dark mode", "All screens follow the phone setting.", -40, 30))
            .Submit(59).Approve(56).SelfRate(16, 5, 5, 4, 4)
            .ReEvaluate(12, "The app is out, but crashes are still high.", 4, 2, 3, 4)
            .RequestReview(9, "Crashes dropped to 0.8% after the last update.")
            .ReEvaluate(1, "Thanks, I raised the crash rating. Offline mode is still missing two screens.", 4, 4, 3, 4);

        // --- finished ---
        New(noor, eng, 70,
            Obj("Build the reports module", "Deliver 5 reports with export to Excel.", -60, 20),
            Obj("Reduce API response time", "Bring average response under 300ms.", -30, 45),
            Obj("Write unit tests", "Cover the services with 70% tests.", -20, 60))
            .Submit(65).Approve(60).SelfRate(10, 5, 4, 4).ApproveRatings(7);

        New(eng, ceo, 60,
            Obj("Grow engineering headcount", "Hire 3 engineers this quarter.", -55, 10),
            Obj("Cut deployment time", "Get deploys under 10 minutes.", -50, 15),
            Obj("Run quarterly 1:1s", "Meet every report at least monthly.", -45, 20))
            .Submit(55).Approve(50).SelfRate(12, 5, 4, 4).ApproveRatings(9);

        New(yazan, mkt, 55,
            Obj("Competitor analysis report", "Survey the top 5 competitors.", -50, 10),
            Obj("Improve ad targeting", "Tighten audience segments.", -45, 15),
            Obj("Launch referral program", "Design and pilot a referral incentive.", -40, 20))
            .Submit(50).Approve(45).SelfRate(20, 4, 5, 4)
            .ReEvaluate(15, "Good work overall, but a couple of targets came in short or over budget.", 3, 4, 3)
            .SignOff(12);

        New(salma, mkt, 65,
            Obj("Publish 24 blog articles", "Two a week, reviewed before publishing.", -60, -3),
            Obj("Rewrite the website pages", "Clear text for the 10 main pages.", -55, 5),
            Obj("Create a content calendar", "Planned 2 months ahead.", -50, 15))
            .Submit(62).Approve(58).SelfRate(14, 5, 4, 5)
            .ReEvaluate(11, "I counted 18 articles, not 24.", 3, 4, 5)
            .RequestReview(8, "6 more were published on the partner site, links are in the report.")
            .ApproveRatings(5);

        New(basel, mkt, 100,
            Obj("Reach the first page for 20 keywords", "Starting from 6 keywords.", -85, -10),
            Obj("Fix the broken links", "No broken links in the monthly scan.", -85, -30),
            Obj("Improve page speed", "Score above 90 on mobile.", -80, -15),
            Obj("Write monthly SEO reports", "Sent in the first week of each month.", -80, -5),
            Obj("Train the content team on SEO", "Two workshops.", -70, -20))
            .Submit(97).Reject(94, "Add the current numbers so we can compare.").Submit(91).Approve(88)
            .SelfRate(25, 3, 4, 3, 2, 3)
            .ReEvaluate(21, "Only 8 keywords reached the first page and one workshop was held.", 1, 4, 2, 1, 2)
            .RequestReview(18, "The second workshop was moved by the content team, not by me.")
            .ReEvaluate(14, "Fair point about the workshop. The other ratings stay.", 1, 4, 2, 1, 3)
            .SignOff(10);

        // --- accounts that can no longer log in, but keep their data ---
        New(inactive, eng, 120,
            Obj("Maintain the old website", "Monthly updates.", -110, -30),
            Obj("Archive old projects", "Move them to cold storage.", -110, -40),
            Obj("Hand over the documentation", "Reviewed by the team.", -100, -20))
            .Submit(115).Approve(112).SelfRate(40, 3, 3, 4).ApproveRatings(36);

        New(deleted, mkt, 90,
            Obj("Plan the summer campaign", "Ready two months before launch.", -80, 0),
            Obj("Update the media contacts", "At least 50 contacts.", -80, -20),
            Obj("Prepare the press kit", "In Arabic and English.", -80, -10))
            .Submit(86);

        inactive.IsActive = false;
        deleted.IsActive = false;
        deleted.IsDeleted = true;
        deleted.DeletedAt = DateTime.UtcNow.AddDays(-30);
        db.SaveChanges();

        // ---------------------------------------------------------------- period evaluations
        // Score is 0 to 100, at most one per employee and period. quartersAgo 1 = last quarter.
        var today = DateTime.UtcNow.Date;
        var thisQuarter = new DateTime(today.Year, (today.Month - 1) / 3 * 3 + 1, 1, 0, 0, 0, DateTimeKind.Utc);

        void Eval(User manager, User employee, int quartersAgo, decimal score, string comment)
        {
            var start = thisQuarter.AddMonths(-3 * quartersAgo);
            db.Evaluations.Add(new Evaluation
            {
                UserId = employee.Id,
                ManagerId = manager.Id,
                Period = $"{start.Year} Q{(start.Month - 1) / 3 + 1}",
                Score = score,
                Comment = comment,
                CreatedAt = start.AddMonths(3).AddDays(-2).AddHours(9), // just before the quarter ends
            });
        }

        // several periods: going up, going down and steady
        Eval(eng, noor, 3, 79.5m, "Good start with the team.");
        Eval(eng, noor, 2, 88, "Strong delivery and good communication.");
        Eval(eng, noor, 1, 92, "Excellent quarter.");
        Eval(mkt, basel, 3, 70, "Reliable, but needs to plan further ahead.");
        Eval(mkt, basel, 2, 61.25m, "Several reports were late.");
        Eval(mkt, basel, 1, 48, "Most targets were missed. We agreed on a plan for next quarter.");
        Eval(eng, fadi, 2, 80, "Good progress on the app.");
        Eval(eng, fadi, 1, 80, "Same solid level.");

        // one period
        Eval(eng, maya, 1, 81, "Solid, needs to plan time better.");
        Eval(eng, omar, 1, 74, "Good start, needs more initiative.");
        Eval(eng, rana, 1, 100, "Every target reached.");
        Eval(eng, inactive, 2, 68, "Handed over the work well.");
        Eval(mkt, khaled, 1, 85, "Creative and reliable.");
        Eval(mkt, huda, 1, 90, "Great ownership of the brand work.");
        Eval(mkt, yazan, 1, 77.75m, ""); // no comment
        Eval(sales, hadi, 1, 55, "Below target, but improving every month.");
        Eval(ceo, admin, 1, 87, "Good work on the hiring process.");
        Eval(ceo, eng, 1, 90, "Excellent team leadership.");
        Eval(ceo, mkt, 1, 83, "Good growth in a tough quarter.");
        Eval(ceo, sales, 1, 86.5m, "The new pipeline reviews work well.");
        db.SaveChanges();

        // ---------------------------------------------------------------- projects and tasks
        // Same order as the app: the Project Manager creates projects and assigns them to managers, each
        // manager adds tasks to their project and assigns them to their team. A task is what lets an
        // employee fill a Timesheet and file Project overtime.
        var jordanToday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Overtime.Amman));
        var tasksOf = new Dictionary<User, List<AvailableTask>>();

        Project NewProject(string name, string description, int hours, User manager)
        {
            var p = new Project
            {
                Name = name,
                Description = description,
                TotalHours = hours,
                StartDate = jordanToday.AddDays(-90),
                EndDate = jordanToday.AddDays(90),
                CreatedBy = pm.Id,
                CreatedAt = DateTime.UtcNow.AddDays(-90),
            };
            db.Projects.Add(p);
            // same check as AssignProject: the manager reports to this Project Manager and has a team
            if (manager.ProjectManagerCode != pm.EmployeeCode)
                throw new InvalidOperationException($"{manager.Email} does not report to the Project Manager.");
            db.ProjectManagerAssignments.Add(new ProjectManagerAssignment
            {
                Project = p, ManagerId = manager.Id, AssignedBy = pm.Id, AssignedAt = DateTime.UtcNow.AddDays(-85)
            });
            return p;
        }

        void NewTask(Project project, User manager, string name, string description, params User[] employees)
        {
            if (!db.ProjectManagerAssignments.Local.Any(a => a.Project == project && a.ManagerId == manager.Id))
                throw new InvalidOperationException($"{project.Name} is not assigned to {manager.Email}.");
            var task = new AvailableTask
            {
                Name = name,
                Description = description,
                StartDate = project.StartDate!.Value,
                EndDate = project.EndDate!.Value,
                CreatedByManagerId = manager.Id,
                Project = project,
            };
            db.AvailableTasks.Add(task);
            foreach (var e in employees)
            {
                if (e.ManagerCode != manager.EmployeeCode)
                    throw new InvalidOperationException($"{e.Email} is not in the team of {manager.Email}.");
                db.TaskAssignments.Add(new TaskAssignment
                {
                    Task = task, EmployeeId = e.Id, AssignedBy = manager.Id, AssignedAt = DateTime.UtcNow.AddDays(-80)
                });
                if (!tasksOf.TryGetValue(e, out var list)) tasksOf[e] = list = [];
                list.Add(task);
            }
        }

        var sami = db.Users.Local.Single(u => u.EmployeeCode == "EMP012");
        var hani = db.Users.Local.Single(u => u.EmployeeCode == "EMP025");

        var portal = NewProject("Employee Portal", "Self-service portal for leave, payslips and requests.", 1200, eng);
        var mobile = NewProject("Mobile App", "iOS and Android app for the employee portal.", 800, eng);
        var brand = NewProject("Brand Refresh", "New brand guidelines, website content and launch campaign.", 600, mkt);
        var crm = NewProject("CRM Rollout", "Move the sales team to the new CRM.", 500, sales);
        var hiring = NewProject("Hiring Process Upgrade", "Faster interviews and a clear onboarding guide.", 300, admin);
        var ops = NewProject("Company Operations", "Team management, reporting and internal support.", 900, ceo);

        NewTask(portal, eng, "Portal backend", "APIs for leave and payslip requests.", noor, omar, rana, sami);
        NewTask(portal, eng, "Portal screens", "Leave and payslip pages.", maya, lina, dana);
        NewTask(portal, eng, "Testing and code review", "Review pull requests and test each release.",
            noor, omar, rana, sami, maya, dana);
        NewTask(mobile, eng, "Mobile release", "Build, test and publish the app.", tariq, fadi, lina);
        NewTask(mobile, eng, "App store support", "Answer store reviews and fix reported crashes.", tariq, fadi);

        NewTask(brand, mkt, "Brand guidelines", "Logo, colors and tone of voice.", khaled, huda, yazan);
        NewTask(brand, mkt, "Website content", "Rewrite the main website pages.", khaled, salma, basel, nadia);
        NewTask(brand, mkt, "Launch campaign", "Social posts, ads and the launch event.", huda, yazan, salma, basel, nadia);

        NewTask(crm, sales, "Customer data cleanup", "Fix duplicates and missing contacts before the move.",
            reem, hadi, adam, laith, mona);
        NewTask(crm, sales, "CRM training", "Learn the new CRM and train new hires.", reem, hadi, adam, laith, mona);

        NewTask(hiring, admin, "Interview process", "Shorter interview rounds and shared scorecards.", rola, hani);
        NewTask(hiring, admin, "Onboarding guide", "First-week guide for new employees.", rola, hani);

        NewTask(ops, ceo, "Team management", "One-to-ones, planning and team reviews.", admin, eng, mkt, sales);
        NewTask(ops, ceo, "Monthly reporting", "Monthly numbers for the management meeting.",
            admin, eng, mkt, sales, itAdmin, pm);
        NewTask(ops, ceo, "IT and project support", "Accounts, devices and project tooling.", itAdmin, pm);
        db.SaveChanges();

        // ---------------------------------------------------------------- timesheets
        // Last week, Sunday to Thursday, exactly 8 hours a day: what SubmitWeek requires. Weeks rotate
        // inside each team so every manager has some waiting for review.
        var lastSunday = jordanToday.AddDays(-(int)jordanToday.DayOfWeek - 7);
        var submittedAt = lastSunday.AddDays(4).ToDateTime(new TimeOnly(17, 0)); // Thursday, like DateTime.Now
        var reviewedAt = submittedAt.AddMinutes(90);
        int[][] splits = [[300, 180], [240, 240], [360, 120], [180, 300], [480, 0]];
        string[] rotation = ["Submitted", "Approved", "Rejected"];
        var noTimesheet = new[] { mona, hani };

        foreach (var team in tasksOf.Keys.Except(noTimesheet).GroupBy(e => e.ManagerCode).OrderBy(g => g.Key))
        {
            var manager = db.Users.Local.Single(u => u.EmployeeCode == team.Key);
            int turn = 0;
            foreach (var employee in team.OrderBy(e => e.EmployeeCode))
            {
                var status = rotation[turn++ % rotation.Length];
                var tasks = tasksOf[employee];
                for (int day = 0; day < 5; day++)
                {
                    var sheet = new TimeSheet
                    {
                        EmployeeId = employee.Id,
                        WorkDate = lastSunday.AddDays(day),
                        WeekStartDate = lastSunday,
                        Status = status,
                        SubmittedAt = submittedAt,
                        ReviewedAt = status == "Submitted" ? null : reviewedAt,
                        ApprovedBy = status == "Submitted" ? null : manager.Id,
                    };
                    int[] minutes = tasks.Count == 1 ? [480] : splits[day];
                    for (int t = 0; t < minutes.Length; t++)
                        if (minutes[t] > 0)
                            sheet.Entries.Add(new TimeSheetEntry { Task = tasks[t], Minutes = minutes[t] });
                    if (sheet.Entries.Sum(e => e.Minutes) != 480)
                        throw new InvalidOperationException($"Demo timesheet of {employee.Email} is not 8 hours.");
                    db.Timesheets.Add(sheet);
                }
            }
        }
        db.SaveChanges();

        // ---------------------------------------------------------------- overtime
        Overtime Ot(User employee, User manager, Project? project, int workDaysAgo, int startHour, int hours,
            string reason) => new(db, employee, manager, pm, project, jordanToday, workDaysAgo, startHour, hours, reason);

        // --- Normal ---
        Ot(noor, eng, null, 4, 18, 3, "Fixed a production bug after the release.").Submit(2.5);
        Ot(reem, sales, null, 3, 19, 2, "Prepared the proposal for a client meeting the next morning.").Submit(1.5);
        Ot(maya, eng, null, 6, 17, 2, "Supported the support team with a data issue.").Submit(4.8)
            .Return("The support call ended at 18:00. Please correct the end time.", 3.5);
        Ot(yazan, mkt, null, 10, 17, 3, "Finished the campaign report.").Submit(8.5)
            .Return("Please add which campaign this was for.", 7)
            .Resubmit(5);
        Ot(khaled, mkt, null, 9, 18, 4, "Ran the product launch live stream.").Submit(7.5).Approve("Paid", 6);
        Ot(huda, mkt, null, 12, 16, 3, "Redesigned the event banners before printing.").Submit(10.5).Approve("TimeOff", 9);

        // --- Project ---
        Ot(omar, eng, portal, 5, 18, 3, "Finished the leave request API before the demo.").Submit(3.5);
        Ot(tariq, eng, mobile, 7, 17, 4, "Fixed the build pipeline for the app store release.").Submit(5.5)
            .Approve("Paid", 4);
        Ot(fadi, eng, mobile, 11, 18, 3, "Tested the release on older phones.").Submit(9.5)
            .Approve("TimeOff", 8)
            .PmReturn("These hours are already in the release plan. Please check with the employee.", 6);
        Ot(rana, eng, portal, 14, 17, 5, "Migrated the payslip data to the new tables.").Submit(12.5)
            .Approve("TimeOff", 11)
            .PmApprove(10);
        Ot(lina, eng, mobile, 16, 18, 3, "Updated the app screens after user testing.").Submit(14.5)
            .Approve("Paid", 13)
            .PmReturn("Which task was this for?", 12)
            .Approve("Paid", 11)
            .PmApprove(9.5);
        Ot(noor, eng, portal, 35, 18, 4, "Deployed the first portal version.").Submit(33)
            .Approve("Paid", 32)
            .PmApprove(31);

        // --- everyone else: one request each ---
        Ot(sami, eng, portal, 4, 17, 2, "Finished the payslip API tests.").Submit(2.6);
        Ot(dana, eng, portal, 8, 17, 3, "Ran the full regression before the release.").Submit(6.5)
            .Approve("TimeOff", 5);
        Ot(salma, mkt, brand, 13, 17, 3, "Rewrote the About page for the new brand.").Submit(11.5)
            .Approve("Paid", 10)
            .PmApprove(9);
        Ot(basel, mkt, null, 5, 18, 2, "Fixed broken links found by the SEO audit.").Submit(3.5);
        Ot(nadia, mkt, brand, 9, 18, 4, "Set up the launch event venue.").Submit(7.5)
            .Approve("Paid", 6.5)
            .PmReturn("The launch event is next month. Please check the date.", 5);
        Ot(hadi, sales, crm, 6, 17, 2, "Cleaned up duplicate customers before the move.").Submit(4.5);
        Ot(adam, sales, null, 7, 18, 3, "Prepared quotes for three new clients.").Submit(5.5)
            .Return("Please add the client names to the reason.", 4);
        Ot(laith, sales, crm, 15, 17, 3, "Moved the support tickets to the new CRM.").Submit(13.5)
            .Approve("TimeOff", 12)
            .PmApprove(11);
        Ot(mona, sales, null, 11, 18, 2, "Covered the support line during a busy evening.").Submit(9.5)
            .Approve("Paid", 8);
        Ot(rola, admin, hiring, 10, 17, 3, "Ran extra interviews for the open roles.").Submit(8.5)
            .Approve("Paid", 7);
        Ot(admin, ceo, ops, 5, 18, 2, "Prepared the quarterly team review.").Submit(3.6);
        Ot(eng, ceo, null, 12, 19, 3, "Supported the team during the production incident.").Submit(10.5)
            .Approve("TimeOff", 9);
        Ot(mkt, ceo, ops, 17, 17, 3, "Finished the monthly marketing report.").Submit(15.5)
            .Approve("Paid", 14)
            .PmApprove(13);
        Ot(sales, ceo, null, 3, 18, 2, "Closed the end-of-month deals.").Submit(1.6);
        Ot(itAdmin, ceo, null, 8, 19, 3, "Replaced the office network switch.").Submit(6.5)
            .Return("Please split the setup time from the testing time.", 5);
        Ot(pm, ceo, null, 6, 18, 2, "Planned the next quarter's projects.").Submit(4.5)
            .Approve("Paid", 3.5);

        SeedPeriodBalances(db, jordanToday);
        transaction.Commit();
    }

    // Explicit upgrade for a local phase2 demo database already populated by the earlier seeder.
    public static async Task SeedExistingOvertimeAsync(AppDbContext db)
    {
        var connection = db.Database.GetDbConnection();
        if (!connection.DataSource.Equals(@"(localdb)\MSSQLLocalDB", StringComparison.OrdinalIgnoreCase) ||
            connection.Database != "e_servicesDB_phase2")
            throw new InvalidOperationException("Only the local phase2 demo database can be seeded.");

        await using var transaction = await db.Database.BeginTransactionAsync();
        await OvertimePeriodService.LockAsync(db);
        if (await db.OvertimePeriods.AnyAsync())
        {
            Console.WriteLine("Overtime periods already configured. No changes made.");
            return;
        }

        await db.Departments.LoadAsync();
        await db.Users.LoadAsync();
        await db.Projects.LoadAsync();
        await db.TaskAssignments.Include(a => a.Task).LoadAsync();
        await db.OvertimeRequests.LoadAsync();
        SeedPeriodBalances(db, OvertimePeriodService.Today());
        await transaction.CommitAsync();
        Console.WriteLine("Demo periods and request entries saved.");
    }

    private static void SeedPeriodBalances(AppDbContext db, DateOnly jordanToday)
    {
        int DepartmentId(string name) => db.Departments.Local.Single(d => d.Name == name).Id;
        var engDept = DepartmentId("Engineering");
        var hrDept = DepartmentId("HR");
        var mktDept = DepartmentId("Marketing");
        var mgmtDept = DepartmentId("Management");
        var salesDept = DepartmentId("Sales");
        var admin = db.Users.Local.Single(u => u.Email == "admin@demo.com");
        var eng = db.Users.Local.Single(u => u.Email == "manager@demo.com");
        var portal = db.Projects.Local.Single(p => p.Name == "Employee Portal" && p.IsActive);
        var pm = db.Users.Local.Single(u => u.Id == portal.CreatedBy);
        var employees = db.Users.Local.Where(u => u.DepartmentId == engDept && u.IsActive &&
            u.ManagerCode == eng.EmployeeCode && db.TaskAssignments.Local.Any(a =>
                a.EmployeeId == u.Id && a.Task.ProjectId == portal.Id && a.Task.IsActive))
            .OrderBy(u => u.EmployeeCode).ToList();

        void AddPeriod(int departmentId, int startOffset, int endOffset, int hours)
        {
            db.OvertimePeriods.Add(new OvertimePeriod
            {
                DepartmentId = departmentId,
                StartDate = jordanToday.AddDays(startOffset),
                EndDate = jordanToday.AddDays(endOffset),
                AllocatedMinutes = hours * 60,
                CreatedBy = admin.Id
            });
        }

        AddPeriod(engDept, -45, -23, 160);
        AddPeriod(engDept, -22, -8, 120);
        AddPeriod(engDept, -7, 18, 240);
        AddPeriod(hrDept, -45, -6, 120);
        AddPeriod(hrDept, -5, 9, 100);
        AddPeriod(mktDept, -45, -13, 120);
        AddPeriod(mktDept, -12, 14, 180);
        AddPeriod(mgmtDept, -45, -9, 120);
        AddPeriod(mgmtDept, -8, 20, 160);
        AddPeriod(salesDept, -45, -11, 120);
        // CRM Rollout is active but Sales has no coverage today.
        AddPeriod(salesDept, -10, -1, 180);
        db.SaveChanges();
        var demoPeriods = db.OvertimePeriods.Local.ToList();

        var noor = employees.Single(u => u.Email == "noor@demo.com");
        var boundary = jordanToday.AddDays(-8).ToDateTime(new TimeOnly(23, 0));
        if (!db.OvertimeRequests.Local.Any(r => r.EmployeeId == noor.Id &&
            r.StartDateTime < boundary.AddHours(2) && r.EndDateTime > boundary))
            new Overtime(db, noor, eng, pm, portal, jordanToday, 8, 23, 2, "Completed an overnight deployment.")
                .Submit(6).Approve("Paid", 5).PmApprove(4);

        var engineeringPeriod = demoPeriods.Single(period => period.DepartmentId == engDept &&
            period.StartDate == jordanToday.AddDays(-7));
        var engineeringEmployees = db.Users.Local.Where(user => user.DepartmentId == engDept)
            .Select(user => user.Id).ToHashSet();

        // Add realistic, separate review records to reproduce the example balance from actual requests.
        void FillEngineeringBalance(string status, int targetMinutes)
        {
            var existingMinutes = db.OvertimeRequests.Local
                .Where(request => engineeringEmployees.Contains(request.EmployeeId) &&
                    request.Status == status && request.CompensationType == "Paid")
                .SelectMany(request => OvertimePeriodService.BuildEntries(request, request.StartDateTime,
                    request.EndDateTime, demoPeriods.Where(period => period.DepartmentId == engDept).ToList()))
                .Where(entry => entry.OvertimePeriodId == engineeringPeriod.Id).Sum(entry => entry.Minutes);
            int remaining = targetMinutes - existingMinutes;
            foreach (var employee in employees)
            {
                for (int daysAgo = 2; daysAgo <= 7 && remaining > 0; daysAgo++)
                {
                    int hours = Math.Min(5, remaining / 60);
                    var start = jordanToday.AddDays(-daysAgo).ToDateTime(new TimeOnly(17, 0));
                    var end = start.AddHours(hours);
                    if (db.OvertimeRequests.Local.Any(request => request.EmployeeId == employee.Id &&
                        request.StartDateTime < end && request.EndDateTime > start))
                        continue;

                    var overtime = new Overtime(db, employee, eng, pm, portal, jordanToday, daysAgo, 17, hours,
                        "Verified the portal release and resolved deployment issues.")
                        .Submit(daysAgo - 1).Approve("Paid", daysAgo - 1.25);
                    if (status == "Approved") overtime.PmApprove(daysAgo - 1.5);
                    remaining -= hours * 60;
                }
            }
            if (remaining > 0) throw new InvalidOperationException("Demo Engineering overtime balance could not be populated.");
        }

        FillEngineeringBalance("Approved", 105 * 60);
        FillEngineeringBalance("ApprovedByManager", 45 * 60);

        foreach (var request in db.OvertimeRequests.Local.ToList())
        {
            var employee = db.Users.Local.Single(user => user.Id == request.EmployeeId);
            var periods = demoPeriods.Where(period => period.DepartmentId == employee.DepartmentId).ToList();
            db.OvertimePeriodEntries.AddRange(OvertimePeriodService.BuildEntries(
                request, request.StartDateTime, request.EndDateTime, periods));
        }

        db.SaveChanges();
    }

    private sealed record Goal(string Title, string Description, int Start, int End);

    // The objectives of one employee. They are submitted, approved and rated together, so every
    // step applies to all of them and writes one History entry for each. A step throws when the
    // real app would not allow it at that point.
    private sealed class Batch
    {
        private const int MinObjectives = 3; // same as ObjectivesController

        private readonly AppDbContext _db;
        private readonly User _employee;
        private readonly User _manager;
        private readonly List<Objective> _objectives;
        private readonly DateTime _now = DateTime.UtcNow;

        public Batch(AppDbContext db, User employee, User manager, double daysAgo, Goal[] goals)
        {
            _db = db;
            _employee = employee;
            _manager = manager;

            var created = _now.AddDays(-daysAgo);
            _objectives = goals.Select(g => new Objective
            {
                UserId = employee.Id,
                Title = g.Title,
                Description = g.Description,
                StartDate = _now.Date.AddDays(g.Start),
                EndDate = _now.Date.AddDays(g.End),
                CreatedAt = created,
                UpdatedAt = created,
            }).ToList();

            db.Objectives.AddRange(_objectives);
            db.SaveChanges(); // History needs the ids
            Log(HistoryAction.Created, employee, daysAgo);
        }

        // first submission, or sending rejected objectives again
        public Batch Submit(double daysAgo)
        {
            Require(_objectives.Count >= MinObjectives &&
                _objectives.All(o => o.Status is ObjectiveStatus.Draft or ObjectiveStatus.Rejected));
            return Decide(ObjectiveStatus.PendingApproval, HistoryAction.Submitted, _employee, daysAgo);
        }

        public Batch Approve(double daysAgo)
        {
            Require(_objectives.All(o => o.Status == ObjectiveStatus.PendingApproval));
            return Decide(ObjectiveStatus.Approved, HistoryAction.Approved, _manager, daysAgo);
        }

        public Batch Reject(double daysAgo, string reason)
        {
            Require(_objectives.All(o => o.Status == ObjectiveStatus.PendingApproval));
            return Decide(ObjectiveStatus.Rejected, HistoryAction.Rejected, _manager, daysAgo, reason);
        }

        // one rating (1 to 5) for each objective, in the same order
        public Batch SelfRate(double daysAgo, params int[] ratings)
        {
            Require(_objectives.All(o => o.Status == ObjectiveStatus.Approved) && Valid(ratings));
            return Evaluate(EvaluationStatus.NotRated, EvaluationStatus.PendingManagerReview,
                HistoryAction.SelfRated, _employee, daysAgo, i => $"Rated {ratings[i]}/5",
                (o, i) => o.SelfRating = ratings[i]);
        }

        // the manager accepts the employee's own ratings
        public Batch ApproveRatings(double daysAgo) =>
            Evaluate(EvaluationStatus.PendingManagerReview, EvaluationStatus.Resolved,
                HistoryAction.ManagerApproved, _manager, daysAgo, _ => null,
                (o, _) =>
                {
                    o.ManagerRating = o.SelfRating;
                    o.ManagerAccepted = true;
                    o.ManagerComment = null;
                });

        public Batch ReEvaluate(double daysAgo, string comment, params int[] ratings)
        {
            Require(Valid(ratings));
            return Evaluate(EvaluationStatus.PendingManagerReview, EvaluationStatus.AwaitingEmployeeResponse,
                HistoryAction.ManagerReEvaluated, _manager, daysAgo, _ => comment,
                (o, i) =>
                {
                    o.ManagerRating = ratings[i];
                    o.ManagerAccepted = false;
                    o.ManagerComment = comment;
                });
        }

        public Batch SignOff(double daysAgo) =>
            Evaluate(EvaluationStatus.AwaitingEmployeeResponse, EvaluationStatus.Resolved,
                HistoryAction.EmployeeSignedOff, _employee, daysAgo, _ => null, (_, _) => { });

        public Batch RequestReview(double daysAgo, string message) =>
            Evaluate(EvaluationStatus.AwaitingEmployeeResponse, EvaluationStatus.PendingManagerReview,
                HistoryAction.EmployeeRequestedReview, _employee, daysAgo, _ => message,
                (o, _) => o.EmployeeReviewMessage = message);

        private Batch Decide(ObjectiveStatus status, HistoryAction action, User actor, double daysAgo,
            string? reason = null)
        {
            foreach (var o in _objectives)
            {
                o.Status = status;
                o.RejectionReason = reason;
                if (actor == _manager) o.ReviewedByUserId = _manager.Id;
                o.UpdatedAt = _now.AddDays(-daysAgo);
            }
            return Log(action, actor, daysAgo, _ => reason);
        }

        private Batch Evaluate(EvaluationStatus from, EvaluationStatus to, HistoryAction action, User actor,
            double daysAgo, Func<int, string?> note, Action<Objective, int> change)
        {
            Require(_objectives.All(o => o.EvaluationStatus == from), action.ToString());
            for (var i = 0; i < _objectives.Count; i++)
            {
                change(_objectives[i], i);
                _objectives[i].EvaluationStatus = to;
            }
            return Log(action, actor, daysAgo, note);
        }

        private Batch Log(HistoryAction action, User actor, double daysAgo, Func<int, string?>? note = null)
        {
            _db.HistoryEntries.AddRange(_objectives.Select((o, i) => new HistoryEntry
            {
                UserId = _employee.Id,
                ObjectiveId = o.Id,
                ObjectiveTitle = o.Title,
                Action = action,
                ActorUserId = actor.Id,
                Note = note?.Invoke(i),
                CreatedAt = _now.AddDays(-daysAgo),
            }));
            _db.SaveChanges();
            return this;
        }

        private bool Valid(int[] ratings) =>
            ratings.Length == _objectives.Count && ratings.All(r => r is >= 1 and <= 5);

        private void Require(bool allowed,
            [System.Runtime.CompilerServices.CallerMemberName] string step = "")
        {
            if (!allowed)
                throw new InvalidOperationException($"Seed data for {_employee.Email}: '{step}' is not allowed here.");
        }
    }
    // One overtime request. Each step checks the status like OvertimeService, ManagerOvertimeService
    // and ProjectManagerOvertimeService do, and writes the same history entry. Steps take "days ago"
    // and must come after the overtime ended and after the previous step.
    private sealed class Overtime
    {
        public static readonly TimeZoneInfo Amman = TimeZoneInfo.FindSystemTimeZoneById("Asia/Amman");

        private readonly AppDbContext _db;
        private readonly User _employee;
        private readonly User _manager;
        private readonly User _pm;
        private readonly OvertimeRequest _request;
        private readonly DateTime _now = DateTime.UtcNow;
        private DateTime _last;

        public Overtime(AppDbContext db, User employee, User manager, User pm, Project? project, DateOnly today,
            int workDaysAgo, int startHour, int hours, string reason)
        {
            _db = db;
            _employee = employee;
            _manager = manager;
            _pm = pm;
            if (employee.ManagerCode != manager.EmployeeCode)
                throw new InvalidOperationException($"Demo overtime of {employee.Email} needs their own manager.");

            // entered in Jordan local time, without a time zone, like the real form
            var start = today.AddDays(-workDaysAgo).ToDateTime(new TimeOnly(startHour, 0));
            var end = start.AddHours(hours);
            _last = TimeZoneInfo.ConvertTimeToUtc(end, Amman);

            if (_last > _now)
                Fail("must end before now");
            if (project != null && (DateOnly.FromDateTime(start) < project.StartDate ||
                                    DateOnly.FromDateTime(end) > project.EndDate))
                Fail("must be inside the project period");
            if (project != null && !db.TaskAssignments.Local.Any(a =>
                    a.EmployeeId == employee.Id && a.Task.ProjectId == project.Id))
                Fail("needs a task in the project");
            if (db.OvertimeRequests.Local.Any(o => o.EmployeeId == employee.Id && o.Status != "Rejected" &&
                    o.StartDateTime < end && o.EndDateTime > start))
                Fail("overlaps another request");

            _request = new OvertimeRequest
            {
                EmployeeId = employee.Id,
                Project = project,
                OvertimeType = project == null ? "Normal" : "Project",
                StartDateTime = start,
                EndDateTime = end,
                TotalMinutes = hours * 60,
                Reason = reason,
                Status = "Submitted",
            };
        }

        private bool IsProject => _request.OvertimeType == "Project";

        public Overtime Submit(double daysAgo)
        {
            var at = At(daysAgo);
            _request.SubmittedAt = at;
            _db.OvertimeRequests.Add(_request);
            Log(OvertimeHistoryAction.Submitted, _employee, "Employee", "Submitted", null, null, at);
            return this;
        }

        // the manager approves; a Project request then goes to the Project Manager
        public Overtime Approve(string compensation, double daysAgo)
        {
            var returnedByPm = IsProject && _request.Status == "ReturnedByProjectManager";
            Expect(_request.Status == "Submitted" || returnedByPm, "approve");
            if (_request.CompensationType != null && _request.CompensationType != compensation)
                Fail("must keep the compensation type when reapproved");
            Review(returnedByPm ? OvertimeHistoryAction.Reapproved : OvertimeHistoryAction.Approved, _manager,
                "Manager", IsProject ? "ApprovedByManager" : "Approved", compensation, null, At(daysAgo));
            return this;
        }

        // the manager sends it back to the employee
        public Overtime Return(string reason, double daysAgo)
        {
            Expect(_request.Status == "Submitted" || (IsProject && _request.Status == "ReturnedByProjectManager"),
                "return");
            Review(OvertimeHistoryAction.Returned, _manager, "Manager", "ReturnedByManager",
                _request.CompensationType, reason, At(daysAgo));
            return this;
        }

        public Overtime Resubmit(double daysAgo)
        {
            Expect(_request.Status == "ReturnedByManager", "resubmit");
            var at = At(daysAgo);
            Log(OvertimeHistoryAction.Resubmitted, _employee, "Employee", "Submitted", _request.CompensationType,
                null, at);
            _request.SubmittedAt = at;
            _request.ReviewedBy = null;
            _request.ReviewedAt = null;
            _request.RejectionReason = null;
            return this;
        }

        public Overtime PmApprove(double daysAgo)
        {
            Expect(_request.Status == "ApprovedByManager", "approve as Project Manager");
            Review(OvertimeHistoryAction.Approved, _pm, "ProjectManager", "Approved", _request.CompensationType,
                null, At(daysAgo));
            return this;
        }

        public Overtime PmReturn(string reason, double daysAgo)
        {
            Expect(_request.Status == "ApprovedByManager", "return as Project Manager");
            Review(OvertimeHistoryAction.Returned, _pm, "ProjectManager", "ReturnedByProjectManager",
                _request.CompensationType, reason, At(daysAgo));
            return this;
        }

        private void Review(OvertimeHistoryAction action, User actor, string position, string status,
            string? compensation, string? reason, DateTime at)
        {
            Log(action, actor, position, status, compensation, reason, at);
            _request.CompensationType = compensation;
            _request.RejectionReason = reason;
            _request.ReviewedBy = actor.Id;
            _request.ReviewedAt = at;
        }

        // the history entry reads the old status, so it is written before the status changes
        private void Log(OvertimeHistoryAction action, User actor, string position, string status,
            string? compensation, string? reason, DateTime at)
        {
            _db.OvertimeHistoryEvents.Add(new OvertimeHistoryEvent(
                _request, action, actor.Id, position, status, compensation, reason, at));
            _request.Status = status;
        }

        private DateTime At(double daysAgo)
        {
            var at = _now.AddDays(-daysAgo);
            if (at <= _last) Fail("has a step before the overtime ended or before the previous step");
            return _last = at;
        }

        private void Expect(bool allowed, string step)
        {
            if (!allowed) Fail($"cannot {step} while {_request.Status}");
        }

        private void Fail(string problem) =>
            throw new InvalidOperationException($"Demo overtime of {_employee.Email} {problem}.");
    }
}
