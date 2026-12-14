namespace Academia.Domain;

/// <summary>Estado de un documento dentro del indice.</summary>
public enum EstadoDocumento
{
    /// <summary>Copiado y registrado; listo para parsing, chunking e indexacion (pasos 2 a 5).</summary>
    Pendiente,
    /// <summary>Paginas y chunks con embeddings cargados. Es el unico estado consultable por el chat.</summary>
    Indexado,
    /// <summary>
    /// Fallo en algun paso; ver <see cref="Documento.Motivo"/>. Se reintenta en la proxima corrida, salvo los errores
    /// del contenido del PDF (<see cref="Documento.ErrorIndexacion"/>), que esperan a que el archivo cambie.
    /// </summary>
    Error,
    /// <summary>Mismo contenido (hash) que otro documento; no se indexa dos veces.</summary>
    Duplicado,
    /// <summary>La actividad ya no existe o dejo de ser indexable; sus paginas y chunks se borraron.</summary>
    Baja
}

/// <summary>Resultado de procesar una actividad en una corrida.</summary>
public enum ResultadoArchivo
{
    Nuevo,
    Modificado,
    Reactivado,
    SinCambios,
    Duplicado,
    Baja,
    /// <summary>El archivo se esta escribiendo; se reintenta en la proxima corrida.</summary>
    EnUso,
    /// <summary>Extension no soportada en el piloto (.doc/.docx).</summary>
    Ignorado,
    Error,
    /// <summary>Paginas, fragmentos y vectores guardados (Paso 5): el documento ya es consultable.</summary>
    Indexado
}

public enum EstadoCorrida
{
    Ok,
    ConErrores,
    Fallida
}

public enum ModoCorrida
{
    Manual,
    Vigilancia
}

/// <summary>Que representa un chunk del indice.</summary>
public enum TipoChunk
{
    /// <summary>Fragmento del texto de un informe final (tiene documento y paginas).</summary>
    Fragmento,
    /// <summary>Ficha del proyecto armada con los metadatos de MySQL (una por proyecto, sin documento).</summary>
    Ficha
}
