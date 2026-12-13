using System.Text.RegularExpressions;

namespace Academia.Ingestion.Extraccion;

/// <summary>
/// Enmascara datos personales de contacto antes de indexar: mails, telefonos, DNI/CUIL, domicilios y fechas de
/// nacimiento. Aparecen sobre todo en los CV y formularios anexos a los informes. Los nombres de las personas no se
/// tocan: se usan para buscar por autor o integrante.
/// </summary>
public static partial class EnmascaradorDatos
{
    public const string Email = "[email]";
    public const string Telefono = "[teléfono]";
    public const string Documento = "[documento]";
    public const string Domicilio = "[domicilio]";
    public const string FechaNacimiento = "[fecha de nacimiento]";
    public const string DatoPersonal = "[dato personal]";

    /// <summary>
    /// Enmascara los bloques en orden de lectura. Si un bloque es solo una etiqueta de dato personal
    /// ("Domicilio:", "Teléfono"), el bloque siguiente, si es corto, se toma como su valor (celdas de formularios).
    /// </summary>
    public static List<PaginaExtraida> Enmascarar(List<PaginaExtraida> paginas, out int cantidad)
    {
        var total = 0;
        var siguienteEsValor = false;
        var resultado = new List<PaginaExtraida>(paginas.Count);
        foreach (var pagina in paginas)
        {
            var bloques = new List<Bloque>(pagina.Bloques.Count);
            foreach (var b in pagina.Bloques)
            {
                string texto;
                if (siguienteEsValor && EsValorDeCelda(b.Texto))
                {
                    texto = DatoPersonal;
                    total++;
                    siguienteEsValor = false;
                }
                else
                {
                    texto = Enmascarar(b.Texto, out var n);
                    total += n;
                    siguienteEsValor = EtiquetaSola().IsMatch(b.Texto.Trim());
                }
                bloques.Add(texto == b.Texto ? b : b with { Texto = texto });
            }
            resultado.Add(pagina with { Bloques = bloques });
        }
        cantidad = total;
        return resultado;
    }

    /// <summary>Enmascara los datos personales de un texto y devuelve cuantos reemplazo.</summary>
    public static string Enmascarar(string texto, out int cantidad)
    {
        var n = 0;
        string Reemplazar(Regex regex, string s, Func<Match, string> reemplazo) =>
            regex.Replace(s, m => { n++; return reemplazo(m); });

        // El orden importa: primero lo que tiene etiqueta, para conservarla.
        var r = Reemplazar(Mails(), texto, _ => Email);
        r = Reemplazar(FechaNacimientoConEtiqueta(), r, m => m.Groups["et"].Value.TrimEnd() + " " + FechaNacimiento);
        r = Reemplazar(DocumentoConEtiqueta(), r, m => m.Groups["et"].Value.TrimEnd() + " " + Documento);
        r = Reemplazar(Cuil(), r, _ => Documento);
        r = Reemplazar(DomicilioConEtiqueta(), r, m => m.Groups["et"].Value.TrimEnd() + " " + Domicilio);
        r = Reemplazar(DomicilioEnTexto(), r, m => m.Groups["et"].Value.TrimEnd() + " " + Domicilio);
        r = Reemplazar(DireccionConCalle(), r, m => m.Groups["et"].Value.TrimEnd() + " " + Domicilio);
        r = Reemplazar(TelefonoConEtiqueta(), r, m => m.Groups["et"].Value.TrimEnd() + " " + Telefono);
        r = Reemplazar(TelefonoSinEtiqueta(), r, _ => Telefono);
        cantidad = n;
        return r;
    }

    /// <summary>
    /// Valor de una celda de formulario: corto y con algun digito (telefono, DNI, calle y numero). Las celdas sin
    /// numeros ("Sí", "Wi Fi") no son datos de contacto y se dejan; los mails ya los atrapa su propia expresion.
    /// </summary>
    private static bool EsValorDeCelda(string texto) =>
        texto.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length <= 8
        && texto.Any(char.IsDigit)
        && !texto.Contains('[')
        && !texto.TrimEnd().EndsWith(':');

    [GeneratedRegex(@"[\p{L}0-9._%+-]+@[\p{L}0-9.-]+\.[a-z]{2,}", RegexOptions.IgnoreCase)]
    private static partial Regex Mails();

