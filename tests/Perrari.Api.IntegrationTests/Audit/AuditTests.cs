using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Perrari.Api.IntegrationTests.Infrastructure;
using Perrari.Application.DTOs.Auditorias;
using Perrari.Application.DTOs.Auth;
using Perrari.Application.DTOs.Clientes;
using Perrari.Application.DTOs.Inventarios;
using Perrari.Domain.Common;
using Perrari.Domain.Entities.Auditorias;
using Perrari.Domain.Entities.Ventas;

namespace Perrari.Api.IntegrationTests.Audit;

[Collection(IntegrationCollection.Name)]
public class AuditTests(ApiFixture fixture) : IntegrationTestBase(fixture)
{
    private static readonly string[] SensitiveKeys =
    [
        "password", "passwordhash", "password_hash", "secret", "secret_encrypted", "secretencrypted",
        "code_hash", "codehash", "token_hash", "tokenhash", "replaced_by_token_hash", "replacedbytokenhash",
        "security_stamp", "securitystamp"
    ];

    // ---------- Clientes ----------

    [Fact]
    public async Task Crear_un_cliente_genera_una_fila_INSERT_con_los_valores_normalizados()
    {
        var rfc = Builders.NewRfc();
        var client = await Builders.CreateClientAsync(Admin, "Cliente Auditado", rfc, "(55) 1111-2222", "Auditado@Correo.test");

        var rows = await RowsAsync("CLIENTS", client.Id);

        var insert = Assert.Single(rows);
        Assert.Equal("INSERT", insert.Action);
        Assert.Equal(Admin.Id, insert.UserId);
        Assert.StartsWith("10.", insert.IpAddress);
        Assert.Null(insert.OldValues);

        var values = Parse(insert.NewValues);
        Assert.Equal("Cliente Auditado", values.GetProperty("name").GetString());
        Assert.Equal(rfc, values.GetProperty("rfc").GetString());
        Assert.Equal("5511112222", values.GetProperty("phone").GetString());
        Assert.Equal("auditado@correo.test", values.GetProperty("email").GetString());
        Assert.True(values.GetProperty("is_active").GetBoolean());
    }

    [Fact]
    public async Task Editar_un_cliente_genera_una_fila_UPDATE_con_valores_anteriores_y_nuevos()
    {
        var client = await Builders.CreateClientAsync(Admin, "Nombre Original");

        await Admin.Http
            .PutJsonAsync($"/api/clients/{client.Id}", new UpdateClientDto("Nombre Cambiado", client.Rfc, client.Phone, client.Email))
            .ExpectAsync(HttpStatusCode.OK);

        var update = Assert.Single(await RowsAsync("CLIENTS", client.Id), r => r.Action == "UPDATE");

        Assert.Equal("Nombre Original", Parse(update.OldValues).GetProperty("name").GetString());
        Assert.Equal("Nombre Cambiado", Parse(update.NewValues).GetProperty("name").GetString());

        // Lo que no cambio no se registra
        Assert.False(Parse(update.NewValues).TryGetProperty("rfc", out _));
    }

    [Fact]
    public async Task Desactivar_un_cliente_genera_un_UPDATE_de_is_active()
    {
        var client = await Builders.CreateClientAsync(Admin);

        await Admin.Http.PostEmptyAsync($"/api/clients/{client.Id}/deactivate").ExpectAsync(HttpStatusCode.NoContent);

        var update = Assert.Single(await RowsAsync("CLIENTS", client.Id), r => r.Action == "UPDATE");
        Assert.True(Parse(update.OldValues).GetProperty("is_active").GetBoolean());
        Assert.False(Parse(update.NewValues).GetProperty("is_active").GetBoolean());
    }

    // ---------- Columnas sensibles ----------

