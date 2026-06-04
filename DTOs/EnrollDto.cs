using System.ComponentModel.DataAnnotations;

namespace TestAPIChallenges.DTOs
{
    public class EnrollDto
    {
        [Required(ErrorMessage = "Vui lòng cung cấp mã lớp học (ClassId)")]
        public int ClassId { get; set; }
    }
}