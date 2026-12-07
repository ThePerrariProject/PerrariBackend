namespace Perrari.Api.IntegrationTests.Infrastructure;

/// <summary>
/// Reloj de la API en las pruebas. Arranca en la hora real y solo se mueve hacia adelante con Advance.
///
/// OJO: JwtBearer valida NotBefore/Expires contra el reloj REAL. Los tokens que se emiten con el reloj
/// adelantado quedarian con NotBefore en el futuro y la API los rechazaria con 401. Por eso: inicie sesion
/// ANTES de llamar a Advance y reutilice esos tokens.
/// </summary>
public sealed class TestClock : TimeProvider
{
    private readonly object _gate = new();
    private DateTimeOffset _now = DateTimeOffset.UtcNow;

    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate) return _now;
    }

    public DateTime UtcNow => GetUtcNow().UtcDateTime;

    public void Advance(TimeSpan by)
    {
        if (by < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(by), "El reloj de pruebas solo avanza.");

        lock (_gate) _now += by;
    }

    public void Reset()
    {
        lock (_gate) _now = DateTimeOffset.UtcNow;
    }
}
