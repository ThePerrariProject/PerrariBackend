using System.Net;
using System.Text;
using Perrari.Api.IntegrationTests.Infrastructure;
using Perrari.Domain.Common;

namespace Perrari.Api.IntegrationTests.CrossCutting;

/// <summary>
/// Matriz de permisos por rol sobre los endpoints principales. Para cada endpoint se declara el permiso que exige;
/// si el rol lo tiene, la respuesta NO debe ser 401/403 (puede ser 400 o 404 porque se manda un cuerpo vacio o un id
/// inventado: lo que se prueba es la autorizacion, no el negocio); si no lo tiene, debe ser 403.
/// </summary>
[Collection(IntegrationCollection.Name)]
public class PermissionMatrixTests(ApiFixture fixture) : IntegrationTestBase(fixture)
{
    private sealed record Endpoint(string Method, string Path, string Permission);

    private static readonly Guid AnyId = Guid.NewGuid();

    private static readonly Endpoint[] Endpoints =
    [
        new("GET", "/api/clients", "CLIENTS:READ"),
        new("GET", $"/api/clients/{AnyId}", "CLIENTS:READ"),
        new("POST", "/api/clients", "CLIENTS:CREATE"),
        new("PUT", $"/api/clients/{AnyId}", "CLIENTS:UPDATE"),
        new("POST", $"/api/clients/{AnyId}/deactivate", "CLIENTS:DELETE"),
        new("POST", $"/api/clients/{AnyId}/reactivate", "CLIENTS:UPDATE"),
        new("GET", $"/api/clients/{AnyId}/sales", "SALES:READ"),

        new("GET", "/api/vehicles", "VEHICLES:READ"),
        new("GET", $"/api/vehicles/{AnyId}", "VEHICLES:READ"),
        new("GET", $"/api/vehicles/{AnyId}/movements", "VEHICLES:READ"),
        new("POST", "/api/vehicles", "VEHICLES:CREATE"),
        new("PUT", $"/api/vehicles/{AnyId}", "VEHICLES:UPDATE"),
        new("PUT", $"/api/vehicles/{AnyId}/status", "VEHICLES:UPDATE"),
        new("POST", $"/api/vehicles/{AnyId}/transfer", "VEHICLES:UPDATE"),
        new("POST", $"/api/vehicles/{AnyId}/lock", "SALES:CREATE"),
        new("POST", $"/api/vehicles/{AnyId}/unlock", "SALES:CREATE"),
        new("POST", $"/api/vehicles/{AnyId}/force-unlock", "VEHICLES:UPDATE"),

        new("GET", "/api/branches", "VEHICLES:READ"),
        new("POST", "/api/branches", "VEHICLES:CREATE"),
        new("PUT", $"/api/branches/{AnyId}", "VEHICLES:UPDATE"),

        new("GET", "/api/quotations", "SALES:READ"),
        new("GET", $"/api/quotations/{AnyId}", "SALES:READ"),
        new("POST", "/api/quotations/simulate", "SALES:READ"),
        new("POST", "/api/quotations/create", "SALES:CREATE"),
        new("POST", $"/api/quotations/{AnyId}/cancel", "SALES:UPDATE"),

        new("GET", "/api/sales", "SALES:READ"),
        new("GET", $"/api/sales/{AnyId}", "SALES:READ"),
        new("GET", $"/api/sales/{AnyId}/receipt", "SALES:READ"),
        new("POST", "/api/sales", "SALES:CREATE"),
        new("POST", $"/api/sales/{AnyId}/cancel", "SALES:DELETE"),

        new("GET", "/api/users", "USERS:READ"),
        new("GET", $"/api/users/{AnyId}", "USERS:READ"),
        new("POST", "/api/users", "USERS:CREATE"),
        new("PUT", $"/api/users/{AnyId}", "USERS:UPDATE"),
        new("PUT", $"/api/users/{AnyId}/roles", "USERS:UPDATE"),
        new("POST", $"/api/users/{AnyId}/deactivate", "USERS:DELETE"),
        new("POST", $"/api/users/{AnyId}/reactivate", "USERS:UPDATE"),
        new("POST", $"/api/users/{AnyId}/unlock", "USERS:UPDATE"),
        new("POST", $"/api/users/{AnyId}/2fa/reset", "USERS:UPDATE"),

        new("GET", "/api/roles", "USERS:READ"),
        new("GET", $"/api/roles/{AnyId}", "USERS:READ"),
        new("PUT", $"/api/roles/{AnyId}/permissions", "USERS:UPDATE"),
        new("GET", "/api/permissions", "USERS:READ"),

        new("GET", "/api/audit-logs", "AUDIT:READ"),
        new("GET", $"/api/audit-logs/{AnyId}", "AUDIT:READ")
    ];

