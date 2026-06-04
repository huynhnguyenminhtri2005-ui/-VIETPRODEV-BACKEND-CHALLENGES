using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization; // [QUAN TRỌNG] Thư viện để dùng [Authorize]
using TestAPIChallenges.Models;
using TestAPIChallenges.DTOs;
using TestAPIChallenges.Responses;
using System.Globalization;
using System.IO;
using CsvHelper;
using CsvHelper.Configuration;

namespace TestAPIChallenges.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class CoursesController : ControllerBase
    {
        private readonly CourseManagementContext _context;
        private readonly ILogger<CoursesController> _logger;

        public CoursesController(CourseManagementContext context, ILogger<CoursesController> logger)
        {
            _context = context;
            _logger = logger;
        }

        // GET: /api/courses?search=...&status=...&page=...&limit=...
        // Hàm này ai cũng xem được nên KHÔNG để [Authorize]
        [HttpGet]
        public async Task<IActionResult> GetCourses(
            [FromQuery] string? search, 
            [FromQuery] string? status, 
            [FromQuery] int page = 1, 
            [FromQuery] int limit = 10)
        {
            try
            {
                // 1. Validate tham số hợp lệ
                if (page <= 0) page = 1;
                if (limit <= 0 || limit > 100) limit = 10; // Giới hạn tối đa 100 record/trang

                _logger.LogInformation($"[GET /api/courses] Truy vấn danh sách khóa học: search='{search}', status='{status}', page={page}, limit={limit}");

                // 2. Khởi tạo Query cơ bản (Chưa gọi database, chỉ build câu lệnh sql)
                IQueryable<Course> query = _context.Courses.AsNoTracking();

                // 3. Tìm kiếm theo Search (Tiêu đề - LIKE query)
                if (!string.IsNullOrWhiteSpace(search))
                {
                    // Ép tên khóa học trong DB và từ khóa của người dùng về chữ thường hết rồi mới so sánh
                    query = query.Where(c => c.CourseName.ToLower().Contains(search.Trim().ToLower()));
                }

                // 4. Lọc theo Status
                if (!string.IsNullOrWhiteSpace(status))
                {
                    query = query.Where(c => c.Status.ToLower() == status.Trim().ToLower());
                }

                // 5. Đếm tổng số lượng (Total) trước khi phân trang
                int totalRecords = await query.CountAsync();

                // 6. Thực hiện Phân trang (Pagination)
                var courses = await query
                    .OrderByDescending(c => c.CourseId) // Khóa học mới nhất lên đầu
                    .Skip((page - 1) * limit)           // Bỏ qua các record của trang trước
                    .Take(limit)                        // Lấy số record của trang hiện tại
                    .Select(c => new {                  // Chỉ select những cột cần thiết gửi về web
                        c.CourseId,
                        c.CourseName,
                        c.Description,
                        c.Credits,
                        c.Status
                    })
                    .ToListAsync();

                // 7. Gói dữ liệu theo chuẩn JSON yêu cầu
                var result = new PagedResultDto<object>
                {
                    ResponseData = courses,
                    Pagination = new PaginationInfo
                    {
                        Page = page,
                        Limit = limit,
                        Total = totalRecords
                    }
                };

                return Ok(ApiResponse<object>.Success(result, "Lấy danh sách thành công"));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Lỗi khi truy vấn danh sách khóa học");
                return StatusCode(500, ApiResponse<object>.Error("Lỗi hệ thống khi tải danh sách"));
            }
        }

        
        // 2. CREATE (POST)
        [HttpPost]
        [Authorize(Roles = "admin,teacher")] // [ĐÃ THÊM] Phân quyền tạo
        public async Task<IActionResult> Create([FromBody] CreateCourseDto dto)
        {
            // Tự động kiểm tra [Required], [StringLength] ở DTO
            if (!ModelState.IsValid)
            {
                var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToList();
                return BadRequest(ApiResponse<object>.Error("Dữ liệu không hợp lệ", errors));
            }

            try
            {
                // Nhớ gán thêm trạng thái mặc định nếu cần (hoặc DB đã tự gán 'draft')
                var course = new Course { CourseName = dto.CourseName, Description = dto.Description };
                _context.Courses.Add(course);
                await _context.SaveChangesAsync();
                
                return CreatedAtAction(nameof(GetCourses), ApiResponse<Course>.Success(course, "Tạo thành công"));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Lỗi tạo khóa học");
                return StatusCode(500, ApiResponse<object>.Error("Lỗi hệ thống"));
            }
        }

        // 3. UPDATE (PUT)
        [HttpPut("{id}")]
        [Authorize(Roles = "admin,teacher")] // [ĐÃ THÊM] Phân quyền sửa
        public async Task<IActionResult> Update(int id, [FromBody] CreateCourseDto dto)
        {
            var course = await _context.Courses.FindAsync(id);
            if (course == null) return NotFound(ApiResponse<object>.Error("Không tìm thấy"));

            try
            {
                course.CourseName = dto.CourseName;
                course.Description = dto.Description;
                await _context.SaveChangesAsync();
                return Ok(ApiResponse<Course>.Success(course, "Cập nhật thành công"));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Lỗi cập nhật");
                return StatusCode(500, ApiResponse<object>.Error("Lỗi hệ thống"));
            }
        }

        // 4. DELETE
        [HttpDelete("{id}")]
        [Authorize(Roles = "admin")] // [ĐÃ THÊM] Chỉ admin mới được xóa
        public async Task<IActionResult> Delete(int id)
        {
            var course = await _context.Courses.FindAsync(id);
            if (course == null) return NotFound(ApiResponse<object>.Error("Không tìm thấy"));

            _context.Courses.Remove(course);
            await _context.SaveChangesAsync();
            return Ok(ApiResponse<object>.Success(null, "Xóa thành công"));
        }

        // ==========================================
        // 5. IMPORT CSV
        // ==========================================
        [HttpPost("import")]
        [Authorize(Roles = "admin,teacher")] 
        public async Task<IActionResult> ImportCourses(IFormFile file)
        {
            // 1. Validate file đầu vào
            if (file == null || file.Length == 0)
                return BadRequest(ApiResponse<object>.Error("Vui lòng chọn file CSV để import."));

            if (file.Length > 2 * 1024 * 1024)
                return BadRequest(ApiResponse<object>.Error("File vượt quá dung lượng cho phép (Max 2MB)."));

            if (Path.GetExtension(file.FileName).ToLower() != ".csv")
                return BadRequest(ApiResponse<object>.Error("Chỉ chấp nhận định dạng file .csv"));

            var violations = new List<string>();
            var newCourses = new List<Course>();

            try
            {
                // Mở luồng đọc file
                using var stream = file.OpenReadStream();
                using var reader = new StreamReader(stream);
                var config = new CsvConfiguration(CultureInfo.InvariantCulture) { HasHeaderRecord = true };
                using var csv = new CsvReader(reader, config);

                var records = csv.GetRecords<CourseCsvDto>().ToList();
                
                // 2. Tải danh sách email giảng viên từ DB lên để Validate
                var teacherEmails = await _context.Users
                    .Include(u => u.Role)
                    .Where(u => u.Role != null && u.Role.RoleName.ToLower() == "teacher")
                    .Select(u => u.Email.ToLower())
                    .ToListAsync();

                int rowNumber = 2; // Bỏ qua dòng Header đầu tiên

                // 3. Xử lý từng dòng dữ liệu
                foreach (var record in records)
                {
                    bool hasError = false;

                    // Lỗi 1: Trống tên khóa học
                    if (string.IsNullOrWhiteSpace(record.Title))
                    {
                        violations.Add($"Dòng {rowNumber}: Cột 'title' không được để trống.");
                        hasError = true;
                    }

                    // Lỗi 2: Email giảng viên không hợp lệ (Không tồn tại hoặc không phải là teacher)
                    if (string.IsNullOrWhiteSpace(record.InstructorEmail))
                    {
                        violations.Add($"Dòng {rowNumber}: Cột 'instructor_email' không được để trống.");
                        hasError = true;
                    }
                    else if (!teacherEmails.Contains(record.InstructorEmail.Trim().ToLower()))
                    {
                        violations.Add($"Dòng {rowNumber}: Email '{record.InstructorEmail}' không tồn tại hoặc không thuộc về Giảng viên.");
                        hasError = true;
                    }

                    // 4. MAPPING: Nếu dữ liệu chuẩn, map sang cấu trúc DB của mình
                    if (!hasError)
                    {
                        newCourses.Add(new Course {
                            CourseName = record.Title.Trim(), // Đưa 'title' vào cột 'CourseName'
                            Description = record.Description, // Giữ nguyên 'description'
                            Credits = 3,                      // Tự động gán bằng 3 (Vì DB yêu cầu > 0)
                            Status = "draft"
                        });
                    }
                    rowNumber++;
                }

                // 5. Nếu có lỗi, KHÔNG LƯU, trả về toàn bộ mảng Violations cho Front-end
                if (violations.Any())
                    return BadRequest(ApiResponse<object>.Error("Dữ liệu CSV không hợp lệ", violations));

                // 6. Lưu toàn bộ xuống Database
                _context.Courses.AddRange(newCourses);
                await _context.SaveChangesAsync();

                _logger.LogInformation($"[Import] Đã thêm {newCourses.Count} khóa học từ file CSV.");
                return Ok(ApiResponse<object>.Success(null, $"Đã Import thành công {newCourses.Count} khóa học mới!"));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Lỗi Import CSV. Có thể do cấu trúc file không đúng: title, description, instructor_email");
                return StatusCode(500, ApiResponse<object>.Error("Lỗi hệ thống khi đọc file CSV. Vui lòng đảm bảo cấu trúc cột chính xác."));
            }
        }

        // ==========================================
        // 6. EXPORT CSV (Streaming)
        // ==========================================
        [HttpGet("export")]
        [Authorize(Roles = "admin,teacher")]
        public async Task<IActionResult> ExportCourses([FromQuery] string format = "csv")
        {
            if (format.ToLower() != "csv")
                return BadRequest(ApiResponse<object>.Error("Hệ thống hiện chỉ hỗ trợ format=csv"));

            try
            {
                // MAPPING NGƯỢC: Lấy dữ liệu từ DB, đúc khuôn thành 3 cột y hệt yêu cầu đề bài
                var exportData = await _context.Courses
                    .Select(c => new {
                        title = c.CourseName,
                        description = c.Description,
                        instructor_email = "" // DB không lưu người dạy, nên để khoảng trắng cho đúng chuẩn CSV
                    })
                    .ToListAsync();

                var memoryStream = new MemoryStream();
                // Dùng UTF8Encoding(true) để xuất có BOM -> Giúp Excel đọc tiếng Việt không bị lỗi font
                var streamWriter = new StreamWriter(memoryStream, new System.Text.UTF8Encoding(true));
                var csvWriter = new CsvWriter(streamWriter, CultureInfo.InvariantCulture);

                await csvWriter.WriteRecordsAsync(exportData);
                await streamWriter.FlushAsync();
                
                memoryStream.Position = 0; // Trả con trỏ về đầu luồng tải

                _logger.LogInformation("[Export] Đã xuất danh sách khóa học ra CSV.");
                return File(memoryStream, "text/csv", $"Courses_Export_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Lỗi Export CSV");
                return StatusCode(500, ApiResponse<object>.Error("Lỗi hệ thống khi xuất file CSV"));
            }
        }
    }
}