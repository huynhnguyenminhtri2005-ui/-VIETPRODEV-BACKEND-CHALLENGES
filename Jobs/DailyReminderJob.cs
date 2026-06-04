using Quartz;
using Microsoft.EntityFrameworkCore;
using TestAPIChallenges.Models;
using TestAPIChallenges.Services;

namespace TestAPIChallenges.Jobs
{
    public class DailyReminderJob : IJob
    {
        private readonly IServiceProvider _serviceProvider;
        private readonly ILogger<DailyReminderJob> _logger;

        public DailyReminderJob(IServiceProvider serviceProvider, ILogger<DailyReminderJob> logger)
        {
            _serviceProvider = serviceProvider;
            _logger = logger;
        }

        public async Task Execute(IJobExecutionContext context)
        {
            _logger.LogInformation("[CronJob] Bắt đầu chạy tác vụ gửi email nhắc nhở lúc: {time}", DateTime.Now);

            // Tạo một Scope mới để gọi DbContext và EmailService
            using var scope = _serviceProvider.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<CourseManagementContext>();
            var emailService = scope.ServiceProvider.GetRequiredService<EmailService>();

            try
            {
                // Lấy danh sách những học viên đang Active trong các lớp học
                var activeEnrollments = await dbContext.Enrollments
                    .Include(e => e.User)
                    .Include(e => e.Class)
                        .ThenInclude(c => c.Course)
                    .Where(e => e.Status == "Active" && e.User != null && e.User.IsActive == true)
                    .ToListAsync();

                int successCount = 0;

                foreach (var enrollment in activeEnrollments)
                {
                    if (enrollment.User != null && enrollment.Class != null && enrollment.Class.Course != null)
                    {
                        await emailService.SendReminderEmailAsync(
                            enrollment.User.Email,
                            enrollment.User.FullName,
                            enrollment.Class.ClassCode,
                            enrollment.Class.Course.CourseName
                        );
                        successCount++;
                    }
                }

                _logger.LogInformation("[CronJob] Hoàn tất. Đã gửi thành công {count} email.", successCount);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[CronJob] Xảy ra lỗi trong quá trình quét dữ liệu và gửi email.");
            }
        }
    }
}