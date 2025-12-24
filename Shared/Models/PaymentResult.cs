namespace Shared.Models;

public class PaymentResult
{
    public Guid OrderId { get; set; }
    public Guid UserId { get; set; }
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
}

