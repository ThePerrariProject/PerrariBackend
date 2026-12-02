# Especificación de API - Perrari Backend

---

## 👥 Módulo de Clientes (`/api/clients`)

Gestión y expediente único de clientes de la concesionaria.

### Permisos Requeridos
- `GET /api/clients`: `CLIENTS:READ`
- `GET /api/clients/{id}`: `CLIENTS:READ`
- `POST /api/clients`: `CLIENTS:CREATE`
- `PUT /api/clients/{id}`: `CLIENTS:UPDATE`
- `POST /api/clients/{id}/deactivate`: `CLIENTS:DELETE`
- `POST /api/clients/{id}/reactivate`: `CLIENTS:UPDATE`

---

### Endpoints

#### 1. Listar Clientes (Paginado)
`GET /api/clients?search={texto}&isActive={true|false}&page={1}&pageSize={20}`

- **Parámetros de consulta (opcionales):**
  - `search`: Búsqueda insensible a mayúsculas/minúsculas por nombre o RFC. Escapa caracteres especiales (`%`, `_`, `\`).
  - `isActive`: Filtra por estado activo (`true`) o desactivado (`false`).
  - `page`: Número de página (mínimo 1, por defecto 1).
  - `pageSize`: Elementos por página (1 a 100, por defecto 20).
- **Respuesta (200 OK):**
  ```json
  {
    "items": [
      {
        "id": "018f1a2b-3c4d-7e8f-9a0b-1c2d3e4f5a6b",
        "name": "Juan Perez Hernandez",
        "rfc": "PEHJ900101ABC",
        "phone": "5512345678",
        "email": "juan.perez@example.com",
        "isActive": true,
        "createdAt": "2026-11-23T06:00:00Z"
      }
    ],
    "page": 1,
    "pageSize": 20,
    "totalCount": 1,
    "totalPages": 1
  }
  ```

#### 2. Detalle de Cliente
`GET /api/clients/{id}`

- **Respuesta (200 OK):**
  ```json
  {
    "id": "018f1a2b-3c4d-7e8f-9a0b-1c2d3e4f5a6b",
    "name": "Juan Perez Hernandez",
    "rfc": "PEHJ900101ABC",
    "phone": "5512345678",
    "email": "juan.perez@example.com",
    "isActive": true,
    "createdAt": "2026-11-23T06:00:00Z",
    "updatedAt": "2026-11-23T06:00:00Z"
  }
  ```
- **Error (404 Not Found):** Si el cliente no existe.

#### 3. Registrar Cliente
`POST /api/clients`

- **Cuerpo de petición:**
  ```json
  {
    "name": "Empresa Automotriz SA de CV",
    "rfc": "EAU101010XYZ",
    "phone": "55-9876-5432",
    "email": "contacto@automotriz.com"
  }
  ```
- **Respuesta (201 Created):**
  - Encabezado `Location`: `/api/clients/{id}`
  - Cuerpo: `ClientDetailDto`
- **Errores:**
  - `400 Bad Request`: Formato de RFC inválido, teléfono con menos o más de 10 dígitos, correo no válido o espacios al inicio/final del nombre.
  - `409 Conflict`: Ya existe un cliente con ese RFC (`"Ya existe un cliente con ese RFC."`).

#### 4. Editar Cliente
`PUT /api/clients/{id}`

- **Cuerpo:** Mismos campos que el alta.
- **Respuesta (200 OK):** `ClientDetailDto`.
- **Errores:**
  - `404 Not Found`: Cliente no existe.
  - `409 Conflict`: Cliente desactivado (`"No se puede editar un cliente desactivado."`) o RFC repetido.

#### 5. Baja Lógica (Desactivar)
`POST /api/clients/{id}/deactivate`

- **Respuesta (204 No Content):** Idempotente. Si ya estaba desactivado, responde 204 sin cambios.

#### 6. Reactivación
`POST /api/clients/{id}/reactivate`

- **Respuesta (204 No Content):** Idempotente. Si ya estaba activo, responde 204 sin cambios.

---

### Validación de RFC
- **Persona Física:** 13 caracteres (`4 letras` + `6 dígitos fecha YYMMDD` + `3 caracteres homoclave`).
- **Persona Moral:** 12 caracteres (`3 letras` + `6 dígitos fecha YYMMDD` + `3 caracteres homoclave`).
- Admite letras `Ñ` y `&`.
- Valida que la fecha `YYMMDD` sea una fecha real en el calendario.
- Admite RFCs genéricos del SAT: `XAXX010101000` (público general) y `XEXX010101000` (extranjero).

---

### Auditoría Inmutable
La entidad `Client` implementa `IAuditable`. El `AuditInterceptor` registra de forma automática cualquier creación, edición o cambio de estado en la tabla `audit_logs` con valores anteriores y nuevos en JSONB.

---

## 🛡️ Módulo de Auditorías (`/api/audit-logs`)

Bitácora forense inmutable que registra de forma automática quién, cuándo, desde qué IP y qué valores (`old_values` / `new_values` en JSONB) cambiaron sobre los registros críticos del sistema.

### Permisos y Reglas de Inmutabilidad
- `GET /api/audit-logs`: `AUDIT:READ`
- `GET /api/audit-logs/{id}`: `AUDIT:READ`
- **Solo inserción**: no existen endpoints ni métodos de repositorio para editar o eliminar registros de `audit_logs`. Además, el trigger de PostgreSQL `trg_audit_logs_immutable` rechaza cualquier `UPDATE` o `DELETE` a nivel de base de datos.
- **Misma transacción**: tanto el `AuditInterceptor` (vía `SaveChanges`) como `IAuditLogger` (en `ExecuteUpdateAsync` dentro de una transacción explícita) guardan el cambio de negocio y la fila de auditoría en la misma transacción. Si falla la auditoría, se revierte todo.

---

### Endpoints de Consulta

#### 1. Listar Registros de Auditoría (Paginado)
`GET /api/audit-logs?tableName={TABLA}&recordId={UUID}&userId={UUID}&action={INSERT|UPDATE|DELETE}&fromDate={ISO}&toDate={ISO}&page={1}&pageSize={20}`

- **Filtros soportados (todos opcionales):**
  - `tableName`: nombre de la tabla afectada (ej. `VEHICLES`, `CLIENTS`, `USERS`, `USER_ROLES`, `ROLE_PERMISSIONS`).
  - `recordId`: UUID del registro afectado (en tablas de relación `user_roles` corresponde a `user_id` y en `role_permissions` a `role_id`).
  - `userId`: UUID del usuario responsable del cambio.
  - `action`: `INSERT`, `UPDATE` o `DELETE`.
  - `fromDate` / `toDate`: rango de fechas en UTC (ISO 8601).
  - `page` / `pageSize`: paginación (máximo 100 elementos por página).

#### 2. Detalle de Registro de Auditoría
`GET /api/audit-logs/{id}`

- Devuelve el evento forense específico o `404 Not Found` si no existe.

---

### Matriz de Cobertura de Entidades

| Módulo | Entidad | Tabla | ¿Se audita? | Mecanismo | Justificación |
|---|---|---|---|---|---|
| Seguridad / Personal | `User` | `users` | **Sí** | `IAuditable` | Altas, edición de perfil, baja lógica, reactivación, desbloqueo y reset de 2FA. La columna `password` se excluye siempre. |
| Seguridad / Personal | `Role` | `roles` | **Sí** | `IAuditable` | Cambios sobre roles del sistema quedan trazados. |
| Seguridad / Personal | `Permission` | `permissions` | **Sí** | `IAuditable` | Protege ante cualquier alta o ajuste futuro en el catálogo de permisos. |
| Seguridad / Personal | `UserRole` | `user_roles` | **Sí** | `IAuditableRecord` | Asignación y retiro de roles a un usuario; registra una fila por cambio con `record_id = user_id` y el admin responsable. |
| Seguridad / Personal | `RolePermission` | `role_permissions` | **Sí** | `IAuditableRecord` | Asignación y retiro de permisos a un rol; registra una fila por cambio con `record_id = role_id` y el admin responsable. |
| Seguridad | `UserTotp` | `users_totp` | **No** | Excluida | Su actividad queda en `auth_events` y en `users.two_factor_enabled`; contiene `secret_encrypted` (dato sensible). |
| Seguridad | `RecoveryCode` | `recovery_codes` | **No** | Excluida | Su generación y uso queda en `auth_events`; contiene `code_hash`. |
| Seguridad | `RefreshToken` | `refresh_tokens` | **No** | Excluida | Alto volumen técnico; ciclo de vida cubierto por `auth_events`; contiene `token_hash`. |
| Seguridad | `PasswordResetToken` | `password_reset_tokens` | **No** | Excluida | Token temporal con `token_hash`; flujo trazado en `auth_events`. |
| Seguridad | `AuthEvent` | `auth_events` | **No** | Excluida | Ya es su propia bitácora de eventos de autenticación de alto volumen. |
| Auditorías | `AuditLog` | `audit_logs` | **No** | Excluida | Excluida explícitamente para evitar recursión infinita. |
| Inventarios | `Branch` | `branches` | **Sí** | `IAuditable` | Altas y cambios en sucursales quedan trazados. |
| Inventarios | `Vehicle` | `vehicles` | **Sí** | `IAuditable` + `IAuditLogger` | Altas, cambio de precio, estatus y traslado pasan por `AuditInterceptor`; los apartados (`lock`, `unlock`, `force-unlock`) se auditan vía `IAuditLogger` en la misma transacción. |
| Inventarios | `VehicleMovement` | `vehicle_movements` | **No** | Decisión de diseño | Es una tabla de historial de solo inserción (`ENTRY`, `TRANSFER`) con usuario y fecha; además, el traslado ya se audita en `vehicles` al cambiar `branch_id`. |
| Clientes | `Client` | `clients` | **Sí** | `IAuditable` | Altas, ediciones, baja lógica y reactivación quedan registradas automáticamente. |
| Ventas *(próximo módulo)* | `Sale`, `Quote` *(por integrar)* | `sales`, `quotes` | **Sí (requerido)** | `IAuditable` | Deben implementar `IAuditable` desde su creación para auditar automáticamente creación, edición y cancelación de ventas/cotizaciones. |

---

### Decisiones Técnicas de Auditoría

1. **Solo columnas modificadas en `UPDATE`**: `AuditInterceptor` compara `OriginalValue` vs `CurrentValue` por propiedad y solo escribe en `old_values` y `new_values` los campos que realmente cambiaron.
2. **Protección de secretos**: nunca se serializan las columnas/propiedades `password`, `password_hash`, `secret`, `secret_encrypted`, `code_hash`, `token_hash`, `replaced_by_token_hash` ni `security_stamp`.
3. **Apartados atómicos de vehículos (`ExecuteUpdateAsync`)**: `VehicleRepository.TryLockAsync`, `TryUnlockAsync` y `ForceUnlockAsync` conservan su `UPDATE ... WHERE ...` atómico en PostgreSQL envuelto en una transacción explícita junto con `IAuditLogger.LogAsync(...)` y `SaveChangesAsync`, manteniendo concurrencia segura y atomicidad con `audit_logs`.
4. **IP real y contexto de sistema**: `CurrentUserService` resuelve la IP real del cliente (`X-Forwarded-For` si existe proxy, o `RemoteIpAddress` normalizado a IPv4) y usa `"unknown"` si hay `HttpContext` sin IP. Solo cuando no existe `HttpContext` (seed o procesos internos) se registra `user_id = null` e `ip_address = "system"`.
5. **Retiro de `AuditLogMiddleware`**: se eliminó el middleware que imprimía `[AUDIT_LOG]` en consola para evitar confusión con la bitácora forense inmutable de `audit_logs`.

---

### Cómo Marcar una Entidad Nueva como Auditable

1. **Entidades con `BaseEntity` (caso estándar — ej. `Sale`, `Quote`):**
   Solo implementa la interfaz marcadora `IAuditable` en la entidad de Dominio:
   ```csharp
   public class Sale : BaseEntity, IAuditable
   {
       // ...
   }
   ```
   Con eso, cualquier `INSERT`, `UPDATE` o `DELETE` que pase por `IUnitOfWork.SaveChangesAsync` quedará auditado automáticamente.

2. **Entidades sin `BaseEntity` (tablas de relación con clave compuesta):**
   Implementa `IAuditableRecord` e indica qué identificador principal debe guardarse en `record_id`:
   ```csharp
   public class UserRole : IAuditableRecord
   {
       public Guid GetAuditRecordId() => UserId;
   }
   ```

3. **Operaciones con SQL directo (`ExecuteUpdateAsync` / `ExecuteDeleteAsync`):**
   Evitar SQL directo sobre entidades auditables salvo que sea indispensable por concurrencia. En ese caso, abrir una transacción explícita y registrar la entrada con `IAuditLogger.LogAsync(...)` + `SaveChangesAsync` antes del `CommitAsync`.

---

### Checklist de Verificación Manual por Módulo (vía `GET /api/audit-logs`)

- [ ] **Personal**: crear usuario, editar perfil, cambiar contraseña (verificar que no aparezca hash), desactivar, reactivar, desbloquear, resetear 2FA y cambiar roles (`tableName=USERS` y `tableName=USER_ROLES`).
- [ ] **Roles**: modificar permisos de un rol (`tableName=ROLE_PERMISSIONS`, verificar `recordId = roleId` y `userId = admin`).
- [ ] **Inventarios**: crear vehículo, cambiar precio de venta, cambiar estatus, trasladar de sucursal, apartar (`lock`), liberar (`unlock`) y forzar liberación (`force-unlock`) (`tableName=VEHICLES`).
- [ ] **Clientes**: crear cliente, editar datos, desactivar y reactivar (`tableName=CLIENTS`).
- [ ] **Ventas** *(al integrarse el módulo)*: crear venta y cancelar venta (`tableName=SALES`).


