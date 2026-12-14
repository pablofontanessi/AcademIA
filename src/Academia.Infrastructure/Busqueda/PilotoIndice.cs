using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Academia.Domain;
using Academia.Infrastructure.Persistencia;
using Academia.Ingestion;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Academia.Infrastructure.Busqueda;

/// <summary>
/// Paso 7: piloto de punta a punta sobre el indice real.
/// <list type="number">
/// <item><b>Criterios de aceptacion</b> (integridad): todo indexado, cada fragmento con pagina, vector y metadatos,
/// sin duplicados, una ficha por proyecto, sin mails en el texto y enlaces a PDF que existen.</item>
/// <item><b>Preparacion para CU-04</b>: cuantos informes tienen secciones de objetivos, metodologia y conclusiones.</item>
/// <item><b>Consultas de prueba</b> de CU-01, CU-02, CU-03 y CU-05 con proyectos esperados, y consultas sin
/// respuesta en el repositorio para comprobar que el sistema dice "no encontre evidencia".</item>
/// </list>
/// Escribe el resultado en CarpetaDatos\reportes\piloto.md. Solo lee: no modifica el indice.
/// </summary>
public sealed class PilotoIndice(
    AcademiaDbContext db,
    BuscadorHibrido buscador,
    IOptions<OpcionesIngesta> ingesta,
    IOptions<OpcionesBusqueda> busqueda,
    ILogger<PilotoIndice> log)
{
    public const int ResultadosEvaluados = 5;
    private static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-AR");

    public sealed record Control(string Criterio, int Problemas, string Detalle, bool Informativo = false)
    {
        public bool Ok => Informativo || Problemas == 0;
    }

    public sealed record ResultadoConsulta(ConsultaPiloto Consulta, ResultadoBusqueda Resultado, int? Rango,
        int EsperadosEnTop, float? SimilitudEsperado, int ViolacionesFiltro)
    {
        public bool EsNegativa => Consulta.SinEvidencia;
        public bool Acierto1 => Rango == 1;
        public bool Acierto5 => Rango is <= ResultadosEvaluados;
        public bool NegativaOk => EsNegativa && Resultado.SinEvidencia;
        public bool Ok => EsNegativa ? NegativaOk : Acierto5 && ViolacionesFiltro == 0;
    }

    public sealed record ResultadoPiloto(IReadOnlyList<Control> Controles, IReadOnlyList<ResultadoConsulta> Consultas, string Reporte)
    {
        public bool CriteriosOk => Controles.All(c => c.Ok);
    }

    public async Task<ResultadoPiloto> EjecutarAsync(string archivoConsultas, CancellationToken ct)
    {
        log.LogInformation("Controles de integridad...");
        var controles = await ControlesAsync(ct);
        var cobertura = await CoberturaSeccionesAsync(ct);

        var consultas = Cargar(archivoConsultas);
        log.LogInformation("{Cantidad} consultas de prueba...", consultas.Count);
        var proyectos = await db.Proyectos.AsNoTracking().ToDictionaryAsync(p => p.IdInv, ct);
        var conInforme = (await db.Documentos.AsNoTracking().Where(d => d.Estado == EstadoDocumento.Indexado)
            .Select(d => d.IdInv).Distinct().ToListAsync(ct)).ToHashSet();

        buscador.Preparar();
        var resultados = new List<ResultadoConsulta>();
        foreach (var c in consultas)
        {
            ct.ThrowIfCancellationRequested();
            var filtros = c.Filtros?.Resolver(proyectos);
            var r = c.RelacionadosDe is { } id
                ? await buscador.RelacionadosAsync(id, 10, ct)
                : await buscador.BuscarAsync(c.Consulta ?? "", filtros, 10, ct);
            resultados.Add(Evaluar(c, r, filtros, proyectos, conInforme));
            var ultimo = resultados[^1];
            log.LogInformation("{Id}: {Estado} ({Ms} ms)", c.Id, ultimo.Ok ? "OK" : "FALLA", (int)r.Duracion.TotalMilliseconds);
        }

        var reporte = Escribir(controles, cobertura, resultados);
        return new ResultadoPiloto(controles, resultados, reporte);
    }

    // ---------------------------------------------------------------- criterios de aceptacion

    private async Task<List<Control>> ControlesAsync(CancellationToken ct)
    {
        var c = new List<Control>
        {
            new("Informes finales sin indexar (pendientes o con error)",
                await ContarAsync("SELECT count(*) FROM documentos WHERE estado IN ('pendiente', 'error')", ct),
                "Todos los informes con archivo tienen que quedar consultables."),
            new("Documentos cuyo total de fragmentos no coincide con los guardados",
                await ContarAsync("""
                    SELECT count(*) FROM documentos d WHERE d.estado = 'indexado'
                      AND d.total_chunks IS DISTINCT FROM (SELECT count(*) FROM chunks c WHERE c.documento_id = d.documento_id)
                    """, ct),
                "Detecta una indexacion a medias."),
            new("Documentos cuyo total de páginas no coincide con las guardadas",
                await ContarAsync("""
                    SELECT count(*) FROM documentos d WHERE d.estado = 'indexado'
                      AND d.total_paginas IS DISTINCT FROM (SELECT count(*) FROM paginas p WHERE p.documento_id = d.documento_id)
                    """, ct),
                "La tabla paginas se usa para la ventana ampliada y para resumir (CU-04)."),
            new("Fragmentos sin página válida",
                await ContarAsync("""
                    SELECT count(*) FROM chunks c JOIN documentos d USING (documento_id)
                    WHERE c.tipo = 'fragmento' AND (c.pagina_inicio < 1 OR c.pagina_fin < c.pagina_inicio OR c.pagina_fin > d.total_paginas)
                    """, ct),
                "Cada cita tiene que poder abrir el PDF en la página correcta (CU-06)."),
            new("Fragmentos o fichas sin vector de 1024 dimensiones",
                await ContarAsync("SELECT count(*) FROM chunks WHERE embedding IS NULL OR vector_dims(embedding) <> 1024", ct),
                "Sin vector no aparecen en la búsqueda por significado."),
            new("Fragmentos o fichas sin metadatos (encabezado de contexto)",
                await ContarAsync("SELECT count(*) FROM chunks WHERE coalesce(contexto, '') = ''", ct),
                "El encabezado lleva proyecto, año, carrera y sección."),
            new("Fragmentos repetidos en un documento (mismo índice)",
                await ContarAsync("SELECT count(*) FROM (SELECT 1 FROM chunks WHERE documento_id IS NOT NULL GROUP BY documento_id, indice HAVING count(*) > 1) x", ct),
                "Reprocesar no tiene que duplicar."),
            new("Fragmentos con el mismo texto repetido en un documento",
                await ContarAsync("SELECT count(*) FROM (SELECT 1 FROM chunks WHERE documento_id IS NOT NULL GROUP BY documento_id, md5(texto) HAVING count(*) > 1) x", ct),
                "Si hay, se repiten en el PDF (por ejemplo, una tabla igual en dos anexos).", Informativo: true),
            new("Proyectos vigentes sin ficha o con más de una",
                await ContarAsync("""
                    SELECT count(*) FROM proyectos p WHERE p.vigente
                      AND (SELECT count(*) FROM chunks c WHERE c.tipo = 'ficha' AND c.id_inv = p.id_inv) <> 1
                    """, ct),
                "Una ficha por proyecto, con o sin informe."),
            new("Direcciones de mail en el texto indexado",
                await ContarAsync("""
                    SELECT (SELECT count(*) FROM chunks WHERE texto ~* '[a-z0-9._%+-]+@[a-z0-9-]+(\.[a-z0-9-]+)+')
                         + (SELECT count(*) FROM paginas WHERE texto ~* '[a-z0-9._%+-]+@[a-z0-9-]+(\.[a-z0-9-]+)+')
                    """, ct),
                "Los datos personales se enmascaran antes de indexar."),
            await EnlacesAsync(ct)
        };
        return c;
    }

    /// <summary>CU-06: el enlace de cada informe apunta a un archivo que existe en el sitio (solo se lee).</summary>
    private async Task<Control> EnlacesAsync(CancellationToken ct)
    {
        const string criterio = "Informes cuyo PDF no existe en el sitio";
        var raiz = ingesta.Value.RaizSitio;
        if (string.IsNullOrWhiteSpace(raiz) || !Directory.Exists(raiz))
            return new Control(criterio, 0, "No se verificó: falta Ingesta:RaizSitio.", Informativo: true);
        var rutas = await db.Documentos.AsNoTracking().Where(d => d.Estado == EstadoDocumento.Indexado)
            .Select(d => d.RutaPublica ?? d.RutaPdfSitio).ToListAsync(ct);
        var faltan = rutas.Count(r => !File.Exists(Path.Combine(raiz, r.TrimStart('/', '\\').Replace('/', Path.DirectorySeparatorChar))));
        return new Control(criterio, faltan, $"Se revisaron {rutas.Count} enlaces contra {raiz}.");
    }

    private sealed record Cobertura(int Informes, int Objetivos, int Metodologia, int Conclusiones);

    /// <summary>CU-04: para resumir hace falta encontrar objetivos, metodologia y resultados o conclusiones.</summary>
    private async Task<Cobertura> CoberturaSeccionesAsync(CancellationToken ct)
    {
        async Task<int> Con(string patron) => await ContarAsync($"""
            SELECT count(DISTINCT c.documento_id) FROM chunks c JOIN documentos d USING (documento_id)
            WHERE d.estado = 'indexado' AND unaccent(coalesce(c.seccion, '')) ~* '{patron}'
            """, ct);
        return new Cobertura(
            await ContarAsync("SELECT count(*) FROM documentos WHERE estado = 'indexado'", ct),
            await Con("objetiv"),
            await Con("metodolog|metodo|diseno de (la )?investigacion"),
            await Con("conclusi|resultado|hallazgo|consideraciones finales|reflexiones finales|discusion"));
    }

    private async Task<int> ContarAsync(string sql, CancellationToken ct)
    {
        var conexion = (NpgsqlConnection)db.Database.GetDbConnection();
        var abrio = conexion.State != System.Data.ConnectionState.Open;
        if (abrio) await conexion.OpenAsync(ct);
        try
        {
            await using var cmd = new NpgsqlCommand(sql, conexion);
            return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
        }
        finally
        {
            if (abrio) await conexion.CloseAsync();
        }
    }

    // ---------------------------------------------------------------- consultas

    private static List<ConsultaPiloto> Cargar(string archivo)
    {
        var json = File.ReadAllText(archivo);
        var datos = JsonSerializer.Deserialize<ArchivoConsultas>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        });
        return datos?.Consultas ?? [];
    }

    private static ResultadoConsulta Evaluar(ConsultaPiloto c, ResultadoBusqueda r, FiltrosBusqueda? filtros,
        IReadOnlyDictionary<int, Proyecto> proyectos, IReadOnlySet<int> conInforme)
    {
        var ids = r.Proyectos.Select(p => p.IdInv).ToList();
        var indice = ids.FindIndex(id => c.Esperados.Contains(id));
        var enTop = ids.Take(ResultadosEvaluados).Count(id => c.Esperados.Contains(id));
        var similitud = r.Proyectos.Concat(r.Descartados).Where(p => c.Esperados.Contains(p.IdInv))
            .Select(p => (float?)p.Similitud).Max();
        var violaciones = filtros is null ? 0 : ids.Count(id => !Cumple(proyectos[id], filtros, conInforme.Contains(id)));
        return new ResultadoConsulta(c, r, indice < 0 ? null : indice + 1, enTop, similitud, violaciones);
    }

    /// <summary>Se vuelve a comprobar cada filtro en C#, independiente del SQL del buscador.</summary>
    private static bool Cumple(Proyecto p, FiltrosBusqueda f, bool tieneInforme)
    {
        var anio = p.Convocatoria ?? p.FechaInicio?.Year;
        return (f.Carrera is null || Contiene(string.Join(" ", p.Carreras), f.Carrera))
               && (f.Autor is null || Contiene((p.Director ?? "") + " " + string.Join(" ", p.Integrantes), f.Autor))
               && (f.TipoProyecto is null || Contiene(p.TipoProyecto ?? "", f.TipoProyecto))
               && (f.AnioDesde is null || anio >= f.AnioDesde)
               && (f.AnioHasta is null || anio <= f.AnioHasta)
               && (!f.SoloConInforme || tieneInforme);
    }

    private static bool Contiene(string texto, string parte) =>
        CultureInfo.InvariantCulture.CompareInfo.IndexOf(texto, parte, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    // ---------------------------------------------------------------- reporte

    private string Escribir(List<Control> controles, Cobertura cobertura, List<ResultadoConsulta> rs)
    {
        var op = busqueda.Value;
        var sb = new StringBuilder();
        sb.AppendLine($"# Piloto del índice de AcademIA: {DateTime.Now.ToString("dd/MM/yyyy HH:mm", Es)}");
        sb.AppendLine();
        sb.AppendLine("## Criterios de aceptación");
        sb.AppendLine();
        sb.AppendLine("| Control | Resultado | Detalle |");
        sb.AppendLine("|---|---|---|");
        foreach (var c in controles)
            sb.AppendLine($"| {c.Criterio} | {(c.Informativo ? $"{c.Problemas} (informativo)" : c.Ok ? "OK (0)" : $"**{c.Problemas}**")} | {c.Detalle} |");

        sb.AppendLine();
        sb.AppendLine("## Preparación para resumir (CU-04)");
        sb.AppendLine();
        sb.AppendLine($"De {cobertura.Informes} informes indexados, tienen una sección detectada de:");
        sb.AppendLine();
        sb.AppendLine($"- Objetivos: {Pct(cobertura.Objetivos, cobertura.Informes)}");
        sb.AppendLine($"- Metodología: {Pct(cobertura.Metodologia, cobertura.Informes)}");
        sb.AppendLine($"- Resultados o conclusiones: {Pct(cobertura.Conclusiones, cobertura.Informes)}");

        var positivas = rs.Where(r => !r.EsNegativa).ToList();
        var negativas = rs.Where(r => r.EsNegativa).ToList();
        sb.AppendLine();
        sb.AppendLine("## Calidad de la búsqueda");
        sb.AppendLine();
        sb.AppendLine($"Umbral de similitud: {op.UmbralSimilitud:0.00} (búsqueda) y {op.UmbralRelacionados:0.00} (relacionados). " +
                      $"Se evalúan los primeros {ResultadosEvaluados} proyectos.");
        sb.AppendLine();
        sb.AppendLine("| Caso | Consultas | Primer resultado correcto | Correcto entre los 5 primeros | MRR |");
        sb.AppendLine("|---|---:|---:|---:|---:|");
        foreach (var g in positivas.GroupBy(r => r.Consulta.Caso).OrderBy(g => g.Key))
            sb.AppendLine($"| {g.Key} | {g.Count()} | {Pct(g.Count(r => r.Acierto1), g.Count())} | {Pct(g.Count(r => r.Acierto5), g.Count())} | {Mrr(g):0.00} |");
        sb.AppendLine($"| **Total** | {positivas.Count} | {Pct(positivas.Count(r => r.Acierto1), positivas.Count)} | " +
                      $"{Pct(positivas.Count(r => r.Acierto5), positivas.Count)} | {Mrr(positivas):0.00} |");
        sb.AppendLine();
        sb.AppendLine($"- Consultas sin respuesta en el repositorio que se rechazaron (\"no encontré evidencia\"): " +
                      $"{negativas.Count(r => r.NegativaOk)} de {negativas.Count}.");
        var filtradas = positivas.Where(r => r.Consulta.Filtros is not null).ToList();
        if (filtradas.Count > 0)
            sb.AppendLine($"- Resultados que no cumplían el filtro (CU-02): {filtradas.Sum(r => r.ViolacionesFiltro)}.");
        sb.AppendLine($"- Tiempo por consulta (incluye calcular el vector de la pregunta): promedio " +
                      $"{rs.Average(r => r.Resultado.Duracion.TotalMilliseconds):0} ms, máximo {rs.Max(r => r.Resultado.Duracion.TotalMilliseconds):0} ms.");

        // Calibracion del umbral: similitud del proyecto esperado frente a la mejor similitud de las consultas sin respuesta.
        var simPos = positivas.Where(r => r.Consulta.RelacionadosDe is null && r.SimilitudEsperado is not null)
            .Select(r => r.SimilitudEsperado!.Value).Order().ToList();
        var simNeg = negativas.Select(r => r.Resultado.MejorSimilitud).Order().ToList();
        if (simPos.Count > 0 && simNeg.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("### Calibración del umbral");
            sb.AppendLine();
            sb.AppendLine($"- Similitud del proyecto esperado (consultas con respuesta): mínima {simPos[0]:0.000}, " +
                          $"mediana {simPos[simPos.Count / 2]:0.000}, máxima {simPos[^1]:0.000}.");
            sb.AppendLine($"- Mejor similitud de las consultas sin respuesta: mínima {simNeg[0]:0.000}, máxima {simNeg[^1]:0.000}.");
        }

        sb.AppendLine();
        sb.AppendLine("## Detalle por consulta");
        foreach (var r in rs)
        {
            var c = r.Consulta;
            sb.AppendLine();
            var que = c.RelacionadosDe is { } id ? $"relacionados con el proyecto {id}" : $"\"{c.Consulta}\"";
            sb.AppendLine($"### {c.Id} ({c.Caso}): {que} → {(r.Ok ? "OK" : "**FALLA**")}");
            sb.AppendLine();
            if (c.Filtros is not null) sb.AppendLine($"Filtros: {c.Filtros.Describir()}.  ");
            if (r.EsNegativa)
                sb.AppendLine($"Esperado: sin evidencia. Obtenido: {(r.Resultado.SinEvidencia ? "sin evidencia" : $"{r.Resultado.Proyectos.Count} proyectos")} " +
                              $"(mejor similitud {r.Resultado.MejorSimilitud:0.000}).  ");
            else
                sb.AppendLine($"Esperados: {string.Join(", ", c.Esperados)}. Primer esperado en el puesto: {(r.Rango?.ToString() ?? "no aparece")}" +
                              $" · similitud {(r.SimilitudEsperado is { } s ? s.ToString("0.000") : "-")}" +
                              (r.ViolacionesFiltro > 0 ? $" · **{r.ViolacionesFiltro} resultados no cumplen el filtro**" : "") + "  ");
            sb.AppendLine();
            sb.AppendLine("| # | Proyecto | Similitud | Mejor fragmento |");
            sb.AppendLine("|---:|---|---:|---|");
            var n = 0;
            foreach (var p in r.Resultado.Proyectos.Take(ResultadosEvaluados))
            {
                var f = p.Fragmentos.FirstOrDefault();
                var marca = c.Esperados.Contains(p.IdInv) ? " ✔" : "";
                var donde = f is null ? "" : f.Tipo == TipoChunk.Ficha ? "ficha del proyecto"
                    : $"{Celda(f.Seccion ?? "sin sección")}, pág. {f.PaginaInicio}";
                sb.AppendLine($"| {++n} | {p.IdInv}{marca}: {Celda(Recortar(p.Titulo, 70))} | {p.Similitud:0.000} | {donde} |");
            }
            if (n == 0) sb.AppendLine("| | (ningún proyecto supera el umbral) | | |");
        }
        return sb.ToString();
    }

    private static double Mrr(IEnumerable<ResultadoConsulta> rs)
    {
        var lista = rs.ToList();
        return lista.Count == 0 ? 0 : lista.Average(r => r.Rango is { } k ? 1.0 / k : 0);
    }

    private static string Pct(int n, int total) => total == 0 ? "-" : $"{n} ({100.0 * n / total:0}%)";
    private static string Recortar(string s, int max) => s.Length > max ? s[..(max - 1)] + "…" : s;
    private static string Celda(string s) => s.ReplaceLineEndings(" ").Replace("|", "\\|");
}

/// <summary>Archivo de consultas del piloto (piloto\consultas-piloto.json).</summary>
public sealed class ArchivoConsultas
{
    public string? Descripcion { get; set; }
    public List<ConsultaPiloto> Consultas { get; set; } = [];
}

public sealed class ConsultaPiloto
{
    public string Id { get; set; } = "";
    public string Caso { get; set; } = "";
    public string? Consulta { get; set; }
    public FiltrosPiloto? Filtros { get; set; }
    /// <summary>CU-05: buscar proyectos relacionados con este id_inv en lugar de una consulta.</summary>
    public int? RelacionadosDe { get; set; }
    public int[] Esperados { get; set; } = [];
    /// <summary>True si la consulta no tiene respuesta en el repositorio: se espera "sin evidencia".</summary>
    public bool SinEvidencia { get; set; }
}

public sealed class FiltrosPiloto
{
    public string? Carrera { get; set; }
    public int? AnioDesde { get; set; }
    public int? AnioHasta { get; set; }
    public string? Autor { get; set; }
    /// <summary>Usa como autor al director (o al primer integrante) de este proyecto, para no escribir nombres en el repositorio.</summary>
    public int? AutorDelProyecto { get; set; }
    public string? TipoProyecto { get; set; }
    public bool SoloConInforme { get; set; }

    public FiltrosBusqueda Resolver(IReadOnlyDictionary<int, Proyecto> proyectos)
    {
        var autor = Autor;
        if (AutorDelProyecto is { } id && proyectos.TryGetValue(id, out var p))
            autor = p.Director ?? p.Integrantes.FirstOrDefault();
        return new FiltrosBusqueda(Carrera, AnioDesde, AnioHasta, autor, TipoProyecto, SoloConInforme);
    }

    public string Describir()
    {
        var partes = new List<string>();
        if (Carrera is not null) partes.Add($"carrera contiene \"{Carrera}\"");
        if (AnioDesde is not null) partes.Add($"desde {AnioDesde}");
        if (AnioHasta is not null) partes.Add($"hasta {AnioHasta}");
        if (Autor is not null) partes.Add($"autor \"{Autor}\"");
        if (AutorDelProyecto is not null) partes.Add($"autor: un integrante del proyecto {AutorDelProyecto}");
        if (TipoProyecto is not null) partes.Add($"tipo \"{TipoProyecto}\"");
        if (SoloConInforme) partes.Add("solo con informe final");
        return string.Join(", ", partes);
    }
}
