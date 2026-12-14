namespace Academia.Domain;

/// <summary>
/// Un archivo indexable: hoy, el PDF de una actividad FINALIZACION (informe final).
/// Se identifica por la actividad de MySQL (<see cref="IdAct"/>), no por el nombre ni por el hash:
/// un mismo contenido puede estar subido con nombres distintos y un mismo nombre puede reutilizarse.
/// </summary>
public class Documento
{
    public Guid DocumentoId { get; set; }

    /// <summary>Mismo id que <c>actividades.id_act</c>. Unico.</summary>
    public int IdAct { get; set; }
    public int IdInv { get; set; }
    public Proyecto? Proyecto { get; set; }

    public string TipoActividad { get; set; } = "";
    public DateOnly? FechaActividad { get; set; }

    /// <summary>
    /// Ruta tal como figura en <c>actividades.ruta_pdf</c> (ej. <c>/pdf/informe.pdf</c>).
    /// El enlace publico se arma en la Fase 2/3 como UrlBaseSitio + RutaPdfSitio + "#page=N".
    /// </summary>
    public string RutaPdfSitio { get; set; } = "";
    public string NombreArchivo { get; set; } = "";

    /// <summary>
    /// Ruta real del archivo dentro del sitio (ej. <c>/pdf/Formulario INICIACIÃ“N.pdf</c>). Puede diferir de
    /// <see cref="RutaPdfSitio"/> cuando el nombre en disco tiene otra codificacion. Es la que se usa para el enlace:
    /// ver <see cref="EnlacesPdf"/>.
    /// </summary>
    public string? RutaPublica { get; set; }

    /// <summary>Ruta de la copia interna que usan los pasos de procesamiento. Null si no hay copia (duplicado, baja, error).</summary>
    public string? RutaCopia { get; set; }

    /// <summary>Tamano y fecha del original, para detectar cambios sin recalcular el hash en cada corrida.</summary>
    public long TamanoBytes { get; set; }
    /// <summary>Fecha de modificacion del PDF del sitio (UTC). Null si nunca se pudo leer el archivo.</summary>
    public DateTime? FechaModificacionOrigen { get; set; }
    public string HashSha256 { get; set; } = "";

    /// <summary>Sube cada vez que cambia el contenido del PDF.</summary>
    public int Version { get; set; } = 1;
    public EstadoDocumento Estado { get; set; } = EstadoDocumento.Pendiente;
    /// <summary>Motivo del error o de la baja; para duplicados, aclaracion legible.</summary>
    public string? Motivo { get; set; }
    public Guid? DuplicadoDe { get; set; }

    /// <summary>
    /// True si el error es del contenido del PDF (sin texto, dañado, sin fragmentos utiles), detectado al indexarlo
    /// (Paso 5). Ese error no se reintenta en cada corrida: solo si el archivo cambia o se corre con --reindexar.
    /// Los errores de otro tipo (archivo no encontrado) se reintentan siempre.
    /// </summary>
    public bool ErrorIndexacion { get; set; }

    // Completados por los pasos 2 a 5.
    public string? Idioma { get; set; }
    public int? TotalPaginas { get; set; }
    public int? TotalChunks { get; set; }
    public string? ModeloEmbedding { get; set; }
    public DateTime? FechaIndexacion { get; set; }

    public DateTime FechaAlta { get; set; }
    public DateTime FechaActualizacion { get; set; }

    public List<Pagina> Paginas { get; set; } = [];
    public List<Chunk> Chunks { get; set; } = [];

    /// <summary>Activo = cuenta para detectar duplicados y para la corrida (no esta dado de baja ni es duplicado).</summary>
    public bool TieneContenidoPropio => Estado is EstadoDocumento.Pendiente or EstadoDocumento.Indexado;
}
