namespace HrPayroll.BLL.Dtos;

public enum LoginStatus { Success, InvalidCredentials, LockedOut, Inactive }

public class UserListItemDto
{
    public string Id { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string? Role { get; set; }
    public bool IsActive { get; set; }
    public bool IsLockedOut { get; set; }
    public string? EmployeeText { get; set; }
}

public class UserFormDto
{
    public string? Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public int? EmployeeId { get; set; }
    /// <summary>Only used when creating a user.</summary>
    public string? Password { get; set; }
}

public class EmployeeOptionDto
{
    public int Id { get; set; }
    public string Text { get; set; } = string.Empty;
}

public class PermissionMatrixDto
{
    /// <summary>Roles shown as columns, in display order.</summary>
    public List<string> Roles { get; set; } = new();
    /// <summary>Permission keys shown as rows, in display order.</summary>
    public List<string> Permissions { get; set; } = new();
    /// <summary>Granted permission keys per role.</summary>
    public Dictionary<string, HashSet<string>> Granted { get; set; } = new();
}
