namespace MyForm.Data;

public sealed class User
{
    public int Id { get; set; }
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";
    public string Phone { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public int RoleId { get; set; }
    public bool Active { get; set; } = true;
    public DateTime RegisteredAt { get; set; } = DateTime.Now;
    public bool EmailVerified { get; set; }
}

public sealed class Role { public int Id { get; set; } public string Name { get; set; } = ""; }
public sealed class Address { public int Id { get; set; } public int UserId { get; set; } public string Text { get; set; } = ""; }
public sealed class Category { public int Id { get; set; } public string Name { get; set; } = ""; public string ImagePath { get; set; } = ""; }

public sealed class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int CategoryId { get; set; }
    public decimal Price { get; set; }
    public int Stock { get; set; }
    public string Description { get; set; } = "";
    public bool Active { get; set; } = true;
    public string ImagePath { get; set; } = "";
}

public sealed class Order
{
    public int Id { get; set; }
    public string Number { get; set; } = "";
    public int? UserId { get; set; }
    public string Customer { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Email { get; set; } = "";
    public DateTime Created { get; set; } = DateTime.Now;
    public decimal Shipping { get; set; }
    public decimal Total { get; set; }
    public string Status { get; set; } = "Pending";
    public string Payment { get; set; } = "Cash on delivery";
    public string Address { get; set; } = "";
    public DateTime? ConfirmedAt { get; set; }
}

public sealed class OrderItem
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public int? ProductId { get; set; }
    public string Name { get; set; } = "";
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public Order? Order { get; set; }
}

public sealed class AppSetting
{
    public int Id { get; set; }
    public decimal ShippingFee { get; set; } = 100;
    public decimal FreeShippingOver { get; set; } = 2000;
    public int LowStockThreshold { get; set; } = 5;
    public string SenderName { get; set; } = "TechHub";
    public string SenderEmail { get; set; } = "";
    public string AdministratorEmail { get; set; } = "";
    public string EmailServiceUrl { get; set; } = "http://127.0.0.1:47831/email";
}

public sealed class CustomerMessage
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public DateTime Created { get; set; } = DateTime.Now;
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    public string SenderName { get; set; } = "";
    public string SenderEmail { get; set; } = "";
    public string Status { get; set; } = "New";
    public DateTime? ReadAt { get; set; }
    public DateTime? RepliedAt { get; set; }
}

public sealed class SecurityToken
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string Purpose { get; set; } = "";
    public string TokenHash { get; set; } = "";
    public DateTime ExpiresAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? UsedAt { get; set; }
}

public sealed class EmailDelivery
{
    public int Id { get; set; }
    public string Key { get; set; } = "";
    public string Type { get; set; } = "";
    public string RecipientHash { get; set; } = "";
    public string Status { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? SentAt { get; set; }
}

public sealed class AuditEntry
{
    public int Id { get; set; }
    public int ActorUserId { get; set; }
    public string Action { get; set; } = "";
    public string TargetType { get; set; } = "";
    public int TargetId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

public sealed class Banner
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public string ImagePath { get; set; } = "";
    public bool Active { get; set; } = true;
}
