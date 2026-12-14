using System.Text;

namespace Academia.Ingestion.Reportes;

/// <summary>
/// Guarda los reportes en <c>CarpetaDatos\reportes</c>:
/// <list type="bullet">
/// <item><c>corrida-AAAAMMDD-HHMMSS.md</c>: uno por corrida con novedades (y por cada corrida manual).</item>
/// <item><c>ultima-corrida.md</c>: copia del ultimo, para tenerlo siempre a mano.</item>
/// <item><c>estado-indice.md</c>: lo genera el modo --reporte.</item>
/// </list>
/// Conserva los ultimos <see cref="MaximoReportes"/> reportes de corrida.
/// </summary>
public sealed class EscritorReportes(string carpeta)
{
    public const int MaximoReportes = 200;
    public const string ArchivoUltimaCorrida = "ultima-corrida.md";
    public const string ArchivoEstado = "estado-indice.md";

    public string Carpeta => carpeta;

    public string EscribirCorrida(DateTime inicioLocal, string contenido)
    {
        Directory.CreateDirectory(carpeta);
        var ruta = Path.Combine(carpeta, $"corrida-{inicioLocal:yyyyMMdd-HHmmss}.md");
        File.WriteAllText(ruta, contenido, Utf8);
        File.WriteAllText(Path.Combine(carpeta, ArchivoUltimaCorrida), contenido, Utf8);
        Depurar();
        return ruta;
    }

    public string EscribirEstado(string contenido)
    {
        Directory.CreateDirectory(carpeta);
        var ruta = Path.Combine(carpeta, ArchivoEstado);
        File.WriteAllText(ruta, contenido, Utf8);
        return ruta;
    }

    private void Depurar()
    {
        // El nombre lleva la fecha: ordenar por nombre es ordenar por fecha.
        foreach (var viejo in Directory.EnumerateFiles(carpeta, "corrida-*.md").OrderDescending().Skip(MaximoReportes))
        {
            try { File.Delete(viejo); }
            catch (IOException) { }
        }
    }

    /// <summary>UTF-8 con BOM: el Bloc de notas y Excel muestran bien las tildes.</summary>
    private static readonly Encoding Utf8 = new UTF8Encoding(true);
}