    [Fact]
    public async Task Las_columnas_sensibles_nunca_aparecen_en_la_auditoria()
    {
        // Se ejercita todo lo que toca contrasenas, tokens y secretos 2FA
        var seller = await NewSellerAsync();
        var newPassword = NewPassword();
        await seller.Http.PostJsonAsync("/api/auth/change-password", new ChangePasswordDto(seller.Password, newPassword))
            .ExpectAsync(HttpStatusCode.NoContent);
        await seller.Http.PostEmptyAsync("/api/auth/2fa/setup").ExpectAsync(HttpStatusCode.OK);
        await Anonymous().PostJsonAsync("/api/auth/refresh", new RefreshTokenDto(seller.Session.RefreshToken));
        await Anonymous().PostJsonAsync("/api/auth/forgot-password", new ForgotPasswordDto(seller.Email));

        var rows = await QueryDbAsync(db => db.AuditLogs.AsNoTracking().ToListAsync());
        Assert.NotEmpty(rows);

        foreach (var row in rows)
        {
            foreach (var json in new[] { row.OldValues, row.NewValues }.Where(j => j is not null))
            {
                var keys = Parse(json).EnumerateObject().Select(p => p.Name.ToLowerInvariant()).ToList();
                Assert.Empty(keys.Intersect(SensitiveKeys));
            }

            Assert.DoesNotContain(newPassword, row.NewValues ?? "");
            Assert.DoesNotContain(seller.Password, row.NewValues ?? "");
        }

        // Ni los tokens, ni los secretos 2FA, ni los eventos de login son entidades auditadas
        var tables = rows.Select(r => r.TableName).Distinct().ToList();
        Assert.DoesNotContain("REFRESH_TOKENS", tables);
        Assert.DoesNotContain("USERS_TOTP", tables);
        Assert.DoesNotContain("RECOVERY_CODES", tables);
        Assert.DoesNotContain("AUTH_EVENTS", tables);
        Assert.DoesNotContain("PASSWORD_RESET_TOKENS", tables);
    }

    // ---------- Apartados ----------

    [Fact]
    public async Task Apartar_liberar_y_liberacion_forzada_dejan_una_fila_UPDATE_en_VEHICLES()
    {
        var seller = await NewSellerAsync();
        var manager = await NewInventoryManagerAsync();
        var branch = await Builders.CreateBranchAsync(Admin);
        var vehicle = await Builders.CreateVehicleAsync(Admin, branch.Id);

        // El reloj de pruebas esta quieto; se mueve un segundo entre pasos para que el orden por fecha sea estable
        await Builders.LockVehicleAsync(seller, vehicle.Id);
        Clock.Advance(TimeSpan.FromSeconds(1));
        await seller.Http.PostEmptyAsync($"/api/vehicles/{vehicle.Id}/unlock").ExpectAsync(HttpStatusCode.NoContent);
        Clock.Advance(TimeSpan.FromSeconds(1));
        await Builders.LockVehicleAsync(seller, vehicle.Id);
        Clock.Advance(TimeSpan.FromSeconds(1));
        await manager.Http.PostEmptyAsync($"/api/vehicles/{vehicle.Id}/force-unlock").ExpectAsync(HttpStatusCode.NoContent);

        var rows = await RowsAsync("VEHICLES", vehicle.Id);
        var updates = rows.Where(r => r.Action == "UPDATE").OrderBy(r => r.CreatedAt).ToList();

        Assert.Single(rows, r => r.Action == "INSERT");
        Assert.Equal(4, updates.Count);

        // apartar
        Assert.True(Parse(updates[0].NewValues).GetProperty("is_locked").GetBoolean());
        Assert.Equal(seller.Id, Parse(updates[0].NewValues).GetProperty("locked_by_user_id").GetGuid());
        Assert.Equal(seller.Id, updates[0].UserId);
        // liberar
        Assert.False(Parse(updates[1].NewValues).GetProperty("is_locked").GetBoolean());
        Assert.True(Parse(updates[1].OldValues).GetProperty("is_locked").GetBoolean());
        // apartar otra vez y liberacion forzada, hecha por otro usuario
        Assert.True(Parse(updates[2].NewValues).GetProperty("is_locked").GetBoolean());
        Assert.False(Parse(updates[3].NewValues).GetProperty("is_locked").GetBoolean());
        Assert.Equal(manager.Id, updates[3].UserId);
    }

