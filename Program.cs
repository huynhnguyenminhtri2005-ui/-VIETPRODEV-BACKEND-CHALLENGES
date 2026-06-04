using Quartz;
using TestAPIChallenges.Jobs;
using Microsoft.EntityFrameworkCore;
using TestAPIChallenges.Models; 
using Scalar.AspNetCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.Text;
using System.Text.Json;
using Microsoft.OpenApi.Models; // Dùng để cấu hình ổ khóa JWT cho Swagger

// 1. KHỞI TẠO BUILDER ĐẦU TIÊN
var builder = WebApplication.CreateBuilder(args);

// 2. THÊM CÁC SERVICES VÀO CONTAINER
builder.Services.AddControllers().AddJsonOptions(options =>
{
    // Bỏ qua vòng lặp dữ liệu vô tận khi convert JSON
    options.JsonSerializerOptions.ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles;
});
builder.Services.AddScoped<TestAPIChallenges.Services.EmailService>();

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policyBuilder =>
        policyBuilder.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader());
});

// ==============================================
// CẤU HÌNH SWAGGER VÀ SCALAR SONG SONG
// ==============================================
builder.Services.AddEndpointsApiExplorer();

// A. Cấu hình Swagger (Có nút nhập Token)
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "VietProDev API", Version = "v1" });
    
    // Tạo nút bấm Authorize để nhập Token trong Swagger
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme {
        In = ParameterLocation.Header, 
        Description = "Vui lòng nhập chữ 'Bearer ' kèm theo Token. Ví dụ: Bearer eyJhbG...",
        Name = "Authorization",
        Type = SecuritySchemeType.ApiKey 
    });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement {
        { 
            new OpenApiSecurityScheme { 
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } 
            },
            new string[] { } 
        }
    });
});

// B. Cấu hình OpenAPI gốc (Dành cho Scalar)
builder.Services.AddOpenApi(); 
// ==============================================

builder.Services.AddDbContext<CourseManagementContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

// 3. CẤU HÌNH XÁC THỰC BẰNG JWT (Middleware Challenge 5)
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(builder.Configuration["Jwt:Key"])), 
            ValidateIssuer = false,
            ValidateAudience = false,
            ClockSkew = TimeSpan.Zero 
        };

        options.Events = new JwtBearerEvents
        {
            OnChallenge = context =>
            {
                context.HandleResponse();
                context.Response.StatusCode = 401; 
                context.Response.ContentType = "application/json";
                
                Console.WriteLine($"[Log] Xác thực thất bại: Cố gắng truy cập API không có token hoặc token sai.");

                var result = JsonSerializer.Serialize(new { 
                    message = "Xác thực thất bại", 
                    violations = "Token không hợp lệ, không tồn tại hoặc đã hết hạn." 
                });
                return context.Response.WriteAsync(result);
            },
            OnForbidden = context =>
            {
                context.Response.StatusCode = 403; 
                context.Response.ContentType = "application/json";

                Console.WriteLine($"[Log] Xác thực thất bại: User không có quyền Role phù hợp.");

                var result = JsonSerializer.Serialize(new { 
                    message = "Từ chối truy cập", 
                    violations = "Bạn không có quyền (Role) để thực hiện hành động này." 
                });
                return context.Response.WriteAsync(result);
            }
        };
});

// ==============================================
// 4. CẤU HÌNH QUARTZ (CRON JOB - CHALLENGE 10)
// ==============================================
builder.Services.AddQuartz(q =>
{
    // Xác định Job Key
    var jobKey = new JobKey("DailyReminderJob");

    // Đăng ký Job
    q.AddJob<DailyReminderJob>(opts => opts.WithIdentity(jobKey));

    // Đăng ký Trigger (Lịch chạy)
    q.AddTrigger(opts => opts
        .ForJob(jobKey)
        .WithIdentity("DailyReminderJob-trigger")
        // Biểu thức Cron: Chạy vào đúng 7:00 AM mỗi ngày
        // Nếu muốn test chạy mỗi phút 1 lần, đổi thành: .WithCronSchedule("0 * * ? * *", x => x
        .WithCronSchedule("0 0 7 * * ?", x => x
            // Chỉnh múi giờ về giờ Việt Nam (UTC+7)
            .InTimeZone(TimeZoneInfo.FindSystemTimeZoneById("SE Asia Standard Time")))
    );
});

// Chạy dịch vụ Quartz ngầm cùng lúc khởi động ứng dụng
builder.Services.AddQuartzHostedService(q => q.WaitForJobsToComplete = true);

// ==============================================
// 5. BUILD APP VÀ CẤU HÌNH PIPELINE (Luồng chạy của Request)
// ==============================================
var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    // Kích hoạt Swagger UI
    app.UseSwagger();
    app.UseSwaggerUI();

    // Kích hoạt OpenAPI và Scalar UI
    app.MapOpenApi();
    app.MapScalarApiReference();
}

// Bật tính năng tự động tìm trang chủ (index.html, default.html)
app.UseDefaultFiles();
// Bật tính năng cho phép trình duyệt truy cập các file trong thư mục wwwroot
app.UseStaticFiles();

app.UseHttpsRedirection();
app.UseCors("AllowAll");

// QUAN TRỌNG: Kích hoạt Middleware xác thực và phân quyền
app.UseAuthentication(); 
app.UseAuthorization();  

var summaries = new[]
{
    "Freezing", "Bracing", "Chilly", "Cool", "Mild", "Warm", "Balmy", "Hot", "Sweltering", "Scorching"
};

app.MapGet("/weatherforecast", () =>
{
    var forecast =  Enumerable.Range(1, 5).Select(index =>
        new WeatherForecast
        (
            DateOnly.FromDateTime(DateTime.Now.AddDays(index)),
            Random.Shared.Next(-20, 55),
            summaries[Random.Shared.Next(summaries.Length)]
        ))
        .ToArray();
    return forecast;
})
.WithName("GetWeatherForecast");

// ==============================================================
// API TEST: ÉP CRON JOB CHẠY NGAY LẬP TỨC TRÊN SWAGGER
// ==============================================================
app.MapPost("/api/test-trigger-job", async (ISchedulerFactory schedulerFactory) =>
{
    var scheduler = await schedulerFactory.GetScheduler();
    
    // Ép Job chạy ngay lập tức
    await scheduler.TriggerJob(new JobKey("DailyReminderJob"));
    
    return Results.Ok(new { 
        status = "success", 
        message = "Đã ra lệnh cho Cron Job chạy ngay lập tức! Vui lòng kiểm tra Terminal (Console) và Email." 
    });
})
.WithName("TestTriggerJob")
.WithOpenApi(); 
// ==============================================================

app.MapControllers();
app.Run();

record WeatherForecast(DateOnly Date, int TemperatureC, string? Summary)
{
    public int TemperatureF => 32 + (int)(TemperatureC / 0.5556);
}