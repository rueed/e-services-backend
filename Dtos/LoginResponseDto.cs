namespace PerformanceApi.Dtos;

public class LoginResponseDto
{
    public Guid SessionId { get; set; }
    public UserDto User { get; set; } = new();
}