    [GeneratedRegex(@"(?<et>\bfecha\s+de\s+nacimiento\b\s*:?)\s*\d{1,2}\s*[/.-]\s*\d{1,2}\s*[/.-]\s*\d{2,4}", RegexOptions.IgnoreCase)]
    private static partial Regex FechaNacimientoConEtiqueta();

    [GeneratedRegex(@"(?<et>\b(d\.?\s?n\.?\s?i\.?|documento(\s+(nacional\s+)?de\s+identidad)?|c\.?u\.?i\.?l\.?|c\.?u\.?i\.?t\.?|c[eé]dula(\s+de)?\s+identidad[\p{L} ]{0,25})(\s*n[º°o]\.?)?\s*:?)\s*(\d{2}\s?-\s?\d{8}\s?-\s?\d|\d{1,2}[.\s]?\d{3}[.\s]?\d{3})\b", RegexOptions.IgnoreCase)]
    private static partial Regex DocumentoConEtiqueta();

    [GeneratedRegex(@"\b(20|23|24|27)-\d{8}-\d\b")]
    private static partial Regex Cuil();

    /// <summary>"Domicilio (Calle-Nro.- Piso-Depto.): Belgrano 123" hasta la proxima etiqueta "Algo:" o el final.</summary>
    [GeneratedRegex(@"(?<et>\b(domicilio|direcci[oó]n\s+(particular|postal|personal))\b[^:\n]{0,40}:)\s*[^:\n]+?(?=\s+\p{Lu}[\p{L}.() -]{1,30}:|$)", RegexOptions.IgnoreCase)]
    private static partial Regex DomicilioConEtiqueta();

    /// <summary>"con domicilio en calle Lincoln 125", "domiciliada en Belgrano 1450".</summary>
    [GeneratedRegex(@"(?<et>\b((con\s+)?domicilio|domiciliad[oa])\s+en)\s+(la\s+)?(calle\s+|avenida\s+|av\.\s*|pasaje\s+|bv\.?\s*|boulevard\s+)?[\p{L}.' ]{2,40}?\s+(n[º°o]\.?\s*)?\d{1,5}\b", RegexOptions.IgnoreCase)]
    private static partial Regex DomicilioEnTexto();

    /// <summary>"Dirección: Alte Brown 73" (calle y numero). "Dirección: Dra. María González" no se toca.</summary>
    [GeneratedRegex(@"(?<et>\bdirecci[oó]n\s*:)\s*[\p{L}.' ]{2,40}?\s+\d{1,5}\b", RegexOptions.IgnoreCase)]
    private static partial Regex DireccionConCalle();

    [GeneratedRegex(@"(?<et>\b(tel[eé]fonos?(\s+(fijo|particular|celular|m[oó]vil))?|tel\.|cel(ular)?\.?|m[oó]vil|whatsapp|fax)\s*(n[º°o]\.?)?\s*[:.]?)\s*\+?[\d(][\d\s()./–-]{5,}\d", RegexOptions.IgnoreCase)]
    private static partial Regex TelefonoConEtiqueta();

    /// <summary>Telefonos argentinos sin etiqueta: con +54, con caracteristica que empieza en 0, o celulares 15-.</summary>
    [GeneratedRegex(@"\+54[\s\d()-]{8,}\d|\(0\d{2,4}\)\s?\d{2,4}[\s-]?\d{3,4}|\b0\d{2,4}\s?[-–\s]\s?\d{2,4}[\s-]?\d{3,4}\b|\b15[\s-]\d{3}[\s-]?\d{4}\b")]
    private static partial Regex TelefonoSinEtiqueta();

    [GeneratedRegex(@"^(domicilio|direcci[oó]n(\s+(particular|postal|personal))?|tel[eé]fonos?(\s+(fijo|particular|celular|m[oó]vil))?|tel\.|celular|m[oó]vil|d\.?\s?n\.?\s?i\.?|documento|cuil|cuit|fecha\s+de\s+nacimiento)(\s*\([^)]{0,40}\))?\s*:?$", RegexOptions.IgnoreCase)]
    private static partial Regex EtiquetaSola();
}
