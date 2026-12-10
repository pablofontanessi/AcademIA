namespace Academia.Domain;

/// <summary>
/// Proyecto de investigacion. Copia de los metadatos de la tabla MySQL <c>investigaciones</c>
/// (y de <c>programas</c>, <c>equipos</c>, <c>palabras_claves</c>), que es la fuente de verdad.
/// Se sincroniza en cada corrida para poder filtrar en la Fase 2 sin consultar MySQL.
/// No se copian datos de contacto (telefonos, mails, domicilios).
/// </summary>
public class Proyecto
{
    /// <summary>Mismo id que <c>investigaciones.id_inv</c>.</summary>
    public int IdInv { get; set; }
    public string Titulo { get; set; } = "";
    public string? TipoProyecto { get; set; }
    public int[] CodigosCarrera { get; set; } = [];
    public string[] Carreras { get; set; } = [];
    public string? Director { get; set; }
    public string[] Integrantes { get; set; } = [];
    public string[] PalabrasClave { get; set; } = [];
    public DateOnly? FechaInicio { get; set; }
    public DateOnly? FechaFin { get; set; }
    public int? Convocatoria { get; set; }
    public string? Resumen { get; set; }
    public string? EnlaceWeb { get; set; }
    /// <summary>False si el proyecto ya no existe en MySQL pero se conserva por tener documentos historicos.</summary>
    public bool Vigente { get; set; } = true;
    public DateTime FechaSincronizacion { get; set; }

    public List<Documento> Documentos { get; set; } = [];

    /// <summary>Copia los metadatos de otro proyecto (el leido de MySQL). Devuelve true si algo cambio.</summary>
    public bool ActualizarDesde(Proyecto origen)
    {
        var cambio =
            Titulo != origen.Titulo ||
            TipoProyecto != origen.TipoProyecto ||
            !CodigosCarrera.SequenceEqual(origen.CodigosCarrera) ||
            !Carreras.SequenceEqual(origen.Carreras) ||
            Director != origen.Director ||
            !Integrantes.SequenceEqual(origen.Integrantes) ||
            !PalabrasClave.SequenceEqual(origen.PalabrasClave) ||
            FechaInicio != origen.FechaInicio ||
            FechaFin != origen.FechaFin ||
            Convocatoria != origen.Convocatoria ||
            Resumen != origen.Resumen ||
            EnlaceWeb != origen.EnlaceWeb ||
            !Vigente;

        if (!cambio) return false;

        Titulo = origen.Titulo;
        TipoProyecto = origen.TipoProyecto;
        CodigosCarrera = origen.CodigosCarrera;
        Carreras = origen.Carreras;
        Director = origen.Director;
        Integrantes = origen.Integrantes;
        PalabrasClave = origen.PalabrasClave;
        FechaInicio = origen.FechaInicio;
        FechaFin = origen.FechaFin;
        Convocatoria = origen.Convocatoria;
        Resumen = origen.Resumen;
        EnlaceWeb = origen.EnlaceWeb;
        Vigente = true;
        return true;
    }
}
