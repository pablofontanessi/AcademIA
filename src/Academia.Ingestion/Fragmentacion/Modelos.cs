using Academia.Domain;

namespace Academia.Ingestion.Fragmentacion;

/// <summary>Fragmento listo para vectorizar (Paso 4) y guardar como <see cref="Chunk"/> (Paso 5).</summary>
/// <param name="Indice">Orden dentro del documento (0, 1, 2...). En las fichas, 0.</param>
/// <param name="Contexto">Encabezado: proyecto, año, carrera y seccion.</param>
/// <param name="Texto">Texto del fragmento, tal como se cita.</param>
/// <param name="Seccion">Seccion del informe, o null.</param>
/// <param name="PaginaInicio">Primera pagina del PDF (null en las fichas).</param>
/// <param name="PaginaFin">Ultima pagina del PDF (null en las fichas).</param>
/// <param name="Tokens">Tokens del texto (sin el contexto).</param>
public sealed record Fragmento(
    TipoChunk Tipo,
    int Indice,
    string Contexto,
    string Texto,
    string? Seccion,
    int? PaginaInicio,
    int? PaginaFin,
    int Tokens)
{
    /// <summary>Lo que recibe el modelo de embeddings: el contexto y luego el texto.</summary>
    public string TextoParaEmbedding => string.IsNullOrEmpty(Contexto) ? Texto : Contexto + "\n\n" + Texto;
}

/// <summary>Datos del proyecto que van en el encabezado de cada fragmento.</summary>
public sealed record ContextoDocumento(string TituloProyecto, int? Anio, IReadOnlyList<string> Carreras)
{
    public static ContextoDocumento Desde(Proyecto p) =>
        new(p.Titulo, p.FechaInicio?.Year ?? p.Convocatoria, p.Carreras);
}

/// <summary>Resultado de fragmentar un documento.</summary>
/// <param name="Fragmentos">Fragmentos que se indexan.</param>
/// <param name="Descartados">Fragmentos que se descartaron por ser ruido (tablas numericas, restos de indice).</param>
public sealed record DocumentoFragmentado(IReadOnlyList<Fragmento> Fragmentos, IReadOnlyList<string> Descartados);
