namespace Academia.Domain;

/// <summary>Registro de una ejecucion del ingestor.</summary>
public class Corrida
{
    public long CorridaId { get; set; }
    public DateTime Inicio { get; set; }
    public DateTime? Fin { get; set; }
    public ModoCorrida Modo { get; set; }
    public EstadoCorrida Estado { get; set; }
    public int Candidatos { get; set; }
    public int Nuevos { get; set; }
    public int Modificados { get; set; }
    public int Reactivados { get; set; }
    public int SinCambios { get; set; }
    public int Duplicados { get; set; }
    public int Bajas { get; set; }
    public int EnUso { get; set; }
    public int Ignorados { get; set; }
    public int Errores { get; set; }
    /// <summary>Documentos indexados en la corrida (Paso 5).</summary>
    public int Indexados { get; set; }
    /// <summary>Fichas de proyecto creadas, actualizadas o borradas en la corrida.</summary>
    public int Fichas { get; set; }
    public string? Mensaje { get; set; }

    public List<CorridaDetalle> Detalles { get; set; } = [];

    public void Contar(ResultadoArchivo resultado)
    {
        switch (resultado)
        {
            case ResultadoArchivo.Nuevo: Nuevos++; break;
            case ResultadoArchivo.Modificado: Modificados++; break;
            case ResultadoArchivo.Reactivado: Reactivados++; break;
            case ResultadoArchivo.SinCambios: SinCambios++; break;
            case ResultadoArchivo.Duplicado: Duplicados++; break;
            case ResultadoArchivo.Baja: Bajas++; break;
            case ResultadoArchivo.EnUso: EnUso++; break;
            case ResultadoArchivo.Ignorado: Ignorados++; break;
            case ResultadoArchivo.Error: Errores++; break;
            case ResultadoArchivo.Indexado: Indexados++; break;
        }
    }

    /// <summary>
    /// True si la corrida cambio algo en el indice o encontro un error distinto al ya registrado.
    /// En modo vigilancia solo se guardan las corridas con novedades. No se persiste.
    /// </summary>
    public bool TieneNovedades { get; set; }
}

/// <summary>Resultado de una actividad dentro de una corrida (solo se guardan las novedades).</summary>
public class CorridaDetalle
{
    public long Id { get; set; }
    public long CorridaId { get; set; }
    public int IdAct { get; set; }
    public Guid? DocumentoId { get; set; }
    public string? NombreArchivo { get; set; }
    public ResultadoArchivo Resultado { get; set; }
    public string? Motivo { get; set; }
    public DateTime Fecha { get; set; }
}
