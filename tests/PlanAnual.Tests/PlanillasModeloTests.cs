using ClosedXML.Excel;
using PlanAnual.Infrastructure.Servicios;

namespace PlanAnual.Tests;

public class PlanillasModeloTests
{
    static XLWorkbook Abrir(string codigo) => new(new MemoryStream(PlanillasModelo.Generar(codigo, 2027, "Alfa S.A.", "Área Alfa")));

    [Fact]
    public void Cada_anexo_con_planilla_apunta_a_la_suya_y_los_demas_no_tienen()
    {
        Assert.Equal(PlanillasModelo.Instalaciones, PlanillasModelo.DeAnexo("flujograma"));
        Assert.Equal(PlanillasModelo.Paradas, PlanillasModelo.DeAnexo("paradas_planta"));
        Assert.Null(PlanillasModelo.DeAnexo("presentacion_plan"));
        Assert.True(PlanillasModelo.Existe("bloque4"));
        Assert.False(PlanillasModelo.Existe("../etc"));
    }

    [Fact]
    public void Instalaciones_trae_el_area_el_anio_los_insumos_y_los_dos_codigos_de_medicion()
    {
        using var wb = Abrir(PlanillasModelo.Instalaciones);
        var ws = wb.Worksheet("Instalaciones");
        Assert.Contains("Área Alfa", ws.Cell(1, 1).GetString());
        Assert.Contains("2027", ws.Cell(2, 1).GetString());
        Assert.Contains("GLP", ws.Cell(3, 1).GetString());
        var titulos = Enumerable.Range(1, 10).Select(c => ws.Cell(5, c).GetString()).ToList();
        Assert.Equal("Instalación", titulos[0]);
        Assert.StartsWith("Insumo para su funcionamiento", titulos[3]);
        Assert.Contains("tratamiento de petróleo (m³/d)", titulos[4]);
        Assert.Contains("tratamiento de gas (MMm³/d)", titulos[5]);
        Assert.Contains("almacenamiento (m³)", titulos[6]);
        Assert.Equal("Código de punto de medición de ingreso", titulos[7]);
        Assert.Equal("Código de punto de medición fiscal (evacuación)", titulos[8]);
        Assert.Equal("Observaciones", titulos[9]);
        Assert.Equal("", ws.Cell(5, 11).GetString());
    }

    [Fact]
    public void Instalaciones_valida_cada_columna_donde_corresponde_y_no_en_las_de_texto()
    {
        using var wb = Abrir(PlanillasModelo.Instalaciones);
        var ws = wb.Worksheet("Instalaciones");
        bool Tiene(int col, ClosedXML.Excel.XLAllowedValues tipo) => ws.Cell(6, col).HasDataValidation && ws.Cell(6, col).GetDataValidation().AllowedValues == tipo;
        Assert.True(Tiene(2, ClosedXML.Excel.XLAllowedValues.List));                       // Tipo
        Assert.False(ws.Cell(6, 4).HasDataValidation);                                     // Insumo: texto libre
        foreach (var c in new[] { 5, 6, 7 }) Assert.True(Tiene(c, ClosedXML.Excel.XLAllowedValues.Decimal), "col " + c);   // capacidades
        foreach (var c in new[] { 8, 9, 10 }) Assert.False(ws.Cell(6, c).HasDataValidation, "col " + c);                   // códigos y observaciones: texto
    }

    [Fact]
    public void Paradas_calcula_la_duracion_en_dias_inclusive()
    {
        using var wb = Abrir(PlanillasModelo.Paradas);
        var ws = wb.Worksheet("Paradas de planta");
        Assert.Contains("2027", ws.Cell(1, 1).GetString());
        Assert.Contains("promedio diario", ws.Cell(3, 1).GetString());
        Assert.Equal("Pérdida de producción de petróleo (m³/d)", ws.Cell(5, 6).GetString());
        Assert.Equal("Pérdida de producción de gas (MMm³/d)", ws.Cell(5, 7).GetString());
        ws.Cell(6, 2).Value = new DateTime(2027, 3, 10);
        ws.Cell(6, 3).Value = new DateTime(2027, 3, 14);
        Assert.Equal(5, ws.Cell(6, 4).Value.GetNumber());
        Assert.Equal("", ws.Cell(7, 4).Value.ToString());   // sin fechas, sin duración
    }

