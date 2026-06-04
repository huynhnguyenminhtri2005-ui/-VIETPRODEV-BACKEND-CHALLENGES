using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TestAPIChallenges.Models;
using TestAPIChallenges.DTOs;
using TestAPIChallenges.Responses;
using Microsoft.AspNetCore.Authorization;

namespace TestAPIChallenges.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class ClassesController : ControllerBase
    {
        private readonly CourseManagementContext _context;
        private readonly ILogger<ClassesController> _logger;

        public ClassesController(CourseManagementContext context, ILogger<ClassesController> logger)
        {
            _context = context;
            _logger = logger;
        }

        // 1. Lấy danh sách lớp học (Kèm thông tin Khóa học)
        [HttpGet]
        public async Task<IActionResult> GetAll()
        {
            var data = await _context.Classes
                .Include(c => c.Course) 
                // Chỉ "nhặt" những thông tin cần thiết để gửi về web, chặt đứt vòng lặp
                .Select(c => new {
                    c.ClassId,
                    c.ClassCode,
                    c.StartDate,
                    c.EndDate,
                    Course = c.Course != null ? new { c.Course.CourseName, c.Course.Status } : null
                })
                .ToListAsync();

            // Nhớ đổi ApiResponse<List<Class>> thành ApiResponse<object>
            return Ok(ApiResponse<object>.Success(data));
        }

        // 2. Lấy chi tiết 1 lớp học
        [HttpGet("{id}")]
        public async Task<IActionResult> GetById(int id)
        {
            var item = await _context.Classes.Include(c => c.Course).FirstOrDefaultAsync(c => c.ClassId == id);
            if (item == null) return NotFound(ApiResponse<object>.Error("Không tìm thấy lớp học"));
            return Ok(ApiResponse<Class>.Success(item));
        }

        // 3. Tạo mới lớp học (Có kiểm tra CourseId)
        [HttpPost]
        public async Task<IActionResult> Create([FromBody] ClassDto dto)
        {
            if (!ModelState.IsValid) return BadRequest(ApiResponse<object>.Error("Dữ liệu lỗi", null));

            // Kiểm tra xem CourseId có tồn tại không trước khi tạo lớp
            var course = await _context.Courses.AnyAsync(c => c.CourseId == dto.CourseId);
            if (!course) return BadRequest(ApiResponse<object>.Error("Khóa học (CourseId) không tồn tại!"));

            try
            {
                var newClass = new Class
                {
                    ClassCode = dto.ClassCode,
                    CourseId = dto.CourseId,
                    StartDate = dto.StartDate,
                    EndDate = dto.EndDate
                };

                _context.Classes.Add(newClass);
                await _context.SaveChangesAsync();
                return CreatedAtAction(nameof(GetById), new { id = newClass.ClassId }, ApiResponse<Class>.Success(newClass, "Tạo lớp thành công"));
            }
            catch (Exception ex)
            {
                // 1. Ghi log chi tiết cho bạn (Developer) xem ở Terminal
                _logger.LogError("--- PHÁT HIỆN LỖI KHI TẠO LỚP ---");
                _logger.LogError("Thông báo: {Message}", ex.Message);
                
                // Nếu có lỗi từ Database trả về, nó sẽ nằm ở đây
                if (ex.InnerException != null) 
                {
                    _logger.LogError("Lỗi gốc từ Database: {Inner}", ex.InnerException.Message);
                }

                _logger.LogError("Vị trí lỗi (StackTrace): {Stack}", ex.StackTrace);

                // 2. Trả về cho người dùng (Kín đáo để bảo mật)
                return StatusCode(500, ApiResponse<object>.Error("Hệ thống gặp sự cố khi lưu dữ liệu."));
            }
        }

        // 4. Cập nhật lớp học
        [HttpPut("{id}")]
        public async Task<IActionResult> Update(int id, [FromBody] ClassDto dto)
        {
            var item = await _context.Classes.FindAsync(id);
            if (item == null) return NotFound(ApiResponse<object>.Error("Không tìm thấy lớp học"));

            // Kiểm tra CourseId mới có hợp lệ không nếu người dùng thay đổi khóa học của lớp
            var course = await _context.Courses.AnyAsync(c => c.CourseId == dto.CourseId);
            if (!course) return BadRequest(ApiResponse<object>.Error("Khóa học mới không hợp lệ!"));

            item.ClassCode = dto.ClassCode;
            item.CourseId = dto.CourseId;
            item.StartDate = dto.StartDate;
            item.EndDate = dto.EndDate;

            await _context.SaveChangesAsync();
            return Ok(ApiResponse<Class>.Success(item, "Cập nhật thành công"));
        }

        // 5. Xóa lớp học
        [HttpDelete("{id}")]
        public async Task<IActionResult> Delete(int id)
        {
            var item = await _context.Classes.FindAsync(id);
            if (item == null) return NotFound(ApiResponse<object>.Error("Không tìm thấy"));

            _context.Classes.Remove(item);
            await _context.SaveChangesAsync();
            return Ok(ApiResponse<object>.Success(null, "Đã xóa lớp học"));
        }

        // 6. BULK ENROLL (Nhiều học viên vào lớp) - Ứng dụng Transaction (Challenge 11)
        [HttpPost("{id}/bulk-enroll")]
        [Authorize(Roles = "admin,instructor")] // Chỉ Admin và Giảng viên (Instructor) mới được dùng
        public async Task<IActionResult> BulkEnroll(int id, [FromBody] BulkEnrollDto dto)
        {
            if (!ModelState.IsValid) 
                return BadRequest(ApiResponse<object>.Error("Dữ liệu đầu vào không hợp lệ"));

            // 1. Kiểm tra lớp học có tồn tại không
            var classItem = await _context.Classes.FindAsync(id);
            if (classItem == null)
            {
                return NotFound(ApiResponse<object>.Error("Lớp học không tồn tại trong hệ thống.", new List<string> { "Không tìm thấy ClassId tương ứng." }));
            }

            var violations = new List<string>();
            var enrollmentsToAdd = new List<Enrollment>();

            // =======================================================
            // 2. KHỞI TẠO TRANSACTION ĐỂ ĐẢM BẢO TÍNH TOÀN VẸN (ACID)
            // =======================================================
            using var transaction = await _context.Database.BeginTransactionAsync();

            try
            {
                // 3. Xử lý từng email trong danh sách đầu vào
                foreach (var email in dto.Emails)
                {
                    string cleanEmail = email.Trim().ToLower();

                    // Kiểm tra User có tồn tại không
                    var user = await _context.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == cleanEmail);
                    if (user == null)
                    {
                        violations.Add($"Email '{cleanEmail}' chưa được đăng ký trong hệ thống.");
                        continue;
                    }

                    // Kiểm tra User đã Enroll vào lớp này chưa
                    bool isEnrolled = await _context.Enrollments
                        .AnyAsync(e => e.UserId == user.UserId && e.ClassId == id);
                    
                    if (isEnrolled)
                    {
                        violations.Add($"Học viên '{cleanEmail}' đã được ghi danh vào lớp này từ trước.");
                        continue;
                    }

                    // Thêm vào danh sách chờ lưu
                    enrollmentsToAdd.Add(new Enrollment
                    {
                        UserId = user.UserId,
                        ClassId = id,
                        Status = "Active",
                        EnrollDate = DateTime.Now
                    });
                }

                // 4. KIỂM TRA ĐIỀU KIỆN ROLLBACK
                // Nếu có bất kỳ lỗi nào xuất hiện trong quá trình lặp (tồn tại dữ liệu sai)
                if (violations.Any())
                {
                    // Lập tức quay xe, hủy bỏ toàn bộ những gì nãy giờ chuẩn bị
                    await transaction.RollbackAsync(); 
                    _logger.LogWarning($"[Bulk Enroll] Giao dịch thất bại tại lớp ID {id}. Số lượng lỗi: {violations.Count}");
                    
                    return BadRequest(ApiResponse<object>.Error("Đăng ký hàng loạt thất bại do có dữ liệu không hợp lệ.", violations));
                }

                // 5. NẾU DỮ LIỆU HOÀN HẢO -> LƯU VÀ XÁC NHẬN (COMMIT)
                await _context.Enrollments.AddRangeAsync(enrollmentsToAdd);
                await _context.SaveChangesAsync();

                await transaction.CommitAsync(); // Chính thức ghi vào Database

                _logger.LogInformation($"[Bulk Enroll] Giao dịch thành công. Đã thêm {enrollmentsToAdd.Count} học viên vào lớp ID {id}.");
                return Ok(ApiResponse<object>.Success(null, $"Thêm thành công {enrollmentsToAdd.Count} học viên vào lớp!"));
            }
            catch (Exception ex)
            {
                // Xử lý khi có lỗi hệ thống bất ngờ (Rớt mạng, lỗi DB,...)
                await transaction.RollbackAsync(); 
                _logger.LogError(ex, $"[Bulk Enroll] Lỗi Transaction khi thêm học viên vào lớp ID {id}");
                
                return StatusCode(500, ApiResponse<object>.Error("Lỗi hệ thống khi xử lý giao dịch (Transaction)."));
            }
        }
    }
}