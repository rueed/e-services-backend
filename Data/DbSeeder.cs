using Microsoft.AspNetCore.Identity;
using PerformanceApi.Models;

namespace PerformanceApi.Data;

public static class DbSeeder
{
    public static void Seed(AppDbContext db)
    {
        if (db.Users.Any()) return;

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

        var hasher = new PasswordHasher<User>();

        User NewUser(string employeeCode, string name, string position, string email, int deptId, User? manager = null)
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
            u.PasswordHash = hasher.HashPassword(u, "Demo@123");
            db.Users.Add(u);
            db.SaveChanges();
            return u;
        }

        void MakeAdmin(User u)
        {
            db.UsersRoles.Add(new UsersRole { EmployeeCode = u.EmployeeCode, RoleId = 1 });
            db.SaveChanges();
        }

        var ceo = NewUser("EMP001", "Rami CEO", "Chief Executive Officer", "ceo@demo.com", mgmtDept);
        var admin = NewUser("EMP002", "Hala HR", "HR Administrator", "admin@demo.com", hrDept, ceo);
        MakeAdmin(admin);
        var m1 = NewUser("EMP003", "Manager Demo", "Engineering Manager", "manager@demo.com", engDept, ceo);
        var m2 = NewUser("EMP004", "Sara Manager", "Marketing Manager", "sara@demo.com", mktDept, ceo);

        var noor = NewUser("EMP005", "Noor Ahmad", "Software Engineer", "noor@demo.com", engDept, m1);
        var maya = NewUser("EMP006", "Maya Saleh", "Software Engineer", "maya@demo.com", engDept, m1);
        var omar = NewUser("EMP007", "Omar Khalil", "Software Engineer", "omar@demo.com", engDept, m1);
        var lina = NewUser("EMP008", "Lina Haddad", "UI/UX Designer", "lina@demo.com", engDept, m1);
        var khaled = NewUser("EMP009", "Khaled Nasser", "Marketing Specialist", "khaled@demo.com", mktDept, m2);
        var huda = NewUser("EMP010", "Huda Yousef", "Brand Designer", "huda@demo.com", mktDept, m2);
        var yazan = NewUser("EMP011", "Yazan Obeidat", "Marketing Specialist", "yazan@demo.com", mktDept, m2);

        var today = DateTime.Today;

        // Works out the right EvaluationStatus for a seeded objective from its rating
        // fields, so the seed data lines up with the real state machine in
        // EvaluationsController instead of defaulting to NotRated for everything.
        EvaluationStatus DeriveEvaluationStatus(int? selfRating, int? managerRating, bool? managerAccepted)
        {
            if (selfRating == null) return EvaluationStatus.NotRated;
            if (managerRating == null) return EvaluationStatus.PendingManagerReview;
            if (managerAccepted == true) return EvaluationStatus.Resolved;
            // re-evaluated (managerAccepted == false): waiting on the employee by default,
            // unless the caller explicitly says it was carried further (resolved = signed off).
            return EvaluationStatus.AwaitingEmployeeResponse;
        }

        // selfRating/managerRating/managerAccepted let us seed an objective already at a
        // given point in the rating workflow (used below to make each employee's whole
        // batch of objectives sit at ONE consistent stage, matching the single combined
        // status badge on the Evaluations pages). evaluationStatus overrides the derived
        // default — used below to show a re-evaluation the employee already signed off on.
        //
        // Every employee below has EITHER 0 objectives at a given status, OR at least 3 —
        // objectives only move past Draft together, as one submitted/approved/rejected batch
        // (see ObjectivesController.SubmitDrafts, MinObjectives = 3), so 1 or 2 at a
        // non-Draft status would never happen for real.
        void Obj(User u, string title, string desc, ObjectiveStatus status, int startDays, int endDays,
               string? reason = null, int? selfRating = null, int? managerRating = null, bool? managerAccepted = null,
               string? managerComment = null, string? employeeReviewMessage = null,
               EvaluationStatus? evaluationStatus = null)
        {
            db.Objectives.Add(new Objective
            {
                UserId = u.Id,
                Title = title,
                Description = desc,
                Status = status,
                StartDate = today.AddDays(startDays),
                EndDate = today.AddDays(endDays),
                RejectionReason = reason,
                SelfRating = selfRating,
                ManagerRating = managerRating,
                ManagerAccepted = managerAccepted,
                ManagerComment = managerComment,
                EmployeeReviewMessage = employeeReviewMessage,
                EvaluationStatus = evaluationStatus ?? DeriveEvaluationStatus(selfRating, managerRating, managerAccepted),
            });
        }