    [Fact]
    public void Tipo_de_instalacion_ofrece_los_doce_tipos_desde_una_hoja_oculta_y_solo_avisa_si_no_esta()
    {
        Assert.Equal(12, PlanillasModelo.TiposDeInstalacion.Length);
        Assert.Contains("Otra", PlanillasModelo.TiposDeInstalacion);
        Assert.True(string.Join(",", PlanillasModelo.TiposDeInstalacion).Length > 255);   // por eso va en una hoja aparte
        using var wb = Abrir(PlanillasModelo.Instalaciones);
        var listas = wb.Worksheet("Listas");
        Assert.Equal(ClosedXML.Excel.XLWorksheetVisibility.Hidden, listas.Visibility);
        Assert.Equal(PlanillasModelo.TiposDeInstalacion, Enumerable.Range(1, 12).Select(f => listas.Cell(f, 1).GetString()).ToArray());
        var dv = wb.Worksheet("Instalaciones").Cell(6, 2).GetDataValidation();
        Assert.Equal(ClosedXML.Excel.XLAllowedValues.List, dv.AllowedValues);
        Assert.Equal(ClosedXML.Excel.XLErrorStyle.Warning, dv.ErrorStyle);
        Assert.Contains("Listas", dv.MinValue);
        Assert.True(wb.Worksheet("Instalaciones").Cell(35, 2).HasDataValidation);
    }

    [Fact]
    public void El_flujograma_tiene_su_guia_en_pdf_y_el_archivo_esta_en_el_sitio()
    {
        var ruta = PlanillasModelo.GuiaDe("flujograma");
        Assert.NotNull(ruta);
        Assert.Null(PlanillasModelo.GuiaDe("paradas_planta"));
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "PlanAnual.Web"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var archivo = Path.Combine(dir!.FullName, "src", "PlanAnual.Web", "wwwroot", ruta!);
        Assert.True(File.Exists(archivo), archivo);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(archivo)[..4]));
    }

    [Fact]
    public void Bloque4_tiene_las_hojas_de_conflictos_y_equipos()
    {
        using var wb = Abrir(PlanillasModelo.Bloque4);
        Assert.NotNull(wb.Worksheet("Conflictos superficiarios"));
        var eq = wb.Worksheet("Equipos");
        Assert.Equal("Plazo (meses)", eq.Cell(5, 5).GetString());
        Assert.Equal("Costo (USD/día)", eq.Cell(5, 6).GetString());
    }
}

public class PlanillasModeloValidacionesTests
{
    [Theory]
    [InlineData("instalaciones")]
    [InlineData("paradas")]
    [InlineData("bloque4")]
    public void Las_listas_desplegables_van_entre_comillas_o_Excel_descarta_la_validacion(string codigo)
    {
        using var wb = new ClosedXML.Excel.XLWorkbook(new MemoryStream(PlanillasModelo.Generar(codigo, 2027, "Alfa", "Área")));
        var listas = wb.Worksheets.SelectMany(w => w.DataValidations).Where(v => v.AllowedValues == ClosedXML.Excel.XLAllowedValues.List).ToList();
        Assert.NotEmpty(listas);
        // o va entre comillas y corta (≤ 255 caracteres), o apunta a un rango de la hoja oculta «Listas»
        Assert.All(listas, v => Assert.True((v.MinValue.StartsWith('"') && v.MinValue.EndsWith('"') && v.MinValue.Length <= 257) || v.MinValue.Contains("Listas"), v.MinValue));
    }
}
