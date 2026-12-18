using System.Globalization;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using PlanAnual.Infrastructure.Legajos;

namespace PlanAnual.Infrastructure.Vencimientos;

// Respuesta de la API de vencimientos de contratos de Legajo de Áreas (v1, solo lectura; ver su API-VENCIMIENTOS.md). Los nombres coinciden con su JSON.
public sealed record AreaDeContrato(int AreaId, string? Area, List<string>? CodigosArea);

/// <param name="Estado">Vigente, Vencido o Inactivo.</param>
/// <param name="BloqueIds">Opcional: ids de los bloques del contrato (los mismos «idbloque» de Legajos). La API todavía no los informa; si los agrega, el cruce pasa a ser exacto.</param>
public sealed record ContratoVencimiento(int ContratoId, string? Contrato, string? Estado, DateOnly FechaFin, List<AreaDeContrato>? Areas, List<int>? BloqueIds = null);

/// <summary>Vencimiento del contrato (la concesión) de un área.</summary>
/// <param name="Vencido">El contrato ya venció (o está dado de baja): no hay uno vigente.</param>
/// <param name="Aproximado">El área tiene varios contratos y no se pudo saber a cuál corresponde el bloque: se toma el de fecha más lejana.</param>
public sealed record VencimientoArea(DateOnly Fecha, bool Vencido, bool Aproximado, string? Contrato);

public interface IVencimientosClient
{
    /// <summary>False si falta la dirección o la clave de la API (el sistema sigue como siempre, con el rango de años manual).</summary>
    bool Configurado { get; }
    Task<IReadOnlyList<ContratoVencimiento>> ContratosAsync(CancellationToken ct = default);
}

/// <summary>
/// Cliente de la API interna de vencimientos de Legajo de Áreas: una sola llamada trae todos los contratos y se guarda unas horas en memoria
/// (los vencimientos casi no cambian). La clave va en el header X-Api-Key y nunca llega al navegador.
/// </summary>
public sealed class VencimientosClient(HttpClient http, IMemoryCache cache, string? apiKey) : IVencimientosClient
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    static readonly TimeSpan Vida = TimeSpan.FromHours(6);

    public bool Configurado => http.BaseAddress is not null && !string.IsNullOrWhiteSpace(apiKey);

    sealed record Respuesta(List<ContratoVencimiento>? Contratos);

    public async Task<IReadOnlyList<ContratoVencimiento>> ContratosAsync(CancellationToken ct = default)
    {
        if (!Configurado) return [];
        // Si la llamada falla no se guarda nada: el próximo pedido vuelve a intentar.
        return (await cache.GetOrCreateAsync("vencimientos:contratos", async e =>
        {
            using var pedido = new HttpRequestMessage(HttpMethod.Get, "api/v1/vencimientos?estado=todos");
            pedido.Headers.Add("X-Api-Key", apiKey);
            using var r = await http.SendAsync(pedido, ct);
            r.EnsureSuccessStatusCode();
            var cuerpo = await r.Content.ReadFromJsonAsync<Respuesta>(Json, ct);
            e.AbsoluteExpirationRelativeToNow = Vida;
            return (IReadOnlyList<ContratoVencimiento>)(cuerpo?.Contratos ?? []);
        }))!;
    }
}

public interface IVencimientosProvider
{
    /// <summary>Vencimiento del área o null si no hay API configurada, no responde o no se encontró el contrato.</summary>
    Task<VencimientoArea?> DeAsync(BloqueInfo bloque, CancellationToken ct = default);
    Task<IReadOnlyDictionary<int, VencimientoArea>> DeAsync(IEnumerable<BloqueInfo> bloques, CancellationToken ct = default);
}

/// <summary>
/// Cruza cada área del Plan Anual con su contrato de Legajo de Áreas. Un problema de la API nunca frena la carga: si no responde, el área sigue con el rango manual.
/// </summary>
public sealed class VencimientosProvider(IVencimientosClient client, TimeProvider? reloj = null) : IVencimientosProvider
{
    public async Task<VencimientoArea?> DeAsync(BloqueInfo bloque, CancellationToken ct = default) =>
        (await DeAsync([bloque], ct)).GetValueOrDefault(bloque.IdBloque);

    public async Task<IReadOnlyDictionary<int, VencimientoArea>> DeAsync(IEnumerable<BloqueInfo> bloques, CancellationToken ct = default)
    {
        var resultado = new Dictionary<int, VencimientoArea>();
        if (!client.Configurado) return resultado;
        IReadOnlyList<ContratoVencimiento> contratos;
        try { contratos = await client.ContratosAsync(ct); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException) { return resultado; }
        var hoy = DateOnly.FromDateTime((reloj ?? TimeProvider.System).GetLocalNow().DateTime);
        foreach (var b in bloques.DistinctBy(x => x.IdBloque))
            if (Resolver(b, contratos, hoy) is { } v) resultado[b.IdBloque] = v;
        return resultado;
    }

    /// <summary>
    /// Elige el contrato del bloque. Orden de cruce: por id de bloque (si la API lo informa), por nombre del área (sin tildes ni mayúsculas) y por código de área.
    /// Entre varios contratos, el vigente hoy; si hay varios vigentes, el de fecha de fin más lejana; si ninguno está vigente, el más reciente (queda marcado como vencido).
    /// </summary>
    public static VencimientoArea? Resolver(BloqueInfo b, IReadOnlyList<ContratoVencimiento> contratos, DateOnly hoy)
    {
        var exacto = true;
        var candidatos = contratos.Where(c => c.BloqueIds?.Contains(b.IdBloque) == true).ToList();
        if (candidatos.Count == 0)
        {
            exacto = false;
            var area = Normalizar(b.NombreArea);
            if (area.Length > 0) candidatos = contratos.Where(c => c.Areas?.Any(a => Normalizar(a.Area) == area) == true).ToList();
        }
        if (candidatos.Count == 0 && !string.IsNullOrWhiteSpace(b.IdNqn))
        {
            var cod = b.IdNqn.Trim();
            candidatos = contratos.Where(c => c.Areas?.Any(a => a.CodigosArea?.Contains(cod, StringComparer.OrdinalIgnoreCase) == true) == true).ToList();
        }
        if (candidatos.Count == 0) return null;

        var vigentes = candidatos.Where(c => !string.Equals(c.Estado, "Inactivo", StringComparison.OrdinalIgnoreCase) && c.FechaFin >= hoy).ToList();
        var pool = vigentes.Count > 0 ? vigentes : candidatos;
        var elegido = pool.OrderByDescending(c => c.FechaFin).First();
        return new VencimientoArea(elegido.FechaFin, Vencido: vigentes.Count == 0, Aproximado: !exacto && pool.Select(c => c.FechaFin).Distinct().Count() > 1, elegido.Contrato);
    }

    /// <summary>Minúsculas, sin tildes y con los espacios y signos reducidos a un espacio: «Aguada  Cánepa» y «aguada canepa» son la misma área.</summary>
    public static string Normalizar(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return "";
        var sb = new StringBuilder();
        foreach (var ch in texto.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : ' ');
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