        // Noor: whole batch already reviewed and approved as-is ("Approved" badge).
        Obj(noor, "Build the reports module", "Deliver 5 reports with export to Excel.", ObjectiveStatus.Approved, -60, 20,
            selfRating: 5, managerRating: 5, managerAccepted: true);
        Obj(noor, "Reduce API response time", "Bring average response under 300ms.", ObjectiveStatus.Approved, -30, 45,
            selfRating: 4, managerRating: 4, managerAccepted: true);
        Obj(noor, "Write unit tests", "Cover the services with 70% tests.", ObjectiveStatus.Approved, -20, 60,
            selfRating: 4, managerRating: 4, managerAccepted: true);

        // Maya: rated herself on all 3, manager hasn't reviewed yet ("Pending review" badge).
        Obj(maya, "Migrate to .NET 10", "Upgrade the old services.", ObjectiveStatus.Approved, -40, 10,
            selfRating: 4);
        Obj(maya, "Improve onboarding docs", "Rewrite the setup guide.", ObjectiveStatus.Approved, -35, 15,
            selfRating: 4);
        Obj(maya, "Set up logging dashboard", "Centralize service logs.", ObjectiveStatus.Approved, -30, 20,
            selfRating: 3);

        // Omar: a full batch submitted together, still waiting on the manager's objective approval
        // (a different stage than evaluation — nothing to rate yet).
        Obj(omar, "Set up CI pipeline", "Automate build and tests.", ObjectiveStatus.PendingApproval, -2, 25);
        Obj(omar, "Learn Docker", "Containerize the API.", ObjectiveStatus.PendingApproval, -2, 40);
        Obj(omar, "Improve test coverage", "Raise coverage above 80%.", ObjectiveStatus.PendingApproval, -2, 35);

        // Lina: a full batch rejected together (rejection applies to the whole pending batch at once).
        Obj(lina, "Redesign the admin pages", "New layout for the admin area.", ObjectiveStatus.Rejected, -10, 15,
            reason: "Too broad, split it into smaller goals.");
        Obj(lina, "Create a design system", "Shared components and tokens.", ObjectiveStatus.Rejected, -10, 15,
            reason: "Too broad, split it into smaller goals.");
        Obj(lina, "Audit accessibility", "Check color contrast and keyboard nav.", ObjectiveStatus.Rejected, -10, 15,
            reason: "Too broad, split it into smaller goals.");

        // Khaled: whole batch re-evaluated together with ONE shared comment (matching
        // what a single Re-evaluate action in the UI actually produces), now waiting on
        // him to sign off or ask for review ("Awaiting sign-off" badge).
        Obj(khaled, "Launch Q4 campaign", "Plan and launch on 3 channels.", ObjectiveStatus.Approved, -45, 5,
            selfRating: 3, managerRating: 4, managerAccepted: false,
            managerComment: "Solid quarter overall, but a few targets slipped on timing and budget.");
        Obj(khaled, "Grow newsletter", "Reach 2,000 subscribers.", ObjectiveStatus.Approved, -40, 20,
            selfRating: 4, managerRating: 3, managerAccepted: false,
            managerComment: "Solid quarter overall, but a few targets slipped on timing and budget.");
        Obj(khaled, "Run social media ads", "Launch paid campaigns on 2 platforms.", ObjectiveStatus.Approved, -35, 25,
            selfRating: 5, managerRating: 4, managerAccepted: false,
            managerComment: "Solid quarter overall, but a few targets slipped on timing and budget.");

        // Huda: approved, nothing rated yet ("Needs rating" badge).
        Obj(huda, "Brand guidelines v2", "Update logo and colors guide.", ObjectiveStatus.Approved, -25, 35);
        Obj(huda, "Redesign packaging", "New packaging for the product line.", ObjectiveStatus.Approved, -20, 40);
        Obj(huda, "Social media style guide", "Define templates per platform.", ObjectiveStatus.Approved, -15, 45);