    private static readonly string[] Modules = ["VEHICLES", "CLIENTS", "SALES", "USERS", "AUDIT"];
    private static readonly string[] Actions = ["READ", "CREATE", "UPDATE", "DELETE"];

    /// <summary>Permisos de cada rol segun la semilla (la fuente de verdad que se quiere proteger).</summary>
    private static HashSet<string> PermissionsOf(string role) => role switch
    {
        RoleNames.Admin => Modules.SelectMany(m => Actions.Select(a => $"{m}:{a}")).ToHashSet(),
        RoleNames.Seller => ["CLIENTS:READ", "CLIENTS:CREATE", "CLIENTS:UPDATE", "CLIENTS:DELETE",
                             "SALES:READ", "SALES:CREATE", "SALES:UPDATE", "SALES:DELETE", "VEHICLES:READ"],
        RoleNames.InventoryManager => ["VEHICLES:READ", "VEHICLES:CREATE", "VEHICLES:UPDATE", "VEHICLES:DELETE"],
        _ => throw new ArgumentOutOfRangeException(nameof(role))
    };

    private static async Task<HttpStatusCode> SendAsync(HttpClient http, Endpoint endpoint)
    {
        var method = new HttpMethod(endpoint.Method);
        using var request = new HttpRequestMessage(method, endpoint.Path);

        if (method != HttpMethod.Get)
            request.Content = new StringContent("{}", Encoding.UTF8, "application/json");

        using var response = await http.SendAsync(request);
        return response.StatusCode;
    }

    private async Task AssertMatrixAsync(ApiUser user, string role)
    {
        var granted = PermissionsOf(role);
        var failures = new List<string>();

        foreach (var endpoint in Endpoints)
        {
            var status = await SendAsync(user.Http, endpoint);
            var shouldPass = granted.Contains(endpoint.Permission);

            var denied = status is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized;
            if (shouldPass && denied)
                failures.Add($"{role} deberia poder {endpoint.Method} {endpoint.Path} ({endpoint.Permission}) y recibio {(int)status}");
            if (!shouldPass && status != HttpStatusCode.Forbidden)
                failures.Add($"{role} NO deberia poder {endpoint.Method} {endpoint.Path} ({endpoint.Permission}) y recibio {(int)status}");
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public Task ADMIN_tiene_acceso_a_todo() => AssertMatrixAsync(Admin, RoleNames.Admin);

    [Fact]
    public async Task SELLER_solo_accede_a_clientes_ventas_y_consulta_de_vehiculos()
        => await AssertMatrixAsync(await NewSellerAsync(), RoleNames.Seller);

    [Fact]
    public async Task INVENTORY_MANAGER_solo_accede_a_vehiculos()
        => await AssertMatrixAsync(await NewInventoryManagerAsync(), RoleNames.InventoryManager);

    [Fact]
    public async Task Sin_sesion_todos_los_endpoints_responden_401()
    {
        var anonymous = Anonymous();
        var failures = new List<string>();

        foreach (var endpoint in Endpoints)
        {
            var status = await SendAsync(anonymous, endpoint);
            if (status != HttpStatusCode.Unauthorized)
                failures.Add($"{endpoint.Method} {endpoint.Path} respondio {(int)status} sin sesion");
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }
}
