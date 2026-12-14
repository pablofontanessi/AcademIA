using Academia.Domain;
using Academia.Ingestion;
using Academia.Ingestion.Reportes;
using Academia.Tests.Soporte;

namespace Academia.Tests;

/// <summary>Paso 6: reportes de corrida y de estado del indice.</summary>
public class ReportesTests : IDisposable
{
    private readonly Escenario _e = new();

    public void Dispose() => _e.Dispose();

    private string CarpetaReportes => _e.Opciones.CarpetaReportes;

    private static readonly TimeZoneInfo Argentina =
        TimeZoneInfo.CreateCustomTimeZone("AR", TimeSpan.FromHours(-3), "Argentina", "Argentina");

    [Fact]
    public async Task La_corrida_manual_deja_su_reporte_con_las_novedades_y_lo_pendiente()
    {
        _e.Actividad(1, _e.EscribirPdf("final.pdf", "contenido"));

        await _e.CorrerAsync();

        var reportes = Directory.GetFiles(CarpetaReportes, "corrida-*.md");
        Assert.Single(reportes);
        var texto = File.ReadAllText(reportes[0]);
        Assert.Equal(texto, File.ReadAllText(Path.Combine(CarpetaReportes, EscritorReportes.ArchivoUltimaCorrida)));
        Assert.Contains("| Nuevos | 1 |", texto);
        Assert.Contains("| 1 | final.pdf | nuevo |", texto);
        Assert.Contains("| Pendientes | 1 |", texto);
        Assert.Contains("| 1 | 10: Proyecto diez | final.pdf | pendiente |", texto);
    }

    [Fact]
    public async Task En_vigilancia_sin_novedades_no_escribe_reporte()
    {
        await _e.CorrerAsync(ModoCorrida.Vigilancia);

        Assert.False(Directory.Exists(CarpetaReportes) && Directory.EnumerateFiles(CarpetaReportes).Any());
    }

    [Fact]
    public async Task Si_no_puede_leer_el_estado_igual_escribe_el_reporte_y_la_corrida_sigue_ok()
    {
        _e.Actividad(1, _e.EscribirPdf("final.pdf", "contenido"));
        _e.Repo.FallaEstado = new InvalidOperationException("base caida");

        var r = await _e.CorrerAsync();

        Assert.Equal(CodigoSalida.Ok, r.Codigo);
        var texto = File.ReadAllText(Path.Combine(CarpetaReportes, EscritorReportes.ArchivoUltimaCorrida));
        Assert.Contains("| 1 | final.pdf | nuevo |", texto);
        Assert.DoesNotContain("Estado del índice", texto);
    }

    [Fact]
    public void Los_motivos_no_rompen_la_tabla()
    {
        var c = new Corrida { CorridaId = 7, Inicio = Utc(2026, 12, 14, 12, 0), Fin = Utc(2026, 12, 14, 12, 2), Errores = 1 };
        c.Detalles.Add(new CorridaDetalle { IdAct = 5, NombreArchivo = "a|b.pdf", Resultado = ResultadoArchivo.Error, Motivo = "linea 1\nlinea 2" });

        var texto = Reporte.DeCorrida(c, null, Argentina);

        Assert.Contains("# Corrida 7 de la ingesta: 14/12/2026 09:00", texto); // hora local
        Assert.Contains("**Duración:** 2 min 0 s", texto);
        Assert.Contains(@"| 5 | a\|b.pdf | **error** | linea 1 linea 2 |", texto);
    }

    [Fact]
    public void El_reporte_de_estado_muestra_el_indice_y_las_ultimas_corridas()
    {
        var estado = new EstadoIndice(
            new Dictionary<EstadoDocumento, int> { [EstadoDocumento.Indexado] = 72, [EstadoDocumento.Error] = 1 },
            Paginas: 4143, Fragmentos: 5227, Fichas: 135, ChunksSinVector: 0, ProyectosVigentes: 135, ProyectosConInforme: 73,
            [new DocumentoParaRevisar(300, 90, "Proyecto escaneado", "scan.pdf", EstadoDocumento.Error,
                DocumentoExtraidoMotivo, Utc(2026, 12, 14, 3, 0))],
            [new Corrida { CorridaId = 9, Inicio = Utc(2026, 12, 14, 0, 14), Fin = Utc(2026, 12, 14, 2, 29), Indexados = 70 }]);

        var texto = Reporte.DeEstado(estado, Utc(2026, 12, 14, 12, 0), Argentina);

        Assert.Contains("| **Indexados (consultables)** | 72 |", texto);
        Assert.Contains("Fragmentos: 5.227", texto);
        Assert.Contains("(73 con informe final)", texto);
        Assert.Contains("| 300 | 90: Proyecto escaneado | scan.pdf | **error** |", texto);
        Assert.Contains("| 9 | 13/12/2026 21:14 | manual | OK | 2 h 15 min | 0 | 0 | 0 | 70 | 0 | 0 |", texto);
        Assert.DoesNotContain("no tienen vector", texto);
    }

    [Fact]
    public void Conserva_solo_los_ultimos_reportes()
    {
        var escritor = new EscritorReportes(CarpetaReportes);
        var inicio = new DateTime(2026, 1, 1, 0, 0, 0);
        for (var i = 0; i < EscritorReportes.MaximoReportes + 3; i++)
            escritor.EscribirCorrida(inicio.AddMinutes(i), "x");

        var quedan = Directory.GetFiles(CarpetaReportes, "corrida-*.md").Select(Path.GetFileName).Order().ToList();
        Assert.Equal(EscritorReportes.MaximoReportes, quedan.Count);
        Assert.Equal("corrida-20260101-000300.md", quedan[0]); // se borraron los 3 mas viejos
    }

    private const string DocumentoExtraidoMotivo = "El PDF no tiene texto extraible.";

    private static DateTime Utc(int a, int m, int d, int h, int min) => new(a, m, d, h, min, 0, DateTimeKind.Utc);
}
