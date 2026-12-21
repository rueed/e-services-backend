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

ApiHost.Build(WebApplication.CreateBuilder(args)).Run();

public static class ApiHost
{
    public static WebApplication Build(WebApplicationBuilder builder, Action<IServiceCollection>? configure = null)
    {

        // Controllers. Enums are sent/received as text ("Draft"), not numbers.
        builder.Services.AddControllers(options => options.OutputFormatters.RemoveType<Microsoft.AspNetCore.Mvc.Formatters.StringOutputFormatter>())
            .AddJsonOptions(options =>
                options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

        var trustedOrigins = builder.Configuration.GetSection("Cors:TrustedOrigins").Get<string[]>()
            ?? (builder.Environment.IsDevelopment()
                ? ["https://localhost:5173", "https://localhost:5174"]
                : Array.Empty<string>());
        foreach (var origin in trustedOrigins)
        {
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
                origin != uri.GetLeftPart(UriPartial.Authority) || uri.UserInfo.Length != 0 || origin.Contains('*'))
                throw new InvalidOperationException("Cors:TrustedOrigins requires exact HTTPS origins without trailing slashes.");
        }
        builder.Services.AddCors(options => options.AddPolicy("Frontend", policy =>
            policy.WithOrigins(trustedOrigins).AllowCredentials().WithExposedHeaders("X-Session-Id")
                .WithHeaders("Content-Type", "X-CSRF", "X-Session-Id", ResponseEncryptionMiddleware.KeyHeader)
                .WithMethods("GET", "HEAD", "POST", "PUT", "PATCH", "DELETE")));

        // One database for the whole project. The connection string lives in
        // appsettings.Development.json (never committed).
        builder.Services.AddDbContextFactory<AppDbContext>(options =>
            options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));
        builder.Services.AddScoped<TokenService>();
        builder.Services.AddScoped<BrowserSessionGroupService>();
        builder.Services.AddScoped<ActivityLogService>();
        builder.Services.AddScoped<AuditLogService>();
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
        // Timesheet services
        builder.Services.AddScoped<TimeSheetService>();



        builder.Services.AddScoped<IEmployeeDirectory, EmployeeDirectory>();

        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.MapInboundClaims = false;
                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        // A per-tab selector chooses one HttpOnly session cookie. The selector
                        // is not a credential, and no other cookie or Authorization header is a fallback.
                        var selector = context.Request.Headers["X-Session-Id"].ToString();
                        if (!Guid.TryParse(selector, out var sessionId) || sessionId == Guid.Empty)
                        {
                            context.NoResult();
                            return Task.CompletedTask;
                        }

                        context.Token = context.Request.Cookies[AuthCookie.SessionName(sessionId)];
                        if (string.IsNullOrWhiteSpace(context.Token)) context.NoResult();
                        return Task.CompletedTask;
                    },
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
        });
        builder.Services.AddOpenApi();
        builder.Services.AddSwaggerGen();

        configure?.Invoke(builder.Services);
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


        if (!app.Environment.IsDevelopment()) app.UseHsts();
        app.Use(async (context, next) =>
        {
            if (!context.Request.IsHttps)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }
            await next();
        });

        app.UseCors("Frontend");

        app.UseMiddleware<ResponseEncryptionMiddleware>();
        app.UseMiddleware<ExceptionMiddleware>();
        app.UseAuthentication();
        app.UseAuthorization();

        // Browsers cannot send this non-simple header cross-origin without a CORS preflight.
        app.Use(async (context, next) =>
        {
            var request = context.Request;
            if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method) &&
                !HttpMethods.IsOptions(request.Method))
            {
                var origin = request.Headers.Origin;
                if (request.Headers["X-CSRF"] != "1" ||
                    (origin.Count > 0 && origin != $"https://{request.Host}" &&
                     !trustedOrigins.Contains(origin.ToString(), StringComparer.OrdinalIgnoreCase)))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }
            }
            await next();
        });

        app.MapControllers();

        return app;
    }
}
