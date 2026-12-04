using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Perrari.Api.Services;
using Perrari.Application.Interfaces.Services;
using Perrari.Domain.Entities.Auditorias;
using Perrari.Domain.Entities.Clientes;
using Perrari.Domain.Entities.Inventarios;
using Perrari.Domain.Entities.Security;
using Perrari.Infrastructure.Persistence;
using Perrari.Infrastructure.Persistence.Interceptors;

namespace Perrari.Api.IntegrationTests;

public class AuditInterceptorTests
{
    private static readonly DateTime Now = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Later = Now.AddHours(1);

    private sealed class FakeCurrentUser(Guid? userId, string? ipAddress) : ICurrentUserService
    {
        public Guid? UserId { get; set; } = userId;
        public string? IpAddress { get; set; } = ipAddress;
        public string? UserAgent => "AuditTests";
    }

    private sealed class FixedTimeProvider(DateTime utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc));
    }

    private static PerrariDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<PerrariDbContext>()
            .UseNpgsql("Host=localhost;Database=perrari_audit_unit_tests")
            .UseSnakeCaseNamingConvention()
            .Options;

        return new PerrariDbContext(options);
    }

    private static List<AuditLog> Capture(PerrariDbContext db, AuditInterceptor interceptor)
    {
        db.ChangeTracker.DetectChanges();
        interceptor.CaptureAuditEntries(db);

        return db.ChangeTracker.Entries<AuditLog>()
            .Where(e => e.State == EntityState.Added)
            .Select(e => e.Entity)
            .ToList();
    }

    private static Dictionary<string, JsonElement> ParseJson(string? json)
        => string.IsNullOrWhiteSpace(json)
            ? []
            : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json) ?? [];

    [Fact]
    public void User_Insert_Update_And_Delete_Are_Audited_With_Only_Changed_Columns_And_No_Password()
    {
        var adminId = Guid.CreateVersion7();
        var interceptor = new AuditInterceptor(new FakeCurrentUser(adminId, "203.0.113.10"), new FixedTimeProvider(Now));

        // INSERT
        using (var db = CreateContext())
        {
            var user = User.Create("ana", "ana@perrari.com", "bcrypt-hash-inicial", Now);
            db.Users.Add(user);

            var log = Assert.Single(Capture(db, interceptor));
            Assert.Equal("USERS", log.TableName);
            Assert.Equal(user.Id, log.RecordId);
            Assert.Equal("INSERT", log.Action);
            Assert.Equal(adminId, log.UserId);
            Assert.Equal("203.0.113.10", log.IpAddress);
            Assert.Null(log.OldValues);

            var newVals = ParseJson(log.NewValues);
            Assert.Equal("ana", newVals["username"].GetString());
            Assert.Equal("ana@perrari.com", newVals["email"].GetString());
            Assert.DoesNotContain("password", newVals.Keys);
            Assert.DoesNotContain("bcrypt-hash-inicial", log.NewValues!);
        }

        // UPDATE (solo columnas modificadas)
        using (var db = CreateContext())
        {
            var user = User.Create("ana", "ana@perrari.com", "bcrypt-hash-inicial", Now);
            db.Attach(user);

            user.UpdateProfile("Ana Maria", "ana.maria@perrari.com", Later);

            var log = Assert.Single(Capture(db, interceptor));
            Assert.Equal("USERS", log.TableName);
            Assert.Equal(user.Id, log.RecordId);
            Assert.Equal("UPDATE", log.Action);

            var oldVals = ParseJson(log.OldValues);
            var newVals = ParseJson(log.NewValues);
            Assert.Equal("ana", oldVals["username"].GetString());
            Assert.Equal("Ana Maria", newVals["username"].GetString());
            Assert.Equal("ana@perrari.com", oldVals["email"].GetString());
            Assert.Equal("ana.maria@perrari.com", newVals["email"].GetString());
            Assert.DoesNotContain("is_active", newVals.Keys);
            Assert.DoesNotContain("created_at", newVals.Keys);
            Assert.DoesNotContain("password", newVals.Keys);
        }

        // DELETE
        using (var db = CreateContext())
        {
            var user = User.Create("ana", "ana@perrari.com", "bcrypt-hash-inicial", Now);
            db.Attach(user);
            db.Users.Remove(user);

            var log = Assert.Single(Capture(db, interceptor));
            Assert.Equal("USERS", log.TableName);
            Assert.Equal(user.Id, log.RecordId);
            Assert.Equal("DELETE", log.Action);
            Assert.Null(log.NewValues);
            Assert.DoesNotContain("password", ParseJson(log.OldValues).Keys);
            Assert.DoesNotContain("bcrypt-hash-inicial", log.OldValues!);
        }
    }

    [Fact]
    public void User_ChangePassword_Never_Exposes_Password_Or_Hash()
    {
        var adminId = Guid.CreateVersion7();
        var interceptor = new AuditInterceptor(new FakeCurrentUser(adminId, "198.51.100.5"), new FixedTimeProvider(Later));

        using var db = CreateContext();
        var user = User.Create("luis", "luis@perrari.com", "old-secret-hash-111", Now);
        db.Attach(user);

        user.ChangePassword("new-secret-hash-999", Later);

        var logs = Capture(db, interceptor);
        foreach (var log in logs)
        {
            Assert.DoesNotContain("password", log.OldValues ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("password", log.NewValues ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("old-secret-hash-111", log.OldValues ?? string.Empty);
            Assert.DoesNotContain("new-secret-hash-999", log.NewValues ?? string.Empty);
        }
    }

    [Fact]
    public void User_Totp_And_RecoveryCodes_Never_Expose_Secrets()
    {
        var adminId = Guid.CreateVersion7();
        var interceptor = new AuditInterceptor(new FakeCurrentUser(adminId, "198.51.100.8"), new FixedTimeProvider(Later));

        using var db = CreateContext();
        var user = User.Create("luis", "luis@perrari.com", "hash-1", Now);
        db.Attach(user);

        user.BeginTotpSetup("TOP_SECRET_TOTP_ENCRYPTED", Later);
        user.ConfirmTotp(42, ["RECOVERY_CODE_HASH_SECRET"], Later);

        var logs = Capture(db, interceptor);

        Assert.DoesNotContain(logs, l => l.TableName == "USERS_TOTP");
        Assert.DoesNotContain(logs, l => l.TableName == "RECOVERY_CODES");

        var userLog = Assert.Single(logs, l => l.TableName == "USERS");
        var newVals = ParseJson(userLog.NewValues);
        Assert.True(newVals["two_factor_enabled"].GetBoolean());
        Assert.DoesNotContain("TOP_SECRET_TOTP_ENCRYPTED", userLog.NewValues ?? string.Empty);
        Assert.DoesNotContain("RECOVERY_CODE_HASH_SECRET", userLog.NewValues ?? string.Empty);
    }

    [Fact]
    public void User_SetRoles_Audits_Added_And_Removed_UserRoles_With_Responsible_Admin()
    {
        var adminId = Guid.CreateVersion7();
        var sellerRoleId = Guid.CreateVersion7();
        var inventoryRoleId = Guid.CreateVersion7();
        var interceptor = new AuditInterceptor(new FakeCurrentUser(adminId, "203.0.113.20"), new FixedTimeProvider(Later));

        using var db = CreateContext();
        var user = User.Create("carlos", "carlos@perrari.com", "hash-1", Now);
        user.AssignRole(sellerRoleId);
        db.Attach(user);

        user.SetRoles([inventoryRoleId], Later);

        var roleLogs = Capture(db, interceptor).Where(l => l.TableName == "USER_ROLES").ToList();
        Assert.Equal(2, roleLogs.Count);

        var removed = Assert.Single(roleLogs, l => l.Action == "DELETE");
        Assert.Equal(user.Id, removed.RecordId);
        Assert.NotEqual(Guid.Empty, removed.RecordId);
        Assert.Equal(adminId, removed.UserId);
        Assert.Equal("203.0.113.20", removed.IpAddress);
        Assert.Equal(sellerRoleId, ParseJson(removed.OldValues)["role_id"].GetGuid());

        var added = Assert.Single(roleLogs, l => l.Action == "INSERT");
        Assert.Equal(user.Id, added.RecordId);
        Assert.NotEqual(Guid.Empty, added.RecordId);
        Assert.Equal(adminId, added.UserId);
        Assert.Equal("203.0.113.20", added.IpAddress);
        Assert.Equal(inventoryRoleId, ParseJson(added.NewValues)["role_id"].GetGuid());
    }

    [Fact]
    public void Role_SetPermissions_Audits_Added_And_Removed_RolePermissions_With_Responsible_Admin()
    {
        var adminId = Guid.CreateVersion7();
        var permRead = Guid.CreateVersion7();
        var permWrite = Guid.CreateVersion7();
        var interceptor = new AuditInterceptor(new FakeCurrentUser(adminId, "203.0.113.21"), new FixedTimeProvider(Later));

        using var db = CreateContext();
        var role = Role.Create("SELLER", "Vendedor", Now);
        role.GrantPermission(permRead);
        db.Attach(role);

        role.SetPermissions([permWrite]);

        var permLogs = Capture(db, interceptor).Where(l => l.TableName == "ROLE_PERMISSIONS").ToList();
        Assert.Equal(2, permLogs.Count);

        var removed = Assert.Single(permLogs, l => l.Action == "DELETE");
        Assert.Equal(role.Id, removed.RecordId);
        Assert.NotEqual(Guid.Empty, removed.RecordId);
        Assert.Equal(adminId, removed.UserId);
        Assert.Equal(permRead, ParseJson(removed.OldValues)["permission_id"].GetGuid());

        var added = Assert.Single(permLogs, l => l.Action == "INSERT");
        Assert.Equal(role.Id, added.RecordId);
        Assert.NotEqual(Guid.Empty, added.RecordId);
        Assert.Equal(adminId, added.UserId);
        Assert.Equal(permWrite, ParseJson(added.NewValues)["permission_id"].GetGuid());
    }

    [Fact]
    public void Vehicle_Price_Status_And_Transfer_Events_Are_Audited()
    {
        var userId = Guid.CreateVersion7();
        var branchA = Branch.Create("Maranello", null, null, Now);
        var branchB = Branch.Create("Modena", null, null, Now);
        var interceptor = new AuditInterceptor(new FakeCurrentUser(userId, "198.51.100.30"), new FixedTimeProvider(Later));

        // Cambio de precio
        using (var db = CreateContext())
        {
            var vehicle = Vehicle.Create("ZFF296GTB0000001A", "Ferrari", "296 GTB", 2025, "Rosso", 250_000m, 320_000m, null, branchA.Id, Now);
            db.Attach(vehicle);

            vehicle.UpdateDetails("Ferrari", "296 GTB", 2025, "Rosso", 350_000m, null, Later);

            var log = Assert.Single(Capture(db, interceptor));
            Assert.Equal("VEHICLES", log.TableName);
            Assert.Equal(vehicle.Id, log.RecordId);
            Assert.Equal("UPDATE", log.Action);
            Assert.Equal(320_000m, ParseJson(log.OldValues)["sale_price"].GetDecimal());
            Assert.Equal(350_000m, ParseJson(log.NewValues)["sale_price"].GetDecimal());
            Assert.DoesNotContain("vin", ParseJson(log.NewValues).Keys);
        }

        // Cambio de estatus
        using (var db = CreateContext())
        {
            var vehicle = Vehicle.Create("ZFF296GTB0000001A", "Ferrari", "296 GTB", 2025, "Rosso", 250_000m, 320_000m, null, branchA.Id, Now);
            db.Attach(vehicle);

            vehicle.ChangeStatus(VehicleStatuses.InMaintenance, Later);

            var log = Assert.Single(Capture(db, interceptor));
            Assert.Equal("VEHICLES", log.TableName);
            Assert.Equal(VehicleStatuses.Available, ParseJson(log.OldValues)["status"].GetString());
            Assert.Equal(VehicleStatuses.InMaintenance, ParseJson(log.NewValues)["status"].GetString());
        }

        // Traslado de sucursal (audita Vehicle.BranchId y no duplica VehicleMovement)
        using (var db = CreateContext())
        {
            var vehicle = Vehicle.Create("ZFF296GTB0000001A", "Ferrari", "296 GTB", 2025, "Rosso", 250_000m, 320_000m, null, branchA.Id, Now);
            db.Attach(vehicle);

            var movement = vehicle.TransferTo(branchB.Id, userId, Later);
            db.VehicleMovements.Add(movement);

            var logs = Capture(db, interceptor);
            var vehicleLog = Assert.Single(logs);
            Assert.Equal("VEHICLES", vehicleLog.TableName);
            Assert.Equal(branchA.Id, ParseJson(vehicleLog.OldValues)["branch_id"].GetGuid());
            Assert.Equal(branchB.Id, ParseJson(vehicleLog.NewValues)["branch_id"].GetGuid());
        }
    }

    [Fact]
    public void Client_And_Branch_Operations_Are_Audited()
    {
        var sellerId = Guid.CreateVersion7();
        var interceptor = new AuditInterceptor(new FakeCurrentUser(sellerId, "198.51.100.40"), new FixedTimeProvider(Later));

        // Alta y baja logica de Client
        using (var db = CreateContext())
        {
            var client = Client.Create("Juan Perez", "PEHJ900101ABC", "5512345678", "juan@example.com", Now);
            db.Clients.Add(client);

            var insertLog = Assert.Single(Capture(db, interceptor));
            Assert.Equal("CLIENTS", insertLog.TableName);
            Assert.Equal(client.Id, insertLog.RecordId);
            Assert.Equal("INSERT", insertLog.Action);
        }

        using (var db = CreateContext())
        {
            var client = Client.Create("Juan Perez", "PEHJ900101ABC", "5512345678", "juan@example.com", Now);
            db.Attach(client);

            client.Deactivate(Later);

            var deactivateLog = Assert.Single(Capture(db, interceptor));
            Assert.Equal("CLIENTS", deactivateLog.TableName);
            Assert.Equal("UPDATE", deactivateLog.Action);
            Assert.True(ParseJson(deactivateLog.OldValues)["is_active"].GetBoolean());
            Assert.False(ParseJson(deactivateLog.NewValues)["is_active"].GetBoolean());
        }

        // Alta de Branch
        using (var db = CreateContext())
        {
            var branch = Branch.Create("CDMX Polanco", "Av. Masaryk 100", "5511223344", Now);
            db.Branches.Add(branch);

            var branchLog = Assert.Single(Capture(db, interceptor));
            Assert.Equal("BRANCHES", branchLog.TableName);
            Assert.Equal(branch.Id, branchLog.RecordId);
            Assert.Equal("INSERT", branchLog.Action);
        }
    }

    [Fact]
    public void Excluded_Entities_Do_Not_Generate_Audit_Logs()
    {
        var userId = Guid.CreateVersion7();
        var interceptor = new AuditInterceptor(new FakeCurrentUser(userId, "198.51.100.50"), new FixedTimeProvider(Now));

        using var db = CreateContext();
        db.RefreshTokens.Add(RefreshToken.Create(userId, "token-hash-123", Later, Now));
        db.PasswordResetTokens.Add(PasswordResetToken.Create(userId, new string('a', 64), Later, Now, "198.51.100.50"));
        db.AuthEvents.Add(AuthEvent.Create(userId, AuthEventTypes.LoginSuccess, "198.51.100.50", "tests", AuthEventStatuses.Success, Now));
        db.VehicleMovements.Add(VehicleMovement.Entry(Guid.CreateVersion7(), Guid.CreateVersion7(), userId, Now));

        var logs = Capture(db, interceptor);
        Assert.Empty(logs);
    }

    [Fact]
    public void System_Context_Without_HttpRequest_Records_Null_UserId_And_System_Ip()
    {
        var interceptor = new AuditInterceptor(new FakeCurrentUser(null, null), new FixedTimeProvider(Now));

        using var db = CreateContext();
        var role = Role.Create("ADMIN", "Administrador", Now);
        db.Roles.Add(role);

        var log = Assert.Single(Capture(db, interceptor));
        Assert.Equal("ROLES", log.TableName);
        Assert.Null(log.UserId);
        Assert.Equal("system", log.IpAddress);
    }

    [Fact]
    public async Task AuditLogger_Stages_Explicit_Audit_Log_For_Vehicle_Lock()
    {
        var userId = Guid.CreateVersion7();
        var vehicleId = Guid.CreateVersion7();

        using var db = CreateContext();
        var logger = new AuditLogger(db, new FakeCurrentUser(userId, "203.0.113.99"), new FixedTimeProvider(Now));

        await logger.LogAsync(
            "vehicles",
            vehicleId,
            "update",
            new Dictionary<string, object?> { ["is_locked"] = false, ["locked_by_user_id"] = null },
            new Dictionary<string, object?> { ["is_locked"] = true, ["locked_by_user_id"] = userId },
            Now);

        var entry = Assert.Single(db.ChangeTracker.Entries<AuditLog>()).Entity;
        Assert.Equal("VEHICLES", entry.TableName);
        Assert.Equal(vehicleId, entry.RecordId);
        Assert.Equal("UPDATE", entry.Action);
        Assert.Equal(userId, entry.UserId);
        Assert.Equal("203.0.113.99", entry.IpAddress);
        Assert.False(ParseJson(entry.OldValues)["is_locked"].GetBoolean());
        Assert.True(ParseJson(entry.NewValues)["is_locked"].GetBoolean());
    }

    [Fact]
    public void CurrentUserService_Resolves_Real_Ip_And_Distinguishes_System_Context()
    {
        // Sin HttpContext (seed / tarea interna) -> null (el interceptor escribe "system")
        var noContext = new CurrentUserService(new HttpContextAccessor { HttpContext = null });
        Assert.Null(noContext.UserId);
        Assert.Null(noContext.IpAddress);

        // Con X-Forwarded-For -> toma primera IP real
        var forwardedContext = new DefaultHttpContext();
        forwardedContext.Request.Headers["X-Forwarded-For"] = "198.51.100.7, 10.0.0.1";
        var forwardedUserId = Guid.CreateVersion7();
        forwardedContext.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", forwardedUserId.ToString())]));
        var forwardedService = new CurrentUserService(new HttpContextAccessor { HttpContext = forwardedContext });
        Assert.Equal(forwardedUserId, forwardedService.UserId);
        Assert.Equal("198.51.100.7", forwardedService.IpAddress);

        // IPv4 mapeada en IPv6 -> normalizada a IPv4 limpia
        var mappedContext = new DefaultHttpContext();
        mappedContext.Connection.RemoteIpAddress = IPAddress.Parse("::ffff:192.168.1.25");
        var mappedService = new CurrentUserService(new HttpContextAccessor { HttpContext = mappedContext });
        Assert.Equal("192.168.1.25", mappedService.IpAddress);

        // Peticion HTTP sin RemoteIpAddress -> "unknown" (nunca "system")
        var emptyIpService = new CurrentUserService(new HttpContextAccessor { HttpContext = new DefaultHttpContext() });
        Assert.Equal("unknown", emptyIpService.IpAddress);
    }
}
