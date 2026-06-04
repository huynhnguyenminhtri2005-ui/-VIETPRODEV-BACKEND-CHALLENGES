using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using TestAPIChallenges.Models;
using TestAPIChallenges.Responses;
using TestAPIChallenges.DTOs;

namespace TestAPIChallenges.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    // CHÚ Ý: Chỉ có Admin mới được phép gọi các API trong Controller này
    [Authorize(Roles = "admin")] 
    public class UsersController : ControllerBase
    {
        private readonly CourseManagementContext _context;
        private readonly ILogger<UsersController> _logger;

        public UsersController(CourseManagementContext context, ILogger<UsersController> logger)
        {
            _context = context;
            _logger = logger;
        }

        // Lấy danh sách tất cả người dùng (Học viên & Giáo viên)
        [HttpGet]
        public async Task<IActionResult> GetAllUsers()
        {
            
            // Lấy dữ liệu từ bảng Users, Join với bảng Roles để lấy RoleName
            var users = await _context.Users
                .Include(u => u.Role) 
                .Select(u => new {
                    u.UserId,
                    u.FullName,
                    u.Email,
                    RoleName = u.Role != null ? u.Role.RoleName : "Chưa cấp quyền",
                    u.IsActive
                })
                .ToListAsync();

            return Ok(ApiResponse<object>.Success(users));
        }
        // Xóa người dùng (Chỉ Admin mới được làm)
        [HttpDelete("{id}")]
        public async Task<IActionResult> DeleteUser(int id)
        {
            var user = await _context.Users.FindAsync(id);
            if (user == null) 
                return NotFound(ApiResponse<object>.Error("Không tìm thấy người dùng"));

            _context.Users.Remove(user);
            await _context.SaveChangesAsync();
            return Ok(ApiResponse<object>.Success(null, "Đã xóa người dùng thành công"));
        }

        // Sửa quyền người dùng (Chỉ Admin mới được làm)
        [HttpPut("{id}/role")]
        public async Task<IActionResult> UpdateRole(int id, [FromBody] UpdateRoleDto dto)
        {
            var user = await _context.Users.FindAsync(id);
            if (user == null) 
                return NotFound(ApiResponse<object>.Error("Không tìm thấy người dùng"));

            // Tìm xem tên quyền gửi lên có tồn tại trong bảng Roles không
            var role = await _context.Roles.FirstOrDefaultAsync(r => r.RoleName.ToLower() == dto.RoleName.ToLower());
            if (role == null) 
                return BadRequest(ApiResponse<object>.Error("Quyền không hợp lệ! Chỉ hỗ trợ: admin, teacher, student."));

            // Cập nhật RoleId mới cho User
            user.RoleId = role.RoleId;
            await _context.SaveChangesAsync();

            _logger.LogInformation($"[Role Assign] Admin '{User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value}' đã đổi quyền của User ID {id} thành '{role.RoleName}'.");

            return Ok(ApiResponse<object>.Success(null, $"Đã cập nhật quyền thành [{role.RoleName}] cho người dùng thành công"));
        }
        [HttpGet("roles")]
        public async Task<IActionResult> GetRoles()
        {
            var roles = await _context.Roles
                .Select(r => new { r.RoleId, r.RoleName })
                .ToListAsync();
            return Ok(ApiResponse<object>.Success(roles));
        }
    }
}