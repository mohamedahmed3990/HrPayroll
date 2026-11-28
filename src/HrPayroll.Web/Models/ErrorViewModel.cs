namespace HrPayroll.Web.Models;

public class ErrorViewModel
{
    public string? RequestId { get; set; }
    public bool ShowRequestId => !string.IsNullOrEmpty(RequestId);

    /// <summary>The HTTP status that led here (for example 404), when the framework passes it along.</summary>
    public int? StatusCode { get; set; }
    public bool IsNotFound => StatusCode == 404;
}
