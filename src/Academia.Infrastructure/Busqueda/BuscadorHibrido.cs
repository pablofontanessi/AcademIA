using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Academia.Domain;
using Academia.Infrastructure.Persistencia;
using Academia.Ingestion.Embeddings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Academia.Infrastructure.Busqueda;

/// <summary>
/// Busqueda sobre el indice, tal como la va a usar el chat (Fase 2). Se construye aca para validar el indice en el
/// piloto (Paso 7).
/// <list type="number">
/// <item><b>Por significado:</b> vector de la consulta (BGE-M3) contra los fragmentos y las fichas (indice HNSW).</item>
/// <item><b>Por palabras:</b> las palabras de la consulta contra la columna <c>tsv</c> (espanol, sin tildes).</item>
/// <item><b>Fusion:</b> se combinan los dos rankings con Reciprocal Rank Fusion y se agrupa por proyecto.</item>
/// <item><b>Umbral:</b> los proyectos cuya similitud no llega a <see cref="OpcionesBusqueda.UmbralSimilitud"/> se
/// descartan; si no queda ninguno, el resultado es "sin evidencia".</item>
/// </list>
/// Solo se consideran los documentos en estado indexado y los proyectos vigentes.
/// </summary>
public sealed partial class BuscadorHibrido(AcademiaDbContext db, Func<IGeneradorEmbeddings> generador, IOptions<OpcionesBusqueda> opciones)
    : IBuscador
{
    private readonly OpcionesBusqueda _op = opciones.Value;

    /// <summary>Carga el modelo (unos segundos la primera vez), para que no cuente en el tiempo de la primera consulta.</summary>
    public void Preparar() => generador().Generar(["calentamiento"]);

    /// <summary>CU-01, CU-02 y CU-03: busqueda por consulta libre, con filtros opcionales.</summary>
    public async Task<ResultadoBusqueda> BuscarAsync(string consulta, FiltrosBusqueda? filtros, int maxProyectos, CancellationToken ct)
    {
        var cronometro = Stopwatch.StartNew();
        filtros ??= FiltrosBusqueda.Ninguno;
        var vector = generador().Generar([consulta], ct)[0];
        var palabras = PalabrasClave(consulta);

        var (condiciones, parametros) = Filtros(filtros);
        var sql = $"""
            WITH q AS (SELECT @vector::vector AS e),
            visibles AS (
                SELECT c.chunk_id, c.embedding, c.tsv
                FROM chunks c
                JOIN proyectos p ON p.id_inv = c.id_inv
                LEFT JOIN documentos d ON d.documento_id = c.documento_id
                WHERE p.vigente AND (c.tipo = 'ficha' OR d.estado = 'indexado'){condiciones}
            ),
            vec AS (
                SELECT v.chunk_id, row_number() OVER (ORDER BY v.embedding <=> q.e) AS rango
                FROM visibles v CROSS JOIN q
                ORDER BY v.embedding <=> q.e
                LIMIT @candidatos
            ),
            lex AS (
                SELECT v.chunk_id, row_number() OVER (ORDER BY ts_rank_cd(v.tsv, t.consulta) DESC) AS rango
                FROM visibles v, (SELECT to_tsquery('es_unaccent', @palabras) AS consulta) t
                WHERE @palabras <> '' AND v.tsv @@ t.consulta
                ORDER BY ts_rank_cd(v.tsv, t.consulta) DESC
                LIMIT @candidatos
            )
            SELECT c.chunk_id, c.tipo, c.id_inv, c.seccion, c.pagina_inicio, c.pagina_fin, c.texto,
                   1 - (c.embedding <=> q.e) AS similitud,
                   coalesce(1.0 / (@k + vec.rango), 0) + coalesce(1.0 / (@k + lex.rango), 0) AS puntaje,
                   d.ruta_publica, d.ruta_pdf_sitio, c.documento_id
            FROM vec FULL JOIN lex USING (chunk_id)
            JOIN chunks c USING (chunk_id)
            LEFT JOIN documentos d ON d.documento_id = c.documento_id
            CROSS JOIN q
            """;
        parametros.Add(new NpgsqlParameter("vector", TextoVector(vector)));
        parametros.Add(new NpgsqlParameter("palabras", string.Join(" | ", palabras)));
        parametros.Add(new NpgsqlParameter("candidatos", _op.Candidatos));
        parametros.Add(new NpgsqlParameter("k", _op.ConstanteRrf));

        var filas = await LeerAsync(sql, parametros, ct);
        return await ArmarAsync(filas, maxProyectos, _op.UmbralSimilitud, cronometro, ct);
    }

    /// <summary>
    /// CU-05: proyectos relacionados con uno dado. Usa el vector de la ficha del proyecto (titulo, resumen, carrera)
    /// contra los fragmentos y fichas de los demas proyectos.
    /// </summary>
    public async Task<ResultadoBusqueda> RelacionadosAsync(int idInv, int maxProyectos, CancellationToken ct)
    {
        var cronometro = Stopwatch.StartNew();
        const string sql = """
            WITH q AS (SELECT embedding AS e FROM chunks WHERE tipo = 'ficha' AND id_inv = @id)
            SELECT c.chunk_id, c.tipo, c.id_inv, c.seccion, c.pagina_inicio, c.pagina_fin, c.texto,
                   1 - (c.embedding <=> q.e) AS similitud,
                   1 - (c.embedding <=> q.e) AS puntaje,
                   d.ruta_publica, d.ruta_pdf_sitio, c.documento_id
            FROM chunks c
            CROSS JOIN q
            JOIN proyectos p ON p.id_inv = c.id_inv
            LEFT JOIN documentos d ON d.documento_id = c.documento_id
            WHERE p.vigente AND c.id_inv <> @id AND (c.tipo = 'ficha' OR d.estado = 'indexado')
            ORDER BY c.embedding <=> q.e
            LIMIT @candidatos
            """;
        var filas = await LeerAsync(sql, [new NpgsqlParameter("id", idInv), new NpgsqlParameter("candidatos", _op.Candidatos * 2)], ct);
        if (filas.Count == 0 && !await db.Chunks.AnyAsync(c => c.Tipo == TipoChunk.Ficha && c.IdInv == idInv, ct))
            throw new ProyectoNoEncontradoException(idInv);
        return await ArmarAsync(filas, maxProyectos, _op.UmbralRelacionados, cronometro, ct);
    }

    // ---------------------------------------------------------------- armado

    private sealed record Fila(long ChunkId, Guid? DocumentoId, TipoChunk Tipo, int IdInv, string? Seccion, int? PaginaInicio, int? PaginaFin, string Texto,
        float Similitud, double Puntaje, string? RutaPdf);

    private async Task<ResultadoBusqueda> ArmarAsync(List<Fila> filas, int maxProyectos, float umbral, Stopwatch cronometro, CancellationToken ct)
    {
        var ids = filas.Select(f => f.IdInv).Distinct().ToList();
        var proyectos = await db.Proyectos.AsNoTracking().Where(p => ids.Contains(p.IdInv)).ToDictionaryAsync(p => p.IdInv, ct);
        var conInforme = (await db.Documentos.AsNoTracking()
            .Where(d => ids.Contains(d.IdInv) && d.Estado == EstadoDocumento.Indexado)
            .Select(d => d.IdInv).Distinct().ToListAsync(ct)).ToHashSet();

        var encontrados = filas
            .GroupBy(f => f.IdInv)
            .Select(g =>
            {
                var p = proyectos[g.Key];
                // Primero los fragmentos de informes (son los que se citan); la ficha, si no hay otros o si es lo mas relevante.
                var fragmentos = g.OrderByDescending(f => f.Puntaje).ThenByDescending(f => f.Similitud)
                    .Take(_op.FragmentosPorProyecto)
                    .Select(f => new FragmentoEncontrado(f.ChunkId, f.DocumentoId, f.Tipo, f.Seccion, f.PaginaInicio, f.PaginaFin, f.Texto, f.Similitud,
                        f.RutaPdf is null ? null : EnlacesPdf.Construir(_op.UrlBaseSitio, f.RutaPdf, f.PaginaInicio)))
                    .ToList();
                return new ProyectoEncontrado(p.IdInv, p.Titulo, p.Carreras, p.Convocatoria ?? p.FechaInicio?.Year,
                    conInforme.Contains(p.IdInv), g.Max(f => f.Puntaje), g.Max(f => f.Similitud), fragmentos);
            })
            .OrderByDescending(p => p.Puntaje).ThenByDescending(p => p.Similitud)
            .ToList();

        var aceptados = encontrados.Where(p => p.Similitud >= umbral).Take(maxProyectos).ToList();
        var descartados = encontrados.Where(p => p.Similitud < umbral).Take(maxProyectos).ToList();
        var mejor = encontrados.Count == 0 ? 0 : encontrados.Max(p => p.Similitud);
        return new ResultadoBusqueda(aceptados, aceptados.Count == 0, mejor, descartados, cronometro.Elapsed);
    }

    private async Task<List<Fila>> LeerAsync(string sql, List<NpgsqlParameter> parametros, CancellationToken ct)
    {
        var conexion = (NpgsqlConnection)db.Database.GetDbConnection();
        var abrio = conexion.State != System.Data.ConnectionState.Open;
        if (abrio) await conexion.OpenAsync(ct);
        try
        {
            await using var tx = await conexion.BeginTransactionAsync(ct);
            // Con filtros, el indice HNSW sigue buscando hasta juntar suficientes resultados (pgvector 0.8).
            await using (var set = new NpgsqlCommand("SET LOCAL hnsw.ef_search = 200; SET LOCAL hnsw.iterative_scan = relaxed_order;", conexion, tx))
                await set.ExecuteNonQueryAsync(ct);

            await using var cmd = new NpgsqlCommand(sql, conexion, tx);
            cmd.Parameters.AddRange(parametros.ToArray());
            var filas = new List<Fila>();
            await using (var r = await cmd.ExecuteReaderAsync(ct))
            {
                while (await r.ReadAsync(ct))
                    filas.Add(new Fila(
                        r.GetInt64(0),
                        Nulo<Guid?>(r, 11),
                        r.GetString(1) == "ficha" ? TipoChunk.Ficha : TipoChunk.Fragmento,
                        r.GetInt32(2),
                        Nulo<string>(r, 3),
                        Nulo<int?>(r, 4),
                        Nulo<int?>(r, 5),
                        r.GetString(6),
                        Convert.ToSingle(r.GetValue(7), CultureInfo.InvariantCulture),
                        Convert.ToDouble(r.GetValue(8), CultureInfo.InvariantCulture),
                        Nulo<string>(r, 9) ?? Nulo<string>(r, 10)));
            }
            await tx.CommitAsync(ct);
            return filas;
        }
        finally
        {
            if (abrio) await conexion.CloseAsync();
        }
    }

    private static T? Nulo<T>(DbDataReader r, int i) => r.IsDBNull(i) ? default : (T)r.GetValue(i);

    // ---------------------------------------------------------------- filtros y consulta

    private static (string Condiciones, List<NpgsqlParameter> Parametros) Filtros(FiltrosBusqueda f)
    {
        var sb = new StringBuilder();
        var ps = new List<NpgsqlParameter>();
        if (!string.IsNullOrWhiteSpace(f.Carrera))
        {
            sb.Append(" AND unaccent(array_to_string(p.carreras, ' ')) ILIKE '%' || unaccent(@carrera) || '%'");
            ps.Add(new NpgsqlParameter("carrera", f.Carrera.Trim()));
        }
        if (!string.IsNullOrWhiteSpace(f.Autor))
        {
            sb.Append(" AND unaccent(coalesce(p.director, '') || ' ' || array_to_string(p.integrantes, ' ')) ILIKE '%' || unaccent(@autor) || '%'");
            ps.Add(new NpgsqlParameter("autor", f.Autor.Trim()));
        }
        if (!string.IsNullOrWhiteSpace(f.TipoProyecto))
        {
            sb.Append(" AND unaccent(coalesce(p.tipo_proyecto, '')) ILIKE '%' || unaccent(@tipo) || '%'");
            ps.Add(new NpgsqlParameter("tipo", f.TipoProyecto.Trim()));
        }
        const string anio = "coalesce(p.convocatoria, extract(year FROM p.fecha_inicio)::int)";
        if (f.AnioDesde is { } desde)
        {
            sb.Append($" AND {anio} >= @desde");
            ps.Add(new NpgsqlParameter("desde", desde));
        }
        if (f.AnioHasta is { } hasta)
        {
            sb.Append($" AND {anio} <= @hasta");
            ps.Add(new NpgsqlParameter("hasta", hasta));
        }
        if (f.SoloConInforme)
            sb.Append(" AND EXISTS (SELECT 1 FROM documentos x WHERE x.id_inv = p.id_inv AND x.estado = 'indexado')");
        return (sb.ToString(), ps);
    }

    /// <summary>
    /// Palabras para la busqueda por palabras: se sacan las que son de la forma de preguntar ("existe alguna
    /// investigacion sobre...") porque aparecen en casi todos los informes y no dicen nada del tema. Se combinan con O.
    /// </summary>
    public static IReadOnlyList<string> PalabrasClave(string consulta)
    {
        var texto = consulta.Normalize(NormalizationForm.FormD);
        var sinTildes = new string(texto.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray())
            .ToLowerInvariant();
        return Palabra().Matches(sinTildes).Select(m => m.Value)
            .Where(p => p.Length >= 3 && !Pregunta.Contains(p))
            .Distinct()
            .ToList();
    }

    private static readonly HashSet<string> Pregunta =
    [
        "existe", "existen", "hay", "habia", "alguna", "algunas", "algun", "alguno", "algunos", "investigacion", "investigaciones",
        "investigar", "trabajo", "trabajos", "proyecto", "proyectos", "tesis", "informe", "informes", "estudio", "estudios",
        "tema", "temas", "trate", "traten", "trata", "sobre", "acerca", "busco", "buscar", "quiero", "necesito", "informacion",
        "que", "cual", "cuales", "como", "donde", "cuando", "quien", "quienes", "para", "por", "con", "los", "las", "del",
        "una", "uno", "unos", "unas", "este", "esta", "estos", "estas", "ese", "esa", "hizo", "hicieron", "realizo", "realizado",
        "universidad", "ucse", "dar", "rafaela"
    ];

    [GeneratedRegex(@"\p{L}+|\d{4}")]
    private static partial Regex Palabra();

    private static string TextoVector(float[] v) =>
        "[" + string.Join(",", v.Select(x => x.ToString("R", CultureInfo.InvariantCulture))) + "]";
}