    // ---------- Sin fila si la transaccion falla ----------

    [Fact]
    public async Task Una_operacion_rechazada_no_deja_filas_de_auditoria()
    {
        var rfc = Builders.NewRfc();
        await Builders.CreateClientAsync(Admin, rfc: rfc);
        var before = await CountAsync("CLIENTS");

        // RFC duplicado (409) y datos invalidos (400)
        await Admin.Http.PostJsonAsync("/api/clients", new CreateClientDto("Repetido", rfc, "5512345678", "r@correo.test"))
            .ExpectAsync(HttpStatusCode.Conflict);
        await Admin.Http.PostJsonAsync("/api/clients", new CreateClientDto("", "mal", "1", "mal"))
            .ExpectAsync(HttpStatusCode.BadRequest);

        Assert.Equal(before, await CountAsync("CLIENTS"));
    }

    [Fact]
    public async Task Una_venta_rechazada_no_deja_filas_de_auditoria_de_ventas_ni_cambia_el_vehiculo()
    {
        var seller = await NewSellerAsync();
        var scenario = await SalesScenario.CreateAsync(Admin, seller);
        var vehicleRowsBefore = await CountAsync("VEHICLES");

        // Sin apartar el vehiculo: 409
        await Builders.TryCloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id).ExpectAsync(HttpStatusCode.Conflict);

