using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization; // [THÊM] Để dùng [Authorize]
using Microsoft.IdentityModel.Tokens; // [THÊM] Dùng để tạo JWT
using System.IdentityModel.Tokens.Jwt; // [THÊM] Dùng để tạo JWT
using System.Security.Claims; // [THÊM] Để đọc dữ liệu từ Token
using System.Text; // [THÊM] Để dùng Encoding
using BCrypt.Net;
using TestAPIChallenges.Models; 
using TestAPIChallenges.Responses;
using TestAPIChallenges.DTOs;
using TestAPIChallenges.Services; 

namespace TestAPIChallenges.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class AuthController : ControllerBase
    {
        private readonly CourseManagementContext _context;
        private readonly ILogger<AuthController> _logger;
        private readonly EmailService _emailService; 
        private readonly IConfiguration _configuration; // [THÊM] Để lấy Key JWT

        // [SỬA] Bơm thêm IConfiguration vào
        public AuthController(CourseManagementContext context, ILogger<AuthController> logger, EmailService emailService, IConfiguration configuration)
        {
            _context = context;
            _logger = logger;
            _emailService = emailService;
            _configuration = configuration;
        }

        // 4. Đăng nhập (Login) - [SỬA LẠI ĐỂ TRẢ VỀ TOKEN]
        [HttpPost("login")]
        public async Task<IActionResult> Login([FromBody] LoginDto dto)
        {
            if (!ModelState.IsValid) return BadRequest(ApiResponse<object>.Error("Dữ liệu không hợp lệ"));

            try
            {
                var auth = await _context.UserAuths
                    .Include(a => a.User) 
                    .ThenInclude(u => u.Role) // Ép Entity Framework lôi luôn bảng Roles lên
                    .FirstOrDefaultAsync(a => a.Username == dto.Username);

                if (auth == null) return Unauthorized(ApiResponse<object>.Error("Tên đăng nhập hoặc mật khẩu không đúng"));

                bool isValid = BCrypt.Net.BCrypt.Verify(dto.Password, auth.PasswordHash);
                if (!isValid) return Unauthorized(ApiResponse<object>.Error("Tên đăng nhập hoặc mật khẩu không đúng"));

                if (auth.User.IsActive == false || auth.User.IsActive == null)
                {
                    return Unauthorized(ApiResponse<object>.Error("Tài khoản chưa được kích hoạt. Vui lòng kiểm tra email để xác thực mã OTP."));
                }

                // ==========================================
                // [THÊM] TẠO ACCESS TOKEN (JWT) SAU KHI LOGIN THÀNH CÔNG
                // ==========================================
                
                // Giả sử user của bạn có cột Role, nếu chưa có thì mình tạm gán "student"
                // string userRole = auth.User.Role ?? "student"; 
                string userRole = auth.User.Role != null ? auth.User.Role.RoleName.ToLower() : "student";

                var claims = new List<Claim>
                {
                    new Claim(ClaimTypes.NameIdentifier, auth.User.UserId.ToString()), // Nhét ID vào Token
                    new Claim(ClaimTypes.Email, auth.User.Email),                      // Nhét Email vào
                    new Claim(ClaimTypes.Role, userRole)                               // Nhét Role vào
                };

                // Lấy Secret Key từ file cấu hình
                var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_configuration["Jwt:Key"]));
                var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

                // Tạo Token hạn 1 giờ
                var token = new JwtSecurityToken(
                    issuer: null,
                    audience: null,
                    claims: claims,
                    expires: DateTime.Now.AddMinutes(30),
                    signingCredentials: creds
                );

                string jwtToken = new JwtSecurityTokenHandler().WriteToken(token);

                var result = new {
                    userId = auth.User.UserId,
                    fullname = auth.User.FullName,
                    role = userRole,
                    Token = jwtToken // Trả về Token cho Frontend/Postman lưu
                };

                return Ok(ApiResponse<object>.Success(result, "Đăng nhập thành công!"));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Lỗi đăng nhập");
                return StatusCode(500, ApiResponse<object>.Error("Lỗi hệ thống"));
            }
        }

        // 5. Lấy thông tin cá nhân (Profile) - [SỬA LẠI THEO CHUẨN CHALLENGE 5]
        [HttpGet("profile")] // [SỬA] Bỏ {id} đi
        [Authorize] // [THÊM] Bắt buộc phải có Token mới vào được
        public async Task<IActionResult> GetProfile()
        {
            try
            {
                // [THÊM] Lấy ID người dùng từ Token đã giải mã
                var userIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                if (!int.TryParse(userIdStr, out int userId))
                {
                     return Unauthorized(ApiResponse<object>.Error("Token không hợp lệ"));
                }

                // Dùng ID đó lấy thông tin từ DB
                var user = await _context.Users.FirstOrDefaultAsync(u => u.UserId == userId);

                if (user == null) 
                {
                    return NotFound(ApiResponse<object>.Error("Không tìm thấy thông tin người dùng"));
                }

                var result = new 
                {
                    user.UserId,
                    user.FullName,
                    user.Email,
                    user.IsActive,
                    Role = User.FindFirst(ClaimTypes.Role)?.Value // Lấy role từ token cho vui
                };

                return Ok(ApiResponse<object>.Success(result, "Lấy thông tin cá nhân thành công!"));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Lỗi khi lấy Profile");
                return StatusCode(500, ApiResponse<object>.Error("Lỗi hệ thống khi tải profile"));
            }
        }

        // ==========================================
        // [THÊM MỚI] 8. ĐĂNG XUẤT (LOGOUT)
        // ==========================================
        [HttpPost("logout")]
        [Authorize]
        public IActionResult Logout()
        {
            var userEmail = User.FindFirst(ClaimTypes.Email)?.Value;
            _logger.LogInformation($"[Log] Người dùng {userEmail} vừa đăng xuất.");

            return Ok(ApiResponse<object>.Success(null, "Đăng xuất thành công. Vui lòng tự xóa Token ở Client."));
        }

        // ==========================================
        // [THÊM MỚI] 9. TEST PHÂN QUYỀN ROLE (Mô phỏng)
        // ==========================================
        [HttpPost("courses")]
        [Authorize(Roles = "admin,instructor")] // Chỉ admin, instructor mới được gọi API này
        public IActionResult CreateCourse()
        {
            return Ok(ApiResponse<object>.Success(null, "Tạo khóa học thành công vì bạn là Admin hoặc Instructor!"));
        }

        // 6. Đăng ký (Register) - [GIỮ NGUYÊN]
        [HttpPost("register")]
        public async Task<IActionResult> Register([FromBody] RegisterDto dto)
        {
            // ... (Đoạn code gốc của bạn, không cần sửa gì) ...
            if (!ModelState.IsValid) 
                return BadRequest(ApiResponse<object>.Error("Dữ liệu đầu vào không hợp lệ"));

            var isEmailTaken = await _context.Users.AnyAsync(u => u.Email == dto.Email);
            var isUsernameTaken = await _context.UserAuths.AnyAsync(a => a.Username == dto.Username);

            if (isEmailTaken || isUsernameTaken)
            {
                var errors = new List<string>();
                if (isEmailTaken) errors.Add("Email này đã được sử dụng.");
                if (isUsernameTaken) errors.Add("Tên đăng nhập này đã tồn tại.");
                return BadRequest(ApiResponse<object>.Error("Lỗi đăng ký", errors));
            }

            using var transaction = await _context.Database.BeginTransactionAsync();

            try {
                string passwordHash = BCrypt.Net.BCrypt.HashPassword(dto.Password);
                string generatedOtp = new Random().Next(100000, 999999).ToString();

                // 1. TÌM ROLE 'STUDENT' TRONG DATABASE
                var studentRole = await _context.Roles.FirstOrDefaultAsync(r => r.RoleName.ToLower() == "student");
                // 2. GẮN ROLE VÀO LÚC TẠO USER MỚI
                var newUser = new User { 
                    FullName = dto.FullName, 
                    Email = dto.Email,
                    IsActive = false,
                    RoleId = studentRole?.RoleId
                };
                _context.Users.Add(newUser);
                await _context.SaveChangesAsync(); 

                var newAuth = new UserAuth { 
                    UserId = newUser.UserId, 
                    Username = dto.Username, 
                    PasswordHash = passwordHash,
                    OtpCode = generatedOtp, 
                    OtpExpiry = DateTime.Now.AddMinutes(5) 
                };
                _context.UserAuths.Add(newAuth);
                await _context.SaveChangesAsync();

                await transaction.CommitAsync();

                await _emailService.SendOtpEmailAsync(dto.Email, generatedOtp);
                _logger.LogInformation($"Đã gửi OTP {generatedOtp} đến email {dto.Email}");

                return Ok(ApiResponse<object>.Success(null, "Đăng ký thành công! Vui lòng kiểm tra email để nhận mã OTP."));
            }
            catch (Exception ex) {
                await transaction.RollbackAsync();
                _logger.LogError(ex, "Lỗi nghiêm trọng trong quá trình đăng ký");
                return StatusCode(500, ApiResponse<object>.Error("Lỗi hệ thống, vui lòng thử lại sau"));
            }
        }

        // 7. Xác thực OTP - [GIỮ NGUYÊN]
        [HttpPost("verify-otp")]
        public async Task<IActionResult> VerifyOtp([FromBody] VerifyOtpDto dto)
        {
            // ... (Đoạn code gốc của bạn, không cần sửa gì) ...
            try
            {
                var user = await _context.Users.FirstOrDefaultAsync(u => u.Email == dto.Email);
                if (user == null) 
                    return BadRequest(ApiResponse<object>.Error("Không tìm thấy người dùng với email này."));

                var auth = await _context.UserAuths.FirstOrDefaultAsync(a => a.UserId == user.UserId);
                if (auth == null) 
                    return BadRequest(ApiResponse<object>.Error("Lỗi dữ liệu xác thực."));

                var violations = new List<string>();
                if (auth.OtpCode != dto.OtpCode)
                {
                    violations.Add("Mã OTP không chính xác.");
                }
                else if (auth.OtpExpiry < DateTime.Now)
                {
                    violations.Add("Mã OTP đã hết hạn (quá 5 phút).");
                }

                if (violations.Any())
                {
                    return BadRequest(ApiResponse<object>.Error("Xác thực thất bại", violations));
                }

                user.IsActive = true; 
                auth.OtpCode = null; 
                auth.OtpExpiry = null;

                await _context.SaveChangesAsync();

                _logger.LogInformation($"Tài khoản {user.Email} đã xác thực thành công.");
                return Ok(ApiResponse<object>.Success(null, "Xác thực tài khoản thành công! Bạn có thể đăng nhập."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Lỗi khi xác thực OTP");
                return StatusCode(500, ApiResponse<object>.Error("Lỗi hệ thống khi xác thực"));
            }
        }
        
        // 8. Gửi lại mã OTP - [GIỮ NGUYÊN]
        [HttpPost("send-otp")]
        public async Task<IActionResult> SendOtp([FromBody] SendOtpDto dto)
        {
             // ... (Đoạn code gốc của bạn, không cần sửa gì) ...
             try
            {
                var user = await _context.Users.FirstOrDefaultAsync(u => u.Email == dto.Email);
                if (user == null)
                    return BadRequest(ApiResponse<object>.Error("Không tìm thấy tài khoản với email này."));

                if (user.IsActive == true)
                    return BadRequest(ApiResponse<object>.Error("Tài khoản này đã được kích hoạt."));

                var auth = await _context.UserAuths.FirstOrDefaultAsync(a => a.UserId == user.UserId);
                if (auth == null)
                    return BadRequest(ApiResponse<object>.Error("Lỗi dữ liệu hệ thống."));

                string newOtp = new Random().Next(100000, 999999).ToString();
                
                auth.OtpCode = newOtp;
                auth.OtpExpiry = DateTime.Now.AddMinutes(5);
                await _context.SaveChangesAsync();

                await _emailService.SendOtpEmailAsync(dto.Email, newOtp);
                
                _logger.LogInformation("Đã gửi lại mã OTP {Otp} cho email {Email}", newOtp, dto.Email);

                return Ok(ApiResponse<object>.Success(null, "Đã gửi lại mã OTP thành công. Vui lòng kiểm tra email."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Lỗi khi gửi lại mã OTP cho email {Email}", dto.Email);
                return StatusCode(500, ApiResponse<object>.Error("Lỗi hệ thống khi gửi email."));
            }
        }
    }
}