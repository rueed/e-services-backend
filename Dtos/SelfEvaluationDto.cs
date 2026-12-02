namespace PerformanceApi.Dtos;

public class SelfEvaluationDto
{
    public string Text { get; set; } = string.Empty;
    public int Rating { get; set; } // 1-5، إلزامي
}