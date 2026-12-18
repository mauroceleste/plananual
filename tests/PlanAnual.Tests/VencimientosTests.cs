using System.Net;
using System.Text;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using PlanAnual.Domain.Entities;
using PlanAnual.Infrastructure.Data;
using PlanAnual.Infrastructure.Legajos;
using PlanAnual.Infrastructure.Mail;
using PlanAnual.Infrastructure.Servicios;
using PlanAnual.Infrastructure.Vencimientos;

namespace PlanAnual.Tests;

public class VencimientosResolverTests
{
    static readonly DateOnly Hoy = new(2026, 12, 18);
    static BloqueInfo Bloque(string area, int id = 10, string? nqn = null) => new(id, area, area, "111", "Alfa S.A.", nqn);
    static ContratoVencimiento Contrato(int id, string estado, DateOnly fin, string area, params string[] cods) =>
        new(id, "Contrato " + id, estado, fin, [new AreaDeContrato(id, area, [.. cods])]);

    [Fact]
    public void Cruza_por_nombre_de_area_sin_importar_tildes_mayusculas_ni_espacios()
    {
        var v = VencimientosProvider.Resolver(Bloque("Aguada  Cánepa"), [Contrato(1, "Vigente", new(2037, 3, 1), "AGUADA CANEPA")], Hoy);
        Assert.Equal(new DateOnly(2037, 3, 1), v!.Fecha);
        Assert.False(v.Vencido); Assert.False(v.Aproximado);
    }

    [Fact]
    public void Si_no_hay_contrato_del_area_no_devuelve_nada_aunque_haya_otros()
    {
        Assert.Null(VencimientosProvider.Resolver(Bloque("Área Alfa"), [Contrato(1, "Vigente", new(2037, 3, 1), "Otra área")], Hoy));
        Assert.Null(VencimientosProvider.Resolver(Bloque("Área Alfa"), [], Hoy));
    }

    [Fact]
    public void Prefiere_el_contrato_vigente_al_vencido_aunque_el_vencido_tenga_fecha_mayor()
    {
        var v = VencimientosProvider.Resolver(Bloque("Alfa"), [Contrato(1, "Vencido", new(2020, 1, 1), "Alfa"), Contrato(2, "Vigente", new(2030, 6, 30), "Alfa")], Hoy);
        Assert.Equal(new DateOnly(2030, 6, 30), v!.Fecha); Assert.False(v.Vencido); Assert.Equal("Contrato 2", v.Contrato);
    }

    [Fact]
    public void Con_varios_vigentes_toma_el_mas_lejano_y_avisa_que_es_aproximado()
    {
        var v = VencimientosProvider.Resolver(Bloque("Alfa"), [Contrato(1, "Vigente", new(2028, 1, 1), "Alfa"), Contrato(2, "Vigente", new(2041, 5, 5), "Alfa")], Hoy);
        Assert.Equal(new DateOnly(2041, 5, 5), v!.Fecha); Assert.True(v.Aproximado);
    }

    [Fact]
    public void Con_varios_vigentes_de_la_misma_fecha_no_es_aproximado()
    {
        var v = VencimientosProvider.Resolver(Bloque("Alfa"), [Contrato(1, "Vigente", new(2035, 1, 1), "Alfa"), Contrato(2, "Vigente", new(2035, 1, 1), "Alfa")], Hoy);
        Assert.False(v!.Aproximado);
    }

    [Fact]
    public void Si_todos_estan_vencidos_o_inactivos_toma_el_mas_reciente_y_lo_marca_vencido()
    {
        var v = VencimientosProvider.Resolver(Bloque("Alfa"), [Contrato(1, "Vencido", new(2019, 1, 1), "Alfa"), Contrato(2, "Inactivo", new(2031, 1, 1), "Alfa"), Contrato(3, "Vencido", new(2025, 6, 6), "Alfa")], Hoy);
        Assert.True(v!.Vencido); Assert.Equal(new DateOnly(2031, 1, 1), v.Fecha);   // el inactivo no cuenta como vigente aunque su fecha sea futura
    }

    [Fact]
    public void Si_el_nombre_no_coincide_cruza_por_el_codigo_de_area()
    {
        var v = VencimientosProvider.Resolver(Bloque("Nombre distinto", nqn: "bdto"), [Contrato(1, "Vigente", new(2033, 9, 9), "Bandurria", "BDTO")], Hoy);
        Assert.Equal(new DateOnly(2033, 9, 9), v!.Fecha);
    }

    [Fact]
    public void Si_la_api_informa_los_bloques_el_cruce_es_exacto_y_gana_sobre_el_nombre()
    {
        var porId = new ContratoVencimiento(7, "Contrato del bloque", "Vigente", new(2029, 2, 2), [new AreaDeContrato(1, "Alfa", [])], [10]);
        var porNombre = Contrato(8, "Vigente", new(2045, 1, 1), "Alfa");
        var v = VencimientosProvider.Resolver(Bloque("Alfa", id: 10), [porNombre, porId], Hoy);
        Assert.Equal(new DateOnly(2029, 2, 2), v!.Fecha); Assert.False(v.Aproximado);
    }
}

public class VencimientosClienteTests
{
    sealed class Falso(Func<HttpRequestMessage, HttpResponseMessage> responde) : HttpMessageHandler
    {
        public int Llamadas; public HttpRequestMessage? Ultimo;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) { Llamadas++; Ultimo = r; return Task.FromResult(responde(r)); }
    }
    const string Cuerpo = """
        {"fecha":"2026-12-18","cantidad":1,"contratos":[{"contratoId":256,"contrato":"Puesto Touquet","tipoActividad":"Renegociada 2615","operador":"Oilstone","participantes":[],
        "titulares":["Oilstone"],"areas":[{"areaId":171,"area":"Puesto Touquet","codigosArea":["PTO"]}],"fechaInicio":"1992-01-22","fechaFin":"2027-01-21","diasRestantes":34,"estado":"Vigente","nroExpediente":"EX-1"}]}
        """;
    static (VencimientosClient, Falso) Cliente(Func<HttpRequestMessage, HttpResponseMessage> f, string? clave = "clave-de-prueba")
    {
        var h = new Falso(f);
        return (new VencimientosClient(new HttpClient(h) { BaseAddress = new Uri("http://legajos.test/legajosareas/") }, new MemoryCache(new MemoryCacheOptions()), clave), h);
    }
    static HttpResponseMessage Ok(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task Pide_todos_los_contratos_con_la_clave_en_el_header_y_lee_la_fecha_de_fin()
    {
        var (c, h) = Cliente(_ => Ok(Cuerpo));
        var lista = await c.ContratosAsync();
        var x = Assert.Single(lista);
        Assert.Equal(new DateOnly(2027, 1, 21), x.FechaFin); Assert.Equal("Vigente", x.Estado); Assert.Equal("PTO", x.Areas![0].CodigosArea![0]);
        Assert.Equal("clave-de-prueba", h.Ultimo!.Headers.GetValues("X-Api-Key").Single());
        Assert.Equal("http://legajos.test/legajosareas/api/v1/vencimientos?estado=todos", h.Ultimo.RequestUri!.AbsoluteUri);
    }

    [Fact]
    public async Task Guarda_la_respuesta_en_memoria_y_no_vuelve_a_llamar()
    {
        var (c, h) = Cliente(_ => Ok(Cuerpo));
        await c.ContratosAsync(); await c.ContratosAsync(); await c.ContratosAsync();
        Assert.Equal(1, h.Llamadas);
    }

    [Fact]
    public async Task Sin_clave_o_sin_direccion_no_llama_a_nadie()
    {
        var (sinClave, h) = Cliente(_ => Ok(Cuerpo), clave: "");
        Assert.False(sinClave.Configurado); Assert.Empty(await sinClave.ContratosAsync());
        var sinDireccion = new VencimientosClient(new HttpClient(h), new MemoryCache(new MemoryCacheOptions()), "clave");
        Assert.False(sinDireccion.Configurado); Assert.Empty(await sinDireccion.ContratosAsync());
        Assert.Equal(0, h.Llamadas);
    }

    [Fact]
    public async Task Si_la_api_falla_el_proveedor_devuelve_vacio_sin_romper_y_despues_reintenta()
    {
        var falla = true;
        var (c, h) = Cliente(_ => falla ? new HttpResponseMessage(HttpStatusCode.Unauthorized) : Ok(Cuerpo));
        var prov = new VencimientosProvider(c);
        var bloque = new BloqueInfo(1, "Puesto Touquet", "Puesto Touquet", "111", "Oilstone", null);
        Assert.Null(await prov.DeAsync(bloque));          // 401: se ignora, la carga sigue con el rango manual
        falla = false;
        Assert.Equal(new DateOnly(2027, 1, 21), (await prov.DeAsync(bloque))!.Fecha);   // la falla no quedó guardada
        Assert.Equal(2, h.Llamadas);
    }
}

public sealed class VencimientosServicioTests : IDisposable
{
    sealed class MailFalso : IMailSender { public Task<ResultadoMail> EnviarAsync(IEnumerable<string> para, string asunto, string html) => Task.FromResult(new ResultadoMail(null, para.ToList())); }
    sealed class CfgFalsa : IConfigurationLike { public IEnumerable<string> Lista(string clave) => []; }
    sealed class ProveedorFalso(Func<BloqueInfo, VencimientoArea?> f) : IVencimientosProvider
    {
        public Task<VencimientoArea?> DeAsync(BloqueInfo b, CancellationToken ct = default) => Task.FromResult(f(b));
        public Task<IReadOnlyDictionary<int, VencimientoArea>> DeAsync(IEnumerable<BloqueInfo> bloques, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyDictionary<int, VencimientoArea>>(bloques.Select(b => (b, v: f(b))).Where(x => x.v is not null).ToDictionary(x => x.b.IdBloque, x => x.v!));
    }

    readonly SqliteConnection cn = new("DataSource=:memory:");
    readonly PlanAnualDbContext db;
    static readonly UsuarioSesion Ana = new(1, "Ana (Alfa)", "ana@alfa.com", ["111"], Rol.Empresa);
    static readonly UsuarioSesion Admin = new(3, "Admin", "admin@neuquen.gov.ar", [], Rol.Administrador);
    static readonly BloqueInfo Alfa = new(10, "Área Alfa", "Área Alfa", "111", "Alfa S.A.", null);
    static readonly BloqueInfo Beta = new(11, "Área Beta", "Área Beta", "111", "Alfa S.A.", null);

    public VencimientosServicioTests()
    {
        cn.Open();
        db = new PlanAnualDbContext(new DbContextOptionsBuilder<PlanAnualDbContext>().UseSqlite(cn).Options);
        db.Database.EnsureCreated();
        db.Ciclos.Add(new Ciclo { Anio = 2027, Nombre = "Plan 2027", FechaLimite = new(2099, 1, 1) });
        db.SaveChanges();
    }
    public void Dispose() { db.Dispose(); cn.Dispose(); }

    PresentacionService Servicio(Func<BloqueInfo, VencimientoArea?>? f) => new(db, new MailFalso(), new CfgFalsa(), f is null ? null : new ProveedorFalso(f));
    static VencimientoArea Vence(int anio, bool vencido = false) => new(new DateOnly(anio, 5, 10), vencido, false, "Contrato");

    [Fact]
    public async Task Al_empezar_un_area_el_plan_llega_hasta_el_ano_del_vencimiento_y_queda_guardado()
    {
        var p = await Servicio(_ => Vence(2031)).IniciarAsync(Ana, Alfa, TipoPlan.Convencional);
        Assert.Equal(2027, p.AnioDesde); Assert.Equal(2031, p.AnioHasta); Assert.Equal(new DateOnly(2031, 5, 10), p.VencimientoConcesion);
        Assert.Contains(db.HistorialAreas, h => h.Campo == "Vencimiento de la concesión" && h.Nuevo!.StartsWith("10/05/2031"));
    }

    [Fact]
    public async Task Sin_dato_de_vencimiento_el_plan_sigue_con_los_cinco_anios_de_siempre()
    {
        var p = await Servicio(_ => null).IniciarAsync(Ana, Alfa, TipoPlan.Convencional);
        Assert.Equal(2031, p.AnioHasta); Assert.Null(p.VencimientoConcesion);   // 2027 + 4
        var q = await Servicio(null).IniciarAsync(Ana, Beta, TipoPlan.Convencional);   // y sin proveedor configurado
        Assert.Equal(2031, q.AnioHasta); Assert.Null(q.VencimientoConcesion);
    }

    [Theory]
    [InlineData(2027, false, 2027)]    // vence el mismo año de la convocatoria: solo el primer año
    [InlineData(2031, false, 2031)]    // vigente: hasta el año del vencimiento
    [InlineData(2099, false, 2067)]    // fecha absurda: tope de 40 años
    [InlineData(2020, true, 2031)]     // contrato vencido (puede estar en renovación): no se recorta, quedan los 5 años de siempre
    [InlineData(2026, true, 2031)]
    public void El_ultimo_ano_sigue_al_vencimiento_vigente_y_no_recorta_los_contratos_ya_vencidos(int anioVence, bool vencido, int esperado) =>
        Assert.Equal(esperado, PresentacionService.AnioHastaPara(new Ciclo { Anio = 2027 }, Vence(anioVence, vencido)));

    [Fact]
    public async Task Un_borrador_empezado_sin_la_api_recibe_el_vencimiento_y_su_rango_sin_tocar_llega_hasta_ahi()
    {
        var p = await Servicio(null).IniciarAsync(Ana, Alfa, TipoPlan.Convencional);   // sin API: 2027 a 2031
        Assert.Equal(2031, p.AnioHasta);
        var fecha = await Servicio(_ => Vence(2040)).CompletarVencimientoAsync(p, Ana);
        Assert.Equal(new DateOnly(2040, 5, 10), fecha);
        var guardada = await db.Presentaciones.AsNoTracking().FirstAsync(x => x.Id == p.Id);
        Assert.Equal(new DateOnly(2040, 5, 10), guardada.VencimientoConcesion); Assert.Equal(2040, guardada.AnioHasta); Assert.Equal(2040, p.AnioHasta);
        Assert.Contains(db.HistorialAreas, h => h.Campo == "Años de la planilla" && h.Anterior == "2027–2031" && h.Nuevo!.StartsWith("2027–2040"));
        // una segunda vez no cambia nada más
        var antes = db.HistorialAreas.Count();
        await Servicio(_ => Vence(2099)).CompletarVencimientoAsync(guardada, Ana);
        Assert.Equal(antes, db.HistorialAreas.Count()); Assert.Equal(2040, (await db.Presentaciones.AsNoTracking().FirstAsync(x => x.Id == p.Id)).AnioHasta);
    }

    [Fact]
    public async Task Si_el_rango_lo_eligio_alguien_el_vencimiento_se_guarda_pero_no_lo_cambia()
    {
        var p = await Servicio(null).IniciarAsync(Ana, Alfa, TipoPlan.Convencional);
        await Servicio(null).CambiarRangoAsync(p.Id, Ana, 2027, 2035);
        await Servicio(_ => Vence(2040)).CompletarVencimientoAsync(p, Ana);
        var guardada = await db.Presentaciones.AsNoTracking().FirstAsync(x => x.Id == p.Id);
        Assert.Equal(new DateOnly(2040, 5, 10), guardada.VencimientoConcesion); Assert.Equal(2035, guardada.AnioHasta);
    }

    [Fact]
    public async Task Con_el_contrato_vencido_o_sin_permiso_no_se_toca_el_rango()
    {
        var p = await Servicio(null).IniciarAsync(Ana, Alfa, TipoPlan.Convencional);
        await Servicio(_ => Vence(2024, vencido: true)).CompletarVencimientoAsync(p, Ana);   // vencido: queda el rango de siempre
        Assert.Equal(2031, (await db.Presentaciones.AsNoTracking().FirstAsync(x => x.Id == p.Id)).AnioHasta);

        var q = await Servicio(null).IniciarAsync(Ana, Beta, TipoPlan.Convencional);
        var otra = new UsuarioSesion(9, "Otra empresa", "o@o.com", ["222"], Rol.Empresa);
        await Servicio(_ => Vence(2040)).CompletarVencimientoAsync(q, otra);                    // sin permiso sobre el área: no modifica nada
        var intacta = await db.Presentaciones.AsNoTracking().FirstAsync(x => x.Id == q.Id);
        Assert.Null(intacta.VencimientoConcesion); Assert.Equal(2031, intacta.AnioHasta);
    }

    [Fact]
    public async Task La_planilla_Excel_trae_solo_los_anios_de_cada_area_y_no_recorta_lo_ya_cargado()
    {
        var servicio = Servicio(b => b.IdBloque == 10 ? Vence(2029) : b.IdBloque == 11 ? Vence(2024, vencido: true) : null);   // Alfa vence en 2029; Beta tiene el contrato vencido
        var excel = await servicio.PlantillaAsync(Admin, [Alfa, Beta]);
        using var wb = new XLWorkbook(new MemoryStream(excel));
        var ws = wb.Worksheet("Plan");
        int Filas(int id) => ws.RowsUsed().Count(r => r.Cell(2).TryGetValue<int>(out var v) && v == id);
        Assert.Equal(2 * (12 + 2), Filas(10));          // 2027 mes a mes + 2028 y 2029; por los dos tipos de actividad
        Assert.Equal(2 * (12 + 4), Filas(11));          // contrato vencido: los 5 años de siempre (2027–2031), igual que el sistema

        // Beta, con contrato vencido, ya tiene su rango elegido a mano (2027–2040): la planilla lo respeta, no vuelve a 2031 ni salta a 25 años.
        var pb = await servicio.IniciarAsync(Admin, Beta, TipoPlan.Convencional);
        await servicio.CambiarRangoAsync(pb.Id, Admin, 2027, 2040);
        using (var wbB = new XLWorkbook(new MemoryStream(await servicio.PlantillaAsync(Admin, [Beta]))))
            Assert.Equal(2 * (12 + 13), wbB.Worksheet("Plan").RowsUsed().Count(r => r.Cell(2).TryGetValue<int>(out var v) && v == 11));

        // Alfa ya tiene cargado un plan hasta 2033: la planilla "con lo cargado" no lo recorta aunque el contrato venza antes.
        var p = await servicio.IniciarAsync(Admin, Alfa, TipoPlan.Convencional);
        await servicio.CambiarRangoAsync(p.Id, Admin, 2027, 2033);
        using var wb2 = new XLWorkbook(new MemoryStream(await servicio.PlantillaAsync(Admin, [Alfa], conLoCargado: true)));
        Assert.Equal(2 * (12 + 6), wb2.Worksheet("Plan").RowsUsed().Count(r => r.Cell(2).TryGetValue<int>(out var v) && v == 10));
    }
}
