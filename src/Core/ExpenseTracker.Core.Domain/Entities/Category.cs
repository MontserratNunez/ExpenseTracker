using ExpenseTracker.Core.Domain.Common;

namespace ExpenseTracker.Core.Domain.Entities;

public class Category : UserOwnedEntity
{
    public string Name { get; set; } = string.Empty;
    public string Color { get; set; } = "#6C757D";
    public string? Icon { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>Made by the app (like financial costs): it cannot be renamed, deactivated or deleted.</summary>
    public bool IsSystem { get; set; }
}
