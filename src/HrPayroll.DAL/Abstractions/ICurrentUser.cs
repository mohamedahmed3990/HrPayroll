namespace HrPayroll.DAL.Abstractions;

/// <summary>Who is making the current request. Implemented in the Web layer.</summary>
public interface ICurrentUser
{
    string? UserId { get; }
    string? UserName { get; }
}
