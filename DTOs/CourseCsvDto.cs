using CsvHelper.Configuration.Attributes;

namespace TestAPIChallenges.DTOs
{
    public class CourseCsvDto
    {
        // Yêu cầu CsvHelper tìm đúng cột có tên "title" trong file Excel/CSV
        [Name("title")]
        public string Title { get; set; } = string.Empty;

        [Name("description")]
        public string? Description { get; set; }

        [Name("instructor_email")]
        public string InstructorEmail { get; set; } = string.Empty;
    }
}