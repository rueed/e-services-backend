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

        Obj(noor, "Build the reports module", "Deliver 5 reports with export to Excel.", ObjectiveStatus.Approved, -60, 20,
            selfEval: "Finished 4 of 5 reports, the last one is in testing.", comment: "Great progress, keep the same quality.");
        Obj(noor, "Reduce API response time", "Bring average response under 300ms.", ObjectiveStatus.Approved, -30, 45,
            selfEval: "Added caching, average is now 280ms.");
        Obj(noor, "Write unit tests", "Cover the services with 70% tests.", ObjectiveStatus.Approved, -20, 60);

        Obj(maya, "Migrate to .NET 10", "Upgrade the old services.", ObjectiveStatus.Approved, -40, 10,
            selfEval: "Migrated 3 services, one left.", comment: "Please finish the last one before the deadline.");
        Obj(maya, "Improve onboarding docs", "Rewrite the setup guide.", ObjectiveStatus.PendingApproval, -3, 30);

        Obj(omar, "Set up CI pipeline", "Automate build and tests.", ObjectiveStatus.PendingApproval, -2, 25);
        Obj(omar, "Learn Docker", "Containerize the API.", ObjectiveStatus.PendingApproval, -2, 40);

        Obj(lina, "Redesign the admin pages", "New layout for the admin area.", ObjectiveStatus.Rejected, -10, 15,
            reason: "Too broad, split it into smaller goals.");

        Obj(khaled, "Launch Q4 campaign", "Plan and launch on 3 channels.", ObjectiveStatus.Approved, -45, 5,
            selfEval: "Launched on 2 channels, third next week.");
        Obj(khaled, "Grow newsletter", "Reach 2,000 subscribers.", ObjectiveStatus.Draft, 0, 90);

        Obj(huda, "Brand guidelines v2", "Update logo and colors guide.", ObjectiveStatus.Approved, -25, 35,
            selfEval: "Draft is ready, waiting for review.", comment: "Nice work, share it with the team.");

        Obj(admin, "Improve hiring process", "Cut time-to-hire to 30 days.", ObjectiveStatus.Approved, -30, 40,
            selfEval: "Reduced it to 35 days so far.", comment: "Good, keep pushing.");
        Obj(admin, "Employee satisfaction survey", "Run the Q4 survey.", ObjectiveStatus.PendingApproval, -2, 30);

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

        db.SaveChanges();
    }
}