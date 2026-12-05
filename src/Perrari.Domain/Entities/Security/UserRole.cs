using Perrari.Domain.Common;

namespace Perrari.Domain.Entities.Security;

public class UserRole : IAuditableRecord
{
    private UserRole() { }

    internal UserRole(Guid userId, Guid roleId)
    {
        UserId = userId;
        RoleId = roleId;
    }

    public Guid UserId { get; private set; }
    public Guid RoleId { get; private set; }

    public User User { get; private set; } = default!;
    public Role Role { get; private set; } = default!;

    public Guid GetAuditRecordId() => UserId;
}