using System.ComponentModel.DataAnnotations;

namespace TestAPIChallenges.DTOs
{
    public class UpdateRoleDto
    {
        [Required(ErrorMessage = "Vui lòng cung cấp tên quyền mới")]
        public string RoleName { get; set; } = string.Empty;
    }
}