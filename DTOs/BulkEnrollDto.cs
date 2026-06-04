using System.ComponentModel.DataAnnotations;

namespace TestAPIChallenges.DTOs
{
    public class BulkEnrollDto
    {
        [Required(ErrorMessage = "Vui lòng cung cấp danh sách email.")]
        [MinLength(1, ErrorMessage = "Cần ít nhất 1 email để thực hiện đăng ký.")]
        public List<string> Emails { get; set; } = new List<string>();
    }
}