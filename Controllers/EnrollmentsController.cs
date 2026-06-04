using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;
using TestAPIChallenges.Models;
using TestAPIChallenges.Responses;
using TestAPIChallenges.DTOs;

namespace TestAPIChallenges.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize] // Bắt buộc phải đăng nhập mới được gọi các API trong này
    public class EnrollmentsController : ControllerBase
    {
        private readonly CourseManagementContext _context;
        private readonly ILogger<EnrollmentsController> _logger;

        public EnrollmentsController(CourseManagementContext context, ILogger<EnrollmentsController> logger)
        {
            _context = context;
            _logger = logger;
        }

        // ==========================================
        // 1. API: ĐĂNG KÝ VÀO LỚP HỌC (Chỉ Student)
        // ==========================================
        [HttpPost("enroll")]
        [Authorize(Roles = "student")] // Quy tắc: Chỉ Student mới được Enroll
        public async Task<IActionResult> Enroll([FromBody] EnrollDto dto)
        {
            if (!ModelState.IsValid) return BadRequest(ApiResponse<object>.Error("Dữ liệu không hợp lệ"));

            try
            {
                // Lấy UserId từ Token (Không cần Frontend gửi lên để tránh fake ID)
                var userIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                if (!int.TryParse(userIdStr, out int userId))
                    return Unauthorized(ApiResponse<object>.Error("Token không hợp lệ"));

                // Kiểm tra lớp học có tồn tại không
                var classItem = await _context.Classes.FindAsync(dto.ClassId);
                if (classItem == null)
                    return BadRequest(ApiResponse<object>.Error("Đăng ký thất bại", new List<string> { "Lớp học này không tồn tại." }));

                // Kiểm tra học viên đã đăng ký lớp này chưa
                var isEnrolled = await _context.Enrollments.AnyAsync(e => e.UserId == userId && e.ClassId == dto.ClassId);
                if (isEnrolled)
                    return BadRequest(ApiResponse<object>.Error("Đăng ký thất bại", new List<string> { "Bạn đã ghi danh vào lớp học này rồi." }));

                // Thêm vào DB
                var enrollment = new Enrollment
                {
                    UserId = userId,
                    ClassId = dto.ClassId,
                    Status = "Active"
                };

                _context.Enrollments.Add(enrollment);
                await _context.SaveChangesAsync();

                // Ghi Log
                _logger.LogInformation($"[Enrollment] Học viên ID {userId} đã ghi danh vào lớp ID {dto.ClassId}");

                return Ok(ApiResponse<object>.Success(null, "Đăng ký lớp học thành công!"));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Lỗi Try-Catch khi Enroll");
                return StatusCode(500, ApiResponse<object>.Error("Lỗi hệ thống khi xử lý đăng ký"));
            }
        }

        // ==========================================
        // 2. API: HỦY ĐĂNG KÝ LỚP HỌC (Chỉ Student)
        // ==========================================
        [HttpDelete("unenroll/{classId}")]
        [Authorize(Roles = "student")]
        public async Task<IActionResult> Unenroll(int classId)
        {
            try
            {
                var userIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                int userId = int.Parse(userIdStr);

                // Tìm bản ghi Enrollment
                var enrollment = await _context.Enrollments
                    .FirstOrDefaultAsync(e => e.UserId == userId && e.ClassId == classId);

                if (enrollment == null)
                    return NotFound(ApiResponse<object>.Error("Bạn chưa ghi danh vào lớp học này nên không thể hủy."));

                // Tiến hành xóa
                _context.Enrollments.Remove(enrollment);
                await _context.SaveChangesAsync();

                // Ghi Log
                _logger.LogInformation($"[Unenroll] Học viên ID {userId} đã hủy đăng ký lớp ID {classId}");

                return Ok(ApiResponse<object>.Success(null, "Hủy đăng ký lớp học thành công!"));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Lỗi Try-Catch khi Unenroll");
                return StatusCode(500, ApiResponse<object>.Error("Lỗi hệ thống khi hủy đăng ký"));
            }
        }

        // ==========================================
        // 3. API: XEM DANH SÁCH HỌC VIÊN TRONG LỚP (Chỉ Admin, Instructor)
        // ==========================================
        [HttpGet("class/{classId}/students")]
        [Authorize(Roles = "admin,instructor")]
        public async Task<IActionResult> GetStudentsInClass(int classId)
        {
            // Kiểm tra lớp có tồn tại không
            var classExists = await _context.Classes.AnyAsync(c => c.ClassId == classId);
            if (!classExists)
                return NotFound(ApiResponse<object>.Error("Lớp học không tồn tại."));

            var students = await _context.Enrollments
                .Where(e => e.ClassId == classId)
                .Include(e => e.User) // Join bảng Users để lấy FullName, Email
                .Select(e => new {
                    e.EnrollmentId,
                    e.UserId,
                    FullName = e.User.FullName,
                    Email = e.User.Email,
                    EnrollDate = e.EnrollDate,
                    Status = e.Status
                })
                .ToListAsync();

            return Ok(ApiResponse<object>.Success(students, "Lấy danh sách học viên thành công"));
        }

        // ==========================================
        // 4. API: LỊCH SỬ ĐĂNG KÝ CỦA TÔI (Chỉ Student)
        // ==========================================
        [HttpGet("my-enrollments")]
        [Authorize(Roles = "student")]
        public async Task<IActionResult> GetMyEnrollments()
        {
            try
            {
                // Tự động lấy ID của người đang đăng nhập từ Token
                var userIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                if (!int.TryParse(userIdStr, out int userId))
                    return Unauthorized(ApiResponse<object>.Error("Token không hợp lệ"));

                // Tìm các lớp mà user này đã đăng ký
                var myClasses = await _context.Enrollments
                    .Where(e => e.UserId == userId)
                    .Include(e => e.Class) // Kéo theo thông tin Class
                    .ThenInclude(c => c.Course) // Kéo theo thông tin Course
                    .Select(e => new {
                        e.ClassId,
                        ClassCode = e.Class != null ? e.Class.ClassCode : "Không rõ",
                        CourseName = (e.Class != null && e.Class.Course != null) ? e.Class.Course.CourseName : "Không rõ",
                        EnrollDate = e.EnrollDate,
                        Status = e.Status
                    })
                    .ToListAsync();

                return Ok(ApiResponse<object>.Success(myClasses, "Lấy lịch sử thành công"));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Lỗi lấy lịch sử đăng ký");
                return StatusCode(500, ApiResponse<object>.Error("Lỗi hệ thống khi tải lịch sử"));
            }
        }
    }
}