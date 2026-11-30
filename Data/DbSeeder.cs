using Microsoft.AspNetCore.Identity;
using PerformanceApi.Models;

namespace PerformanceApi.Data;

// DEV ONLY: fills an empty database with demo data
public static class DbSeeder
{
    public static void Seed(AppDbContext db)
    {
        if (db.Users.Any()) return; // already has data

        // ---- departments ----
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

        // ---- people ----
        var hasher = new PasswordHasher<User>();
        // all demo accounts use the password:  Demo@123
        User NewUser(string name, string email, Role role, int deptId, int? managerId = null)
        {
            var u = new User
            {
                FullName = name,
                Email = email,
                Role = role,
                DepartmentId = deptId,
                ManagerId = managerId,
                IsActive = true,
            };
            u.PasswordHash = hasher.HashPassword(u, "Demo@123");
            db.Users.Add(u);
            db.SaveChanges(); // so u.Id is filled
            return u;
        }

        // a manager is just an employee who has people under him
        var ceo = NewUser("Rami CEO", "ceo@demo.com", Role.Employee, mgmtDept);
        var admin = NewUser("Hala HR", "admin@demo.com", Role.Admin, hrDept, ceo.Id);
        var m1 = NewUser("Manager Demo", "manager@demo.com", Role.Employee, engDept, ceo.Id);
        var m2 = NewUser("Sara Manager", "sara@demo.com", Role.Employee, mktDept, ceo.Id);

        var noor = NewUser("Noor Ahmad", "noor@demo.com", Role.Employee, engDept, m1.Id);
        var maya = NewUser("Maya Saleh", "maya@demo.com", Role.Employee, engDept, m1.Id);
        var omar = NewUser("Omar Khalil", "omar@demo.com", Role.Employee, engDept, m1.Id);
        var lina = NewUser("Lina Haddad", "lina@demo.com", Role.Employee, engDept, m1.Id);
        var khaled = NewUser("Khaled Nasser", "khaled@demo.com", Role.Employee, mktDept, m2.Id);
        var huda = NewUser("Huda Yousef", "huda@demo.com", Role.Employee, mktDept, m2.Id);
        var yazan = NewUser("Yazan Obeidat", "yazan@demo.com", Role.Employee, mktDept, m2.Id);

        var today = DateTime.Today;

        // ---- objectives ----
        void Obj(User u, string title, string desc, ObjectiveStatus status, int startDays, int endDays,
                 string? reason = null, string? selfEval = null, string? comment = null)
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
                SelfEvaluation = selfEval,
                SelfEvaluatedAt = selfEval == null ? null : today.AddDays(-2),
                ManagerComment = comment,
                ManagerCommentedAt = comment == null ? null : today.AddDays(-1),
            });
        }

        // Noor: all approved, evaluated and commented
        Obj(noor, "Build the reports module", "Deliver 5 reports with export to Excel.", ObjectiveStatus.Approved, -60, 20,
            selfEval: "Finished 4 of 5 reports, the last one is in testing.", comment: "Great progress, keep the same quality.");
        Obj(noor, "Reduce API response time", "Bring average response under 300ms.", ObjectiveStatus.Approved, -30, 45,
            selfEval: "Added caching, average is now 280ms.");
        Obj(noor, "Write unit tests", "Cover the services with 70% tests.", ObjectiveStatus.Approved, -20, 60);

        // Maya: mix
        Obj(maya, "Migrate to .NET 10", "Upgrade the old services.", ObjectiveStatus.Approved, -40, 10,
            selfEval: "Migrated 3 services, one left.", comment: "Please finish the last one before the deadline.");
        Obj(maya, "Improve onboarding docs", "Rewrite the setup guide.", ObjectiveStatus.PendingApproval, -3, 30);

        // Omar: pending
        Obj(omar, "Set up CI pipeline", "Automate build and tests.", ObjectiveStatus.PendingApproval, -2, 25);
        Obj(omar, "Learn Docker", "Containerize the API.", ObjectiveStatus.PendingApproval, -2, 40);

        // Lina: rejected
        Obj(lina, "Redesign the admin pages", "New layout for the admin area.", ObjectiveStatus.Rejected, -10, 15,
            reason: "Too broad, split it into smaller goals.");

        // Khaled: approved + draft
        Obj(khaled, "Launch Q4 campaign", "Plan and launch on 3 channels.", ObjectiveStatus.Approved, -45, 5,
            selfEval: "Launched on 2 channels, third next week.");
        Obj(khaled, "Grow newsletter", "Reach 2,000 subscribers.", ObjectiveStatus.Draft, 0, 90);

        // Huda: approved
        Obj(huda, "Brand guidelines v2", "Update logo and colors guide.", ObjectiveStatus.Approved, -25, 35,
            selfEval: "Draft is ready, waiting for review.", comment: "Nice work, share it with the team.");

        // Yazan: nothing submitted (shows under "Not submitted yet")

        // Admin (HR): his own objectives, approved by the CEO
        Obj(admin, "Improve hiring process", "Cut time-to-hire to 30 days.", ObjectiveStatus.Approved, -30, 40,
            selfEval: "Reduced it to 35 days so far.", comment: "Good, keep pushing.");
        Obj(admin, "Employee satisfaction survey", "Run the Q4 survey.", ObjectiveStatus.PendingApproval, -2, 30);

        db.SaveChanges();

        // ---- period evaluations written by managers ----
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

        db.SaveChanges();
    }
}