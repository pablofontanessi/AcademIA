using System.Globalization;
using System.Text;
using Academia.Domain;

namespace Academia.Ingestion.Reportes;

/// <summary>
/// Paso 6: arma los reportes en Markdown (se leen en cualquier editor y se ven con formato en VS Code o GitHub).
/// <list type="bullet">
/// <item><see cref="DeCorrida"/>: lo que hizo una corrida, archivo por archivo, y como quedo el indice.</item>
/// <item><see cref="DeEstado"/>: el estado del indice y las ultimas corridas (modo --reporte).</item>
/// </list>
/// Las fechas se guardan en UTC y se muestran en la hora local de la PC.
/// </summary>
public static class Reporte
{
    private static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-AR");

    public static string DeCorrida(Corrida c, EstadoIndice? indice, TimeZoneInfo zona)
    {
        var sb = new StringBuilder();
        var numero = c.CorridaId > 0 ? $" {c.CorridaId}" : "";
        sb.AppendLine($"# Corrida{numero} de la ingesta: {Fecha(c.Inicio, zona)}");
        sb.AppendLine();
        sb.AppendLine($"**Estado:** {Nombre(c.Estado)} · **Modo:** {Nombre(c.Modo)} · **Duración:** {Duracion(c)}");
        if (!string.IsNullOrWhiteSpace(c.Mensaje))
        {
            sb.AppendLine();
            sb.AppendLine($"> {Celda(c.Mensaje)}");
        }

        sb.AppendLine();
        sb.AppendLine("## Resumen");
        sb.AppendLine();
        sb.AppendLine("| | Cantidad |");
        sb.AppendLine("|---|---:|");
        Fila(sb, "Informes finales en el sistema", c.Candidatos);
        Fila(sb, "Nuevos", c.Nuevos);
        Fila(sb, "Modificados (reemplazan a la versión anterior)", c.Modificados);
        Fila(sb, "Reactivados", c.Reactivados);
        Fila(sb, "Sin cambios", c.SinCambios);
        Fila(sb, "Duplicados (mismo contenido que otro)", c.Duplicados);
        Fila(sb, "Dados de baja", c.Bajas);
        Fila(sb, "En uso (se reintentan)", c.EnUso);
        Fila(sb, "Ignorados (.doc/.docx)", c.Ignorados);
        Fila(sb, "**Indexados**", c.Indexados);
        Fila(sb, "Fichas de proyecto actualizadas", c.Fichas);
        Fila(sb, "**Con error**", c.Errores);

        sb.AppendLine();
        sb.AppendLine("## Novedades");
        sb.AppendLine();
        if (c.Detalles.Count == 0)
        {
            sb.AppendLine("Ningún archivo cambió.");
        }
        else
        {
            sb.AppendLine("| Actividad | Archivo | Resultado | Detalle |");
            sb.AppendLine("|---:|---|---|---|");
            foreach (var d in c.Detalles.OrderBy(d => d.IdAct).ThenBy(d => d.Fecha))
                sb.AppendLine($"| {d.IdAct} | {Celda(d.NombreArchivo)} | {Nombre(d.Resultado)} | {Celda(d.Motivo)} |");
        }

        if (indice is not null) AgregarIndice(sb, indice, zona);
        return sb.ToString();
    }

    public static string DeEstado(EstadoIndice indice, DateTime ahoraUtc, TimeZoneInfo zona)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Estado del índice de AcademIA: {Fecha(ahoraUtc, zona)}");
        AgregarIndice(sb, indice, zona);

        sb.AppendLine();
        sb.AppendLine("## Últimas corridas");
        sb.AppendLine();
        if (indice.UltimasCorridas.Count == 0)
        {
            sb.AppendLine("Todavía no hay corridas registradas.");
            return sb.ToString();
        }
        sb.AppendLine("| Corrida | Inicio | Modo | Estado | Duración | Nuevos | Modificados | Bajas | Indexados | Fichas | Errores |");
        sb.AppendLine("|---:|---|---|---|---:|---:|---:|---:|---:|---:|---:|");
        foreach (var c in indice.UltimasCorridas)
            sb.AppendLine($"| {c.CorridaId} | {Fecha(c.Inicio, zona)} | {Nombre(c.Modo)} | {Nombre(c.Estado)} | {Duracion(c)} | " +
                          $"{c.Nuevos} | {c.Modificados} | {c.Bajas} | {c.Indexados} | {c.Fichas} | {c.Errores} |");
        return sb.ToString();
    }

    private static void AgregarIndice(StringBuilder sb, EstadoIndice e, TimeZoneInfo zona)
    {
        sb.AppendLine();
        sb.AppendLine("## Estado del índice");
        sb.AppendLine();
        sb.AppendLine("| Documentos | Cantidad |");
        sb.AppendLine("|---|---:|");
        Fila(sb, "**Indexados (consultables)**", e.Cantidad(EstadoDocumento.Indexado));
        Fila(sb, "Pendientes", e.Cantidad(EstadoDocumento.Pendiente));
        Fila(sb, "Con error", e.Cantidad(EstadoDocumento.Error));
        Fila(sb, "Duplicados", e.Cantidad(EstadoDocumento.Duplicado));
        Fila(sb, "Dados de baja", e.Cantidad(EstadoDocumento.Baja));
        sb.AppendLine();
        sb.AppendLine($"Páginas: {N(e.Paginas)} · Fragmentos: {N(e.Fragmentos)} · Fichas: {N(e.Fichas)} · " +
                      $"Proyectos: {N(e.ProyectosVigentes)} ({N(e.ProyectosConInforme)} con informe final)");
        if (e.ChunksSinVector > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"> **Atención:** {N(e.ChunksSinVector)} fragmentos o fichas no tienen vector y no aparecen en las búsquedas. " +
                          "Correr el ingestor con `--reindexar`.");
        }

        sb.AppendLine();
        sb.AppendLine("## Documentos que requieren atención");
        sb.AppendLine();
        if (e.RequierenAtencion.Count == 0)
        {
            sb.AppendLine("Ninguno.");
            return;
        }
        sb.AppendLine("| Actividad | Proyecto | Archivo | Estado | Motivo | Desde |");
        sb.AppendLine("|---:|---|---|---|---|---|");
        foreach (var d in e.RequierenAtencion)
            sb.AppendLine($"| {d.IdAct} | {d.IdInv}: {Celda(Recortar(d.TituloProyecto, 60))} | {Celda(d.NombreArchivo)} | " +
                          $"{Nombre(d.Estado)} | {Celda(d.Motivo)} | {Fecha(d.FechaActualizacion, zona)} |");
    }

    // ---------------------------------------------------------------- formato

    public static string Nombre(ResultadoArchivo r) => r switch
    {
        ResultadoArchivo.Nuevo => "nuevo",
        ResultadoArchivo.Modificado => "modificado",
        ResultadoArchivo.Reactivado => "reactivado",
        ResultadoArchivo.SinCambios => "sin cambios",
        ResultadoArchivo.Duplicado => "duplicado",
        ResultadoArchivo.Baja => "baja",
        ResultadoArchivo.EnUso => "en uso",
        ResultadoArchivo.Ignorado => "ignorado",
        ResultadoArchivo.Error => "**error**",
        ResultadoArchivo.Indexado => "indexado",
        _ => r.ToString()
    };

    private static string Nombre(EstadoDocumento e) => e == EstadoDocumento.Error ? "**error**" : e.ToString().ToLowerInvariant();

    private static string Nombre(EstadoCorrida e) => e switch
    {
        EstadoCorrida.Ok => "OK",
        EstadoCorrida.ConErrores => "con errores",
        EstadoCorrida.Fallida => "**fallida**",
        _ => e.ToString()
    };

    private static string Nombre(ModoCorrida m) => m == ModoCorrida.Vigilancia ? "vigilancia" : "manual";

    private static string Fecha(DateTime utc, TimeZoneInfo zona) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zona).ToString("dd/MM/yyyy HH:mm", Es);

    private static string Duracion(Corrida c)
    {
        if (c.Fin is not { } fin) return "-";
        var t = fin - c.Inicio;
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes} min"
            : t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes} min {t.Seconds} s"
            : $"{Math.Max(0, (int)Math.Round(t.TotalSeconds))} s";
    }

    private static void Fila(StringBuilder sb, string rotulo, int cantidad) => sb.AppendLine($"| {rotulo} | {N(cantidad)} |");

    private static string N(int n) => n.ToString("N0", Es);

    private static string? Recortar(string? s, int max) => s is { Length: > 0 } && s.Length > max ? s[..(max - 1)] + "…" : s;

    /// <summary>Texto seguro dentro de una celda de tabla Markdown: sin saltos de linea ni barras verticales.</summary>
    private static string Celda(string? s) =>
        string.IsNullOrWhiteSpace(s) ? "" : s.ReplaceLineEndings(" ").Replace("|", "\\|").Trim();
}
