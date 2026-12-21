using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using PerformanceApi.Authorization;
using PerformanceApi.Data;
using PerformanceApi.Services;
using System.Text;
using System.Text.Json.Serialization;
using TimeSheetSystem.Services;
using TimeSheetSystem.Middleware;

var builder = WebApplication.CreateBuilder(args);

// Controllers. Enums are sent/received as text ("Draft"), not numbers.
builder.Services.AddControllers()
    .AddJsonOptions(options =>
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// CORS: lets the React app (port 5173) call this API.
builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
       policy.WithOrigins(
    "http://localhost:5173",
    "http://localhost:5174") // هون بنسمحل للفرونت الموجود ع localhast:5173 انه يوصل للباك اند
              .AllowAnyHeader()
              .AllowAnyMethod());
});

// One database for the whole project. The connection string lives in
// appsettings.Development.json (never committed).
builder.Services.AddDbContextFactory<AppDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));
builder.Services.AddScoped<TokenService>();
builder.Services.AddScoped<ActivityLogService>();
builder.Services.AddHostedService<SessionExpiryWorker>();
builder.Services.AddScoped<AccountRoles>();
builder.Services.AddSingleton<EmailService>();


builder.Services.AddSingleton<OtpEmailQueue>();
builder.Services.AddHostedService(services => services.GetRequiredService<OtpEmailQueue>());
builder.Services.AddScoped<OtpService>();
builder.Services.AddHttpClient<RecaptchaService>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(10);
});
// Timesheet and Overtime services
builder.Services.AddScoped<TimeSheetService>();
builder.Services.AddScoped<OvertimeService>();
builder.Services.AddScoped<ManagerOvertimeService>();
builder.Services.AddScoped<ProjectManagerOvertimeService>();

builder.Services.AddScoped<IEmployeeDirectory, EmployeeDirectory>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = context => context.HttpContext.RequestServices
                .GetRequiredService<AccountRoles>().ValidateSessionAsync(context)
        };
        options.TokenValidationParameters = new TokenValidationParameters
        {


            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidAudience = builder.Configuration["Jwt:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(builder.Configuration["Jwt:Key"]!)),  // بحول من string ل byte array
            RoleClaimType = "role",
            NameClaimType = "userId"
        };
    });

builder.Services.AddScoped<IAuthorizationHandler, PerformanceApi.Authorization.ManagerHandler>();
builder.Services.AddScoped<IAuthorizationHandler, ServiceSubmissionHandler>();
builder.Services.AddScoped<IAuthorizationHandler, ServiceEnabledHandler>();
builder.Services.AddScoped<IAuthorizationHandler, PerformanceApi.Authorization.ProjectManagerHandler>();
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(ServiceEnabledRequirement.PerformancePolicy, policy =>
        policy.RequireAuthenticatedUser().AddRequirements(new ServiceEnabledRequirement("Performance")));
    options.AddPolicy(ServiceEnabledRequirement.TimesheetPolicy, policy =>
        policy.RequireAuthenticatedUser().AddRequirements(new ServiceEnabledRequirement("Timesheet")));
    options.AddPolicy("Manager", policy =>
        policy.RequireAuthenticatedUser()
              .AddRequirements(new PerformanceApi.Authorization.ManagerRequirement()));
    options.AddPolicy(ServiceSubmissionRequirement.PerformancePolicy, policy =>
        policy.RequireAuthenticatedUser().AddRequirements(new ServiceSubmissionRequirement("Performance")));
    options.AddPolicy(ServiceSubmissionRequirement.TimesheetPolicy, policy =>
        policy.RequireAuthenticatedUser().AddRequirements(new ServiceSubmissionRequirement("Timesheet")));

    options.AddPolicy("ProjectManager", policy =>
        policy.RequireAuthenticatedUser()
              .AddRequirements(new PerformanceApi.Authorization.ProjectManagerRequirement()));
});
builder.Services.AddOpenApi();
builder.Services.AddSwaggerGen();

var app = builder.Build();   // هون بنبني الابلكيشن من البيلدر

if (app.Environment.IsDevelopment() && !builder.Configuration.GetValue<bool>("Development:SkipDatabaseSeeding"))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    DbSeeder.Seed(db);
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwagger();
    app.UseSwaggerUI();
}
// Request pipeline
app.UseMiddleware<ExceptionMiddleware>();

app.UseHttpsRedirection();

app.UseCors("Frontend");

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();