        Assert.Equal(0, await CountAsync("SALES"));
        Assert.Equal(vehicleRowsBefore, await CountAsync("VEHICLES"));
    }

    [Fact]
    public async Task Cerrar_una_venta_audita_la_venta_el_vehiculo_y_la_cotizacion()
    {
        var seller = await NewSellerAsync();
        var scenario = await SalesScenario.CreateAsync(Admin, seller);
        var quotation = await Builders.CreateQuotationAsync(seller, scenario.Client.Id, scenario.Vehicle.Id, termMonths: 0);
        await Builders.LockVehicleAsync(seller, scenario.Vehicle.Id);

        var sale = await Builders.CloseSaleAsync(seller, scenario.Client.Id, scenario.Vehicle.Id, PaymentMethods.Cash, quotationId: quotation.Id);

        var saleRows = await RowsAsync("SALES", sale.Id);
        Assert.Equal("INSERT", Assert.Single(saleRows).Action);
        Assert.Equal(seller.Id, saleRows[0].UserId);

        Assert.Contains(await RowsAsync("VEHICLES", scenario.Vehicle.Id),
            r => r.Action == "UPDATE" && Parse(r.NewValues).TryGetProperty("status", out var s) && s.GetString() == "SOLD");
        Assert.Contains(await RowsAsync("QUOTATIONS", quotation.Id),
            r => r.Action == "UPDATE" && Parse(r.NewValues).TryGetProperty("status", out var s) && s.GetString() == "ACCEPTED");
    }

    // ---------- Consulta: filtros y permiso ----------

    [Fact]
    public async Task El_listado_filtra_por_tabla_accion_usuario_registro_y_fechas()
    {
        var seller = await NewSellerAsync();
        var byAdmin = await Builders.CreateClientAsync(Admin);
        var bySeller = await Builders.CreateClientAsync(seller);
        await Admin.Http.PostEmptyAsync($"/api/clients/{byAdmin.Id}/deactivate").ExpectAsync(HttpStatusCode.NoContent);

        // Tabla (sin importar mayusculas) + accion
        var inserts = await QueryAsync("tableName=clients&action=insert");
        Assert.Equal(2, inserts.TotalCount);
        Assert.All(inserts.Items, i => Assert.Equal("CLIENTS", i.TableName));

        // Usuario
        var fromSeller = await QueryAsync($"tableName=CLIENTS&userId={seller.Id}");
        Assert.Equal(bySeller.Id, Assert.Single(fromSeller.Items).RecordId);
        Assert.NotNull(fromSeller.Items[0].Username); // el nombre de usuario viene resuelto

        // Registro puntual
        var forRecord = await QueryAsync($"recordId={byAdmin.Id}");
        Assert.Equal(2, forRecord.TotalCount); // INSERT + UPDATE

        // Fechas
        var future = Uri.EscapeDataString(Clock.UtcNow.AddHours(2).ToString("O"));
        var past = Uri.EscapeDataString(Clock.UtcNow.AddHours(-2).ToString("O"));
        Assert.Equal(0, (await QueryAsync($"fromDate={future}")).TotalCount);
        Assert.Equal(0, (await QueryAsync($"toDate={past}")).TotalCount);
        Assert.True((await QueryAsync($"fromDate={past}&toDate={future}")).TotalCount > 0);
    }

    [Fact]
    public async Task El_listado_pagina_y_ordena_lo_mas_reciente_primero()
    {
        for (var i = 0; i < 5; i++)
            await Builders.CreateClientAsync(Admin);

        var page1 = await QueryAsync("tableName=CLIENTS&page=1&pageSize=2");
        var page3 = await QueryAsync("tableName=CLIENTS&page=3&pageSize=2");

        Assert.Equal(5, page1.TotalCount);
        Assert.Equal(3, page1.TotalPages);
        Assert.Equal(2, page1.Items.Count);
        Assert.Single(page3.Items);
        Assert.True(page1.Items[0].CreatedAt >= page1.Items[1].CreatedAt);
    }

    [Fact]
    public async Task Solo_AUDIT_READ_puede_consultar_la_auditoria()
    {
        var seller = await NewSellerAsync();
        var manager = await NewInventoryManagerAsync();
        var client = await Builders.CreateClientAsync(Admin);
        var row = (await RowsAsync("CLIENTS", client.Id)).Single();

        await Anonymous().GetAsync("/api/audit-logs").ExpectAsync(HttpStatusCode.Unauthorized);
        await seller.Http.GetAsync("/api/audit-logs").ExpectAsync(HttpStatusCode.Forbidden);
        await manager.Http.GetAsync("/api/audit-logs").ExpectAsync(HttpStatusCode.Forbidden);
        await seller.Http.GetAsync($"/api/audit-logs/{row.Id}").ExpectAsync(HttpStatusCode.Forbidden);

        await Admin.Http.GetAsync("/api/audit-logs").ExpectAsync(HttpStatusCode.OK);
        var detail = await (await Admin.Http.GetAsync($"/api/audit-logs/{row.Id}").ExpectAsync(HttpStatusCode.OK)).ReadAsync<AuditLogDto>();
        Assert.Equal(row.Id, detail.Id);

        await Admin.Http.GetAsync($"/api/audit-logs/{Guid.NewGuid()}").ExpectAsync(HttpStatusCode.NotFound);
    }

    // ---------- Apoyo ----------

    private Task<List<AuditLog>> RowsAsync(string table, Guid recordId)
        => QueryDbAsync(db => db.AuditLogs.AsNoTracking()
            .Where(a => a.TableName == table && a.RecordId == recordId)
            .OrderBy(a => a.CreatedAt)
            .ToListAsync());

    private Task<int> CountAsync(string table)
        => QueryDbAsync(db => db.AuditLogs.CountAsync(a => a.TableName == table));

    private async Task<PagedResultDto<AuditLogDto>> QueryAsync(string query)
    {
        var response = await Admin.Http.GetAsync($"/api/audit-logs?{query}").ExpectAsync(HttpStatusCode.OK);
        return await response.ReadAsync<PagedResultDto<AuditLogDto>>();
    }

    private static JsonElement Parse(string? json)
    {
        Assert.False(string.IsNullOrWhiteSpace(json), "Se esperaba un JSON de valores y llego vacio.");
        using var doc = JsonDocument.Parse(json!);
        return doc.RootElement.Clone();
    }
}
