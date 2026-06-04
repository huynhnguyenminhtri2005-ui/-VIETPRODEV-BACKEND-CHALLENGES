namespace TestAPIChallenges.DTOs
{
    public class PagedResultDto<T>
    {
        public IEnumerable<T> ResponseData { get; set; } = new List<T>();
        public PaginationInfo Pagination { get; set; } = new PaginationInfo();
    }

    public class PaginationInfo
    {
        public int Page { get; set; }
        public int Limit { get; set; }
        public int Total { get; set; }
    }
}