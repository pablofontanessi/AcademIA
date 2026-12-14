using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Academia.Domain;
using Academia.Infrastructure.Busqueda;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Academia.Chat;

/// <summary>
/// Fase 3: el chat. Es un flujo fijo de recuperacion y generacion (RAG), no un agente que decide solo que hacer: asi
/// funciona igual con un modelo local chico y con uno en la nube, y cada respuesta usa una sola llamada al modelo.
/// <list type="number">
/// <item>Busca en el indice con la busqueda hibrida (Fase 2). En una pregunta de seguimiento ("¿y quien la dirige?")
/// suma la pregunta anterior a la busqueda.</item>
/// <item>Si ningun proyecto supera el umbral, responde que no hay evidencia, sin llamar al modelo (CU-01, CU-03).</item>
/// <item>Si hay, le pasa al modelo los mejores fragmentos numerados y le pide responder citando [n].</item>
/// <item>Devuelve la respuesta con las fuentes (proyecto, seccion, pagina y enlace al PDF) y marca cuales cito.</item>
/// </list>
/// Tambien resume un proyecto a partir de las secciones de su informe final (CU-04).
/// </summary>
public sealed partial class AsistenteInvestigaciones(
    IBuscador buscador,
    IConsultasIndice consultas,
    IModeloLenguaje modelo,
    IOptions<OpcionesChat> opciones,
    ILogger<AsistenteInvestigaciones> log)
{
    private readonly OpcionesChat _op = opciones.Value;

    public async Task<RespuestaChat> PreguntarAsync(string pregunta, IReadOnlyList<MensajeChat>? historial, FiltrosBusqueda? filtros,
        CancellationToken ct)
    {
        pregunta = pregunta.Trim();
        var previos = (historial ?? [])
            .Where(m => !string.IsNullOrWhiteSpace(m.Texto))
            .TakeLast(Math.Max(0, _op.MaxHistorial))
            .ToList();

        var consulta = ConsultaDeBusqueda(pregunta, previos);
        var cronometro = Stopwatch.StartNew();
        var resultado = await buscador.BuscarAsync(consulta, filtros, _op.MaxFragmentos, ct);
        var msBusqueda = (int)cronometro.ElapsedMilliseconds;

        if (resultado.SinEvidencia)
            return new RespuestaChat(Indicaciones.SinEvidencia, true, [], consulta, modelo.Proveedor, modelo.Modelo, 0, 0, msBusqueda, 0);

        var fuentes = ElegirFuentes(resultado.Proyectos, _op.MaxFragmentos);
        var mensajes = previos
            .Select(m => m.Rol == MensajeChat.Asistente ? m with { Texto = QuitarCitas(m.Texto) } : m)
            .Append(new MensajeChat(MensajeChat.Usuario, ArmarMensaje(pregunta, fuentes)))
            .ToList();

        cronometro.Restart();
        var r = await modelo.GenerarAsync(Indicaciones.Pregunta, mensajes, _op.MaxTokensRespuesta, ct);
        var msModelo = (int)cronometro.ElapsedMilliseconds;
        log.LogInformation("Chat ({Proveedor} {Modelo}): {Fuentes} fuentes, {Entrada}+{Salida} tokens, busqueda {Busqueda} ms, modelo {Ms} ms.",
            modelo.Proveedor, modelo.Modelo, fuentes.Count, r.TokensEntrada, r.TokensSalida, msBusqueda, msModelo);

        var texto = r.Rechazada || string.IsNullOrWhiteSpace(r.Texto)
            ? "No pude generar una respuesta para esa consulta. Probá reformularla."
            : QuitarCitasInvalidas(r.Texto, fuentes.Count);
        var citadas = Citas(texto);
        return new RespuestaChat(texto, false,
            fuentes.Select(f => f.Fuente with { Citada = citadas.Contains(f.Fuente.Numero) }).ToList(),
            consulta, modelo.Proveedor, modelo.Modelo, r.TokensEntrada, r.TokensSalida, msBusqueda, msModelo);
    }

    /// <summary>CU-04: resumen de un proyecto a partir de su informe final (o de la ficha, si no tiene). Null si no existe.</summary>
    public async Task<ResumenProyecto?> ResumirAsync(int idInv, CancellationToken ct)
    {
        var p = await consultas.ProyectoAsync(idInv, ct);
        if (p is null) return null;

        string texto;
        string basadoEn;
        var paginas = new List<PaginaUsada>();
        var informe = p.Informes.LastOrDefault();
        if (informe is null)
        {
            if (string.IsNullOrWhiteSpace(p.Resumen))
                return new ResumenProyecto(p.IdInv, p.Titulo, "El proyecto no tiene informe final ni resumen cargado en el sistema.",
                    "ficha del proyecto", [], modelo.Proveedor, modelo.Modelo, 0, 0, 0);
            texto = "Resumen cargado en la ficha del proyecto:\n" + p.Resumen;
            basadoEn = "ficha del proyecto (todavía no tiene informe final)";
        }
        else
        {
            var elegidas = ElegirPaginas(informe);
            var porPagina = Math.Max(500, _op.MaxCaracteresResumen / Math.Max(1, elegidas.Count));
            var sb = new StringBuilder();
            foreach (var (pagina, rotulo) in elegidas)
            {
                var leida = await consultas.PaginasAsync(informe.DocumentoId, pagina, pagina, ct);
                var contenido = leida?.Paginas.FirstOrDefault();
                if (contenido is null || string.IsNullOrWhiteSpace(contenido.Texto)) continue;
                sb.AppendLine($"=== {rotulo} (página {pagina}) ===").AppendLine(Recortar(contenido.Texto, porPagina)).AppendLine();
                paginas.Add(new PaginaUsada(pagina, rotulo, contenido.Enlace));
            }
            texto = sb.ToString();
            basadoEn = "informe final";
        }

        var mensaje = $"Proyecto: {p.Titulo}\nEstado: {p.Estado}\n\nTexto:\n{texto}";
        var cronometro = Stopwatch.StartNew();
        var r = await modelo.GenerarAsync(Indicaciones.Resumen, [new MensajeChat(MensajeChat.Usuario, mensaje)], _op.MaxTokensRespuesta, ct);
        var resumen = r.Rechazada || string.IsNullOrWhiteSpace(r.Texto) ? "No pude generar el resumen." : r.Texto.Trim();
        return new ResumenProyecto(p.IdInv, p.Titulo, resumen, basadoEn, paginas, modelo.Proveedor, modelo.Modelo,
            r.TokensEntrada, r.TokensSalida, (int)cronometro.ElapsedMilliseconds);
    }

    // ---------------------------------------------------------------- pregunta

    /// <summary>
    /// En una pregunta de seguimiento ("¿y quien la dirigio?", "¿que metodologia uso ese proyecto?") la busqueda sola no
    /// sabe de que se habla: se le suma la pregunta anterior del usuario.
    /// </summary>
    public static string ConsultaDeBusqueda(string pregunta, IReadOnlyList<MensajeChat> previos)
    {
        var anterior = previos.LastOrDefault(m => m.Rol == MensajeChat.Usuario)?.Texto.Trim();
        if (string.IsNullOrEmpty(anterior)) return pregunta;
        var palabras = Palabras().Matches(SinTildes(pregunta).ToLowerInvariant()).Select(m => m.Value).ToList();
        var esSeguimiento = palabras.Count <= 4
                            || palabras.FirstOrDefault() == "y"
                            || palabras.Any(Referencias.Contains);
        return esSeguimiento ? $"{anterior} {pregunta}" : pregunta;
    }

    private static readonly HashSet<string> Referencias =
        ["ese", "esa", "eso", "esos", "esas", "este", "esta", "esto", "estos", "estas", "dicho", "dicha", "mismo", "misma",
         "anterior", "aquel", "aquella", "ultimo", "ultima", "primero", "primera", "segundo", "segunda"];

    /// <summary>
    /// Elige las fuentes: el mejor fragmento de cada proyecto en orden de relevancia y, si sobra lugar, el segundo de cada
    /// uno, y asi; el modelo ve varios proyectos y no solo uno. Despues las agrupa por proyecto (numeradas seguidas), para
    /// que el modelo vea cada proyecto una sola vez y no lo nombre dos veces.
    /// </summary>
    /// <returns>Cada fuente con el encabezado de su proyecto y su texto (seccion, pagina y fragmento).</returns>
    public static List<(FuenteChat Fuente, string Proyecto, string Texto)> ElegirFuentes(IReadOnlyList<ProyectoEncontrado> proyectos, int maximo)
    {
        var elegidos = new List<(int Orden, int Vuelta, ProyectoEncontrado P, FragmentoEncontrado F)>();
        var maxPorProyecto = proyectos.Count == 0 ? 0 : proyectos.Max(p => p.Fragmentos.Count);
        for (var vuelta = 0; vuelta < maxPorProyecto && elegidos.Count < maximo; vuelta++)
            for (var orden = 0; orden < proyectos.Count && elegidos.Count < maximo; orden++)
                if (vuelta < proyectos[orden].Fragmentos.Count)
                    elegidos.Add((orden, vuelta, proyectos[orden], proyectos[orden].Fragmentos[vuelta]));

        return elegidos.OrderBy(e => e.Orden).ThenBy(e => e.Vuelta)
            .Select((e, i) =>
            {
                var p = e.P;
                var f = e.F;
                var datos = string.Join(", ", new[] { p.Anio?.ToString(CultureInfo.InvariantCulture) }.Concat(p.Carreras).Where(x => !string.IsNullOrEmpty(x)));
                var proyecto = $"Proyecto: {p.Titulo} ({datos}; {(p.TieneInforme ? "con informe final" : "sin informe final")})";
                var texto = (f.Tipo == TipoChunk.Ficha ? "Ficha del proyecto" : $"Sección: {f.Seccion ?? "sin título"} (página {f.PaginaInicio})")
                            + "\n" + f.Texto;
                return (new FuenteChat(i + 1, f.ChunkId, p.IdInv, p.Titulo, p.Anio, f.Seccion, f.PaginaInicio, f.Enlace, false), proyecto, texto);
            })
            .ToList();
    }

    private string ArmarMensaje(string pregunta, List<(FuenteChat Fuente, string Proyecto, string Texto)> fuentes)
    {
        var sb = new StringBuilder("Fuentes, agrupadas por proyecto:\n");
        string? anterior = null;
        foreach (var (f, proyecto, texto) in fuentes)
        {
            if (proyecto != anterior) sb.AppendLine().AppendLine(proyecto);
            anterior = proyecto;
            sb.Append('[').Append(f.Numero).Append("] ").AppendLine(Recortar(texto, _op.MaxCaracteresPorFragmento));
        }
        sb.AppendLine().Append("Pregunta: ").Append(pregunta);
        return sb.ToString();
    }
    /// <summary>Numeros citados como [n] o [n][m] o [n, m].</summary>
    public static HashSet<int> Citas(string texto) =>
        Cita().Matches(texto)
            .SelectMany(m => m.Groups[1].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Select(s => int.TryParse(s, out var n) ? n : 0)
            .Where(n => n > 0)
            .ToHashSet();

    /// <summary>Un modelo chico puede citar [7] habiendo 5 fuentes: esas citas se quitan para no mostrar enlaces que no existen.</summary>
    public static string QuitarCitasInvalidas(string texto, int cantidad) =>
        Cita().Replace(texto, m =>
        {
            var validos = m.Groups[1].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(s => int.TryParse(s, out var n) && n >= 1 && n <= cantidad).ToList();
            return validos.Count == 0 ? "" : "[" + string.Join(", ", validos) + "]";
        }).Replace(" .", ".").Trim();

    /// <summary>Las respuestas anteriores van sin numeros de cita: se refieren a fuentes que ya no estan.</summary>
    private static string QuitarCitas(string texto) => Cita().Replace(texto, "");

    // ---------------------------------------------------------------- resumen

    private static readonly (string Rotulo, Regex Patron)[] Categorias =
    [
        ("Resumen", new Regex(@"resumen|abstract|sintesis", RegexOptions.IgnoreCase)),
        ("Objetivos", new Regex(@"objetiv", RegexOptions.IgnoreCase)),
        ("Metodología", new Regex(@"metodolog|metodo|diseno de (la )?investigacion", RegexOptions.IgnoreCase)),
        ("Resultados", new Regex(@"resultado|hallazgo|analisis de (la )?informacion|discusion", RegexOptions.IgnoreCase)),
        ("Conclusiones", new Regex(@"conclusi|consideraciones finales|reflexiones finales", RegexOptions.IgnoreCase)),
    ];

    /// <summary>
    /// Una pagina por parte del informe (resumen, objetivos, metodologia, resultados, conclusiones), segun las secciones
    /// detectadas en el Paso 2. Si no se detecto ninguna, las primeras paginas.
    /// </summary>
    public static List<(int Pagina, string Rotulo)> ElegirPaginas(InformeProyecto informe)
    {
        var elegidas = new List<(int, string)>();
        foreach (var (rotulo, patron) in Categorias)
        {
            var seccion = informe.Secciones.FirstOrDefault(s => patron.IsMatch(SinTildes(s.Titulo)));
            if (seccion is not null && elegidas.All(e => e.Item1 != seccion.Pagina)) elegidas.Add((seccion.Pagina, rotulo));
        }
        if (elegidas.Count > 0) return elegidas;
        var total = informe.TotalPaginas ?? 3;
        return Enumerable.Range(1, Math.Min(3, total)).Select(n => (n, $"Página {n}")).ToList();
    }

    // ---------------------------------------------------------------- auxiliares

    private static string Recortar(string s, int max)
    {
        if (s.Length <= max) return s;
        var corte = s.LastIndexOf(' ', max);
        return s[..(corte > max / 2 ? corte : max)] + "…";
    }

    private static string SinTildes(string s) =>
        new(s.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());

    [GeneratedRegex(@"\[(\d+(?:\s*,\s*\d+)*)\]")]
    private static partial Regex Cita();

    [GeneratedRegex(@"\p{L}+")]
    private static partial Regex Palabras();
}