        // Yazan: went through the full loop already — manager re-evaluated the whole batch
        // with ONE shared comment, Yazan signed off. Consistent outcome and comment across
        // the batch, matching a single Re-evaluate action.
        Obj(yazan, "Competitor analysis report", "Survey the top 5 competitors.", ObjectiveStatus.Approved, -50, 10,
            selfRating: 4, managerRating: 3, managerAccepted: false,
            managerComment: "Good work overall, but a couple of targets came in short or over budget.",
            evaluationStatus: EvaluationStatus.Resolved);
        Obj(yazan, "Improve ad targeting", "Tighten audience segments.", ObjectiveStatus.Approved, -45, 15,
            selfRating: 5, managerRating: 4, managerAccepted: false,
            managerComment: "Good work overall, but a couple of targets came in short or over budget.",
            evaluationStatus: EvaluationStatus.Resolved);
        Obj(yazan, "Launch referral program", "Design and pilot a referral incentive.", ObjectiveStatus.Approved, -40, 20,
            selfRating: 4, managerRating: 3, managerAccepted: false,
            managerComment: "Good work overall, but a couple of targets came in short or over budget.",
            evaluationStatus: EvaluationStatus.Resolved);

        // Admin: approved batch, nobody's rated yet ("Needs rating" badge) — previously this
        // was 2 rated + 1 unrated in the same batch, an inconsistent state that can't happen
        // for real (objectives only ever move together); fixed here at the source.
        Obj(admin, "Improve hiring process", "Cut time-to-hire to 30 days.", ObjectiveStatus.Approved, -30, 40);
        Obj(admin, "Employee satisfaction survey", "Run the Q4 survey.", ObjectiveStatus.Approved, -25, 35);
        Obj(admin, "Update onboarding checklist", "Refresh the new-hire checklist.", ObjectiveStatus.Approved, -20, 30);

        // Manager Demo: reviewed and approved by the CEO ("Approved" badge) — managers get
        // evaluated too, not just their own team.
        Obj(m1, "Grow engineering headcount", "Hire 3 engineers this quarter.", ObjectiveStatus.Approved, -55, 10,
            selfRating: 5, managerRating: 5, managerAccepted: true);
        Obj(m1, "Cut deployment time", "Get deploys under 10 minutes.", ObjectiveStatus.Approved, -50, 15,
            selfRating: 4, managerRating: 4, managerAccepted: true);
        Obj(m1, "Run quarterly 1:1s", "Meet every report at least monthly.", ObjectiveStatus.Approved, -45, 20,
            selfRating: 4, managerRating: 5, managerAccepted: true);

        // Sara Manager: rated herself, waiting on the CEO's review ("Pending review" badge).
        Obj(m2, "Expand regional campaigns", "Launch in 2 new regions.", ObjectiveStatus.Approved, -40, 10,
            selfRating: 4);
        Obj(m2, "Rebuild brand tracking", "Stand up a brand-health dashboard.", ObjectiveStatus.Approved, -35, 15,
            selfRating: 3);
        Obj(m2, "Mentor the marketing team", "Pair each specialist with a growth goal.", ObjectiveStatus.Approved, -30, 20,
            selfRating: 4);

        db.SaveChanges();

        void Eval(User manager, User employee, string period, decimal score, string comment)
        {
            db.Evaluations.Add(new Evaluation
            {
                UserId = employee.Id,
                ManagerId = manager.Id,
                Period = period,
                Score = score,
                Comment = comment,
                CreatedAt = today.AddDays(-5),
            });
        }

        Eval(m1, noor, "2026 Q2", 88, "Strong delivery and good communication.");
        Eval(m1, noor, "2026 Q3", 92, "Excellent quarter.");
        Eval(m1, maya, "2026 Q3", 81, "Solid, needs to plan time better.");
        Eval(m1, omar, "2026 Q3", 74, "Good start, needs more initiative.");
        Eval(m2, khaled, "2026 Q3", 85, "Creative and reliable.");
        Eval(m2, huda, "2026 Q3", 90, "Great ownership of the brand work.");
        Eval(ceo, admin, "2026 Q3", 87, "Good work on the hiring process.");
        Eval(ceo, m1, "2026 Q3", 90, "Excellent team leadership.");
        Eval(ceo, m2, "2026 Q3", 83, "Good growth in a tough quarter.");

        db.SaveChanges();
    }
}