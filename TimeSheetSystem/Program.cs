
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using TimeSheetSystem.Models;
using TimeSheetSystem.Services;
using TimeSheetSystem.Middleware;

var builder = WebApplication.CreateBuilder(args);

// Database
builder.Services.AddDbContext<TimeSheetDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("TimesheetDb")));

// Our own services
builder.Services.AddScoped<TimeSheetService>();
builder.Services.AddScoped<IEmployeeDirectory, FakeEmployeeDirectory>();

// CORS - Allow React frontend to communicate with the API
builder.Services.AddCors(options =>
{
    options.AddPolicy("ReactApp", policy =>
    {
        policy.WithOrigins("http://localhost:5174")
              .AllowAnyHeader()
              .AllowAnyMethod();
    });
});

// JSON numbers must be real numbers
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
});

builder.Services.AddControllers();
builder.Services.AddOpenApi();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/openapi/v1.json", "Timesheet API v1");
    });
}
app.UseMiddleware<ExceptionMiddleware>();

app.UseHttpsRedirection();

app.UseCors("ReactApp");

app.UseAuthorization();

app.MapControllers();

app.Run();
