using System.Text;
using System.Text.RegularExpressions;

namespace Academia.Ingestion.Extraccion;

/// <summary>
/// Convierte las lineas crudas de un PDF en bloques limpios por pagina:
/// <list type="bullet">
/// <item>quita encabezados y pies repetidos y numeros de pagina;</item>
/// <item>une las lineas de cada parrafo reconstruyendo palabras cortadas con guion;</item>
/// <item>detecta titulos de seccion (tamano, negrita, mayusculas, numeracion);</item>
/// <item>marca paginas de indice y la bibliografia (quedan en la pagina, pero no van a los chunks);</item>
/// <item>descarta rotulos cortos en letra chica (mejor esfuerzo para diagramas vectoriales);</item>
/// <item>detecta el idioma y problemas de calidad.</item>
/// </list>
/// Es una funcion pura: no lee archivos, para poder probarla sin PDFs.
/// </summary>
public static partial class LimpiadorPaginas
{
    public const int MinimoCaracteresPagina = 30;
    private const double ZonaSuperior = 0.12;
    private const double ZonaInferior = 0.88;
    private const double ZonaAmpliaSuperior = 0.25;
    private const double ZonaAmpliaInferior = 0.75;

    public static DocumentoExtraido Procesar(IReadOnlyList<PaginaCruda> paginas)
    {
        var tamCuerpo = TamanoCuerpo(paginas);
        var repetidos = DetectarRepetidos(paginas);

        var extraidas = new List<PaginaExtraida>(paginas.Count);
        var textoCrudo = new StringBuilder();
        var enBibliografia = false;
        var nivelBibliografia = 0;
        var anteriorFueIndice = false;

        foreach (var pagina in paginas)
        {
            var lineas = pagina.Lineas.Where(l => !EsMarginal(l, repetidos)).ToList();
            foreach (var l in lineas) textoCrudo.AppendLine(l.Texto);

            var esIndice = EsPaginaDeIndice(lineas, anteriorFueIndice);
            anteriorFueIndice = esIndice;

            var candidatos = new List<(TipoBloque Tipo, string Texto, int Nivel, bool Debil)>();
            foreach (var ls in lineas.GroupBy(l => l.Bloque).SelectMany(g => SepararEncabezado(g.ToList())))
            {
                var texto = NormalizadorTexto.Normalizar(NormalizadorTexto.UnirLineas(ls.Select(l => l.Texto)));
                if (!texto.Any(char.IsLetterOrDigit)) continue; // vinetas, rayas y simbolos sueltos

                var tam = Mediana(ls.Select(l => l.TamanoFuente));
                var palabras = ContarPalabras(texto);
                if (!esIndice && tam < tamCuerpo * 0.8 && palabras < 8) continue; // rotulos de graficos / diagramas

                var tipo = TipoBloque.Texto;
                var nivel = 0;
                var debil = false;
                if (esIndice) tipo = TipoBloque.Indice;
                else if (EsTitulo(ls, texto, tam, tamCuerpo, palabras, out nivel, out debil)) tipo = TipoBloque.Titulo;
                candidatos.Add((tipo, texto, nivel, debil));
            }

            // Formularios (CV, fichas) y tablas: muchas celdas cortas en negrita o mayusculas parecen titulos.
            // Si una pagina tiene demasiados titulos "debiles" (solo por formato), se tratan como texto.
            var debiles = candidatos.Count(c => c.Tipo == TipoBloque.Titulo && c.Debil);
            var esFormulario = debiles >= 6 && debiles > candidatos.Count * 0.3;

            var bloques = new List<Bloque>();
            foreach (var c in candidatos)
            {
                var (tipo, texto, nivel) = (c.Tipo, c.Texto, c.Nivel);
                if (tipo == TipoBloque.Titulo && c.Debil && esFormulario)
                {
                    tipo = TipoBloque.Texto;
                    nivel = 0;
                }

                if (tipo == TipoBloque.Titulo)
                {
                    if (TituloBibliografia().IsMatch(texto))
                    {
                        enBibliografia = true;
                        nivelBibliografia = nivel;
                    }
                    else if (enBibliografia && (TituloAnexo().IsMatch(texto) || nivel <= nivelBibliografia))
                    {
                        enBibliografia = false;
                    }
                }
                // "Anexo 1 A continuacion..." pegado al parrafo: no es titulo, pero tambien cierra la bibliografia.
                else if (enBibliografia && InicioAnexo().IsMatch(texto))
                {
                    enBibliografia = false;
                }
                if (enBibliografia && tipo != TipoBloque.Indice) tipo = TipoBloque.Bibliografia;

                bloques.Add(new Bloque(tipo, texto, nivel));
            }
            extraidas.Add(new PaginaExtraida(pagina.Numero, bloques));
        }

        extraidas = DegradarTitulosRepetidos(extraidas);
        extraidas = EnmascaradorDatos.Enmascarar(extraidas, out var enmascarados);

        var contenido = string.Join("\n", extraidas.SelectMany(p => p.Bloques).Where(b => b.EsContenido).Select(b => b.Texto));
        var advertencias = EvaluarCalidad(extraidas, textoCrudo.ToString(), contenido);
        return new DocumentoExtraido(extraidas, DetectorIdioma.Detectar(contenido), tamCuerpo,
            repetidos.Todos.OrderBy(r => r).ToList(), advertencias, enmascarados);
    }

    // ------------------------------------------------------------------ encabezados, pies y numeros de pagina

    private static bool EnZonaMarginal(LineaCruda l) => l.Arriba < ZonaSuperior || l.Abajo > ZonaInferior;

    private static bool EnZonaAmplia(LineaCruda l) => l.Arriba < ZonaAmpliaSuperior || l.Abajo > ZonaAmpliaInferior;

    private static bool EsMarginal(LineaCruda l, Repetidos repetidos)
    {
        var clave = Clave(l.Texto);
        return (EnZonaMarginal(l) && (repetidos.Margen.Contains(clave) || NumeroPagina().IsMatch(l.Texto.Trim())))
            || (EnZonaAmplia(l) && repetidos.Amplia.Contains(clave));
    }

    private sealed record Repetidos(HashSet<string> Margen, HashSet<string> Amplia)
    {
        public IEnumerable<string> Todos => Margen.Union(Amplia);
    }

    /// <summary>
    /// Encabezados y pies: lineas de los margenes (12% superior e inferior) que se repiten en al menos el 30% de las
    /// paginas, o lineas algo mas adentro (25%) que se repiten en al menos la mitad. Minimo 3 paginas.
    /// </summary>
    private static Repetidos DetectarRepetidos(IReadOnlyList<PaginaCruda> paginas)
    {
        if (paginas.Count < 4) return new([], []);
        return new(
            Contar(paginas, EnZonaMarginal, 0.3),
            Contar(paginas, EnZonaAmplia, 0.5));

        static HashSet<string> Contar(IReadOnlyList<PaginaCruda> paginas, Func<LineaCruda, bool> zona, double proporcion)
        {
            var conteo = new Dictionary<string, int>();
            foreach (var p in paginas)
            {
                foreach (var clave in p.Lineas.Where(zona).Select(l => Clave(l.Texto)).Where(c => c.Length > 0).Distinct())
                    conteo[clave] = conteo.GetValueOrDefault(clave) + 1;
            }
            var umbral = Math.Max(3, (int)Math.Ceiling(paginas.Count * proporcion));
            return conteo.Where(kv => kv.Value >= umbral).Select(kv => kv.Key).ToHashSet();
        }
    }

    /// <summary>"Página 3 de 20" -> "página # de #": los numeros cambian de pagina en pagina.</summary>
    private static string Clave(string texto) =>
        Espacios().Replace(Digitos().Replace(NormalizadorTexto.Normalizar(texto).ToLowerInvariant(), "#"), " ").Trim();

    // ------------------------------------------------------------------ titulos

    /// <summary>
    /// A veces el analisis de bloques pega el titulo al parrafo que le sigue ("Resumen" + "Desde principios...").
    /// Si las primeras lineas (hasta 3) estan en negrita o en letra mas grande que la siguiente, se separan.
    /// </summary>
    private static IEnumerable<List<LineaCruda>> SepararEncabezado(List<LineaCruda> lineas)
    {
        if (lineas.Count >= 2)
        {
            for (var k = 1; k <= Math.Min(3, lineas.Count - 1); k++)
            {
                var previa = lineas[k - 1];
                var siguiente = lineas[k];
                var cambia = (previa.Negrita && !siguiente.Negrita) || previa.TamanoFuente >= siguiente.TamanoFuente * 1.15;
                var mismoEstilo = lineas.Take(k).All(l => l.Negrita == lineas[0].Negrita
                                                          && Math.Abs(l.TamanoFuente - lineas[0].TamanoFuente) < 0.5);
                if (!mismoEstilo) break;
                if (cambia)
                {
                    yield return lineas.Take(k).ToList();
                    yield return lineas.Skip(k).ToList();
                    yield break;
                }
            }
        }
        yield return lineas;
    }

    private static bool EsTitulo(List<LineaCruda> lineas, string texto, double tam, double tamCuerpo, int palabras,
        out int nivel, out bool debil)
    {
        nivel = 0;
        debil = false;
        if (lineas.Count > 3 || palabras is 0 or > 20) return false;
        if (texto[^1] is '.' or ',' or ';' or '?') return false;
        var tituloDeSeccion = PalabraClaveTitulo().IsMatch(texto) || TituloBibliografia().IsMatch(texto)
            || TituloAnexo().IsMatch(texto);
        if (!tituloDeSeccion && Hablante().IsMatch(texto)) return false; // "Federico: ..." (entrevistas transcriptas)

        // Un titulo tiene palabras: celdas numericas de tablas y graficos ("24% 100%", "0,90") no lo son.
        var letras = texto.Count(char.IsLetter);
        var digitos = texto.Count(char.IsDigit);
        var numerado = Numerado().Match(texto);
        if (letras < 3 || (digitos > letras && !numerado.Success)) return false;

        var grande = tam >= tamCuerpo * 1.15;
        var negrita = lineas.All(l => l.Negrita);
        var mayusculas = ProporcionMayusculas(texto) >= 0.8;
        var palabraClave = PalabraClaveTitulo().IsMatch(texto);

        var porEstructura = grande || ((numerado.Success || palabraClave) && (negrita || mayusculas));
        var porFormato = (negrita || mayusculas) && palabras <= 12;
        if (!porEstructura && !porFormato) return false;
        debil = !porEstructura && !tituloDeSeccion;

        nivel = numerado.Success && numerado.Groups["num"].Success
            ? numerado.Groups["num"].Value.TrimEnd('.').Split('.').Length
            : tam >= tamCuerpo * 1.5 ? 1 : grande ? 2 : 3;
        return true;
    }

    /// <summary>
    /// Un titulo real casi nunca aparece 3 o mas veces en un documento: los que se repiten son rotulos de tablas o
    /// graficos ("SI p valor", "Primas de seguro"). Se tratan como texto.
    /// </summary>
    private static List<PaginaExtraida> DegradarTitulosRepetidos(List<PaginaExtraida> paginas)
    {
        var repetidos = paginas.SelectMany(p => p.Bloques)
            .Where(b => b.Tipo == TipoBloque.Titulo)
            .GroupBy(b => Clave(b.Texto))
            .Where(g => g.Count() >= 3)
            .Select(g => g.Key)
            .ToHashSet();
        if (repetidos.Count == 0) return paginas;

        return paginas.Select(p => p with
        {
            Bloques = p.Bloques
                .Select(b => b.Tipo == TipoBloque.Titulo && repetidos.Contains(Clave(b.Texto))
                    ? b with { Tipo = TipoBloque.Texto, Nivel = 0 }
                    : b)
                .ToList(),
        }).ToList();
    }

    private static double ProporcionMayusculas(string texto)
    {
        int letras = 0, mayus = 0;
        foreach (var c in texto)
        {
            if (!char.IsLetter(c)) continue;
            letras++;
            if (char.IsUpper(c)) mayus++;
        }
        return letras < 4 ? 0 : (double)mayus / letras;
    }

    // ------------------------------------------------------------------ indice

    private static bool EsPaginaDeIndice(List<LineaCruda> lineas, bool anteriorFueIndice)
    {
        if (lineas.Count == 0) return false;
        var conGuias = lineas.Count(l => GuiasDePuntos().IsMatch(l.Texto));
        var terminanEnNumero = lineas.Count(l => TerminaEnNumero().IsMatch(l.Texto));
        var tieneTitulo = lineas.Take(5).Any(l => TituloIndice().IsMatch(NormalizadorTexto.Normalizar(l.Texto)));

        if (tieneTitulo && terminanEnNumero >= 3) return true;
        if (lineas.Count >= 5 && conGuias >= lineas.Count * 0.4) return true;
        return anteriorFueIndice && lineas.Count >= 5 && terminanEnNumero >= lineas.Count * 0.5;
    }

    // ------------------------------------------------------------------ calidad

    private static List<string> EvaluarCalidad(List<PaginaExtraida> paginas, string crudo, string contenido)
    {
        var adv = new List<string>();
        if (paginas.Count == 0)
        {
            adv.Add("El PDF no tiene paginas.");
            return adv;
        }

        var vacias = paginas.Count(p => p.Caracteres < MinimoCaracteresPagina);
        if (vacias >= Math.Max(1, paginas.Count * 0.3))
            adv.Add($"{vacias} de {paginas.Count} paginas sin texto (posible escaneo o solo imagenes).");

        if (contenido.Length < 500)
            adv.Add($"Muy poco texto de contenido ({contenido.Length} caracteres).");

        var raros = NormalizadorTexto.ProporcionRaros(crudo);
        if (raros > 0.02)
            adv.Add($"{raros:P1} de caracteres no reconocidos (fuentes sin mapa Unicode).");

        var mojibake = NormalizadorTexto.SecuenciasMojibake(contenido);
        if (mojibake > 5)
            adv.Add($"Posible doble codificacion de caracteres ({mojibake} secuencias tipo 'Ã³').");

        var tokens = contenido.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length >= 200)
        {
            var sueltas = tokens.Count(t => t.Length == 1 && char.IsLetter(t[0]));
            if (sueltas > tokens.Length * 0.3)
                adv.Add("Texto con letras separadas por espacios (ej. 'I N T R O').");
            if (tokens.Average(t => t.Length) > 12)
                adv.Add("Palabras pegadas: faltan espacios entre palabras.");
        }
        return adv;
    }

    // ------------------------------------------------------------------ utilidades

    /// <summary>Tamano de letra del cuerpo: el mas frecuente, ponderado por caracteres.</summary>
    private static double TamanoCuerpo(IReadOnlyList<PaginaCruda> paginas)
    {
        var moda = paginas.SelectMany(p => p.Lineas)
            .Where(l => l.TamanoFuente > 0)
            .GroupBy(l => Math.Round(l.TamanoFuente * 2) / 2)
            .Select(g => (Tam: g.Key, Peso: g.Sum(l => l.Texto.Length)))
            .OrderByDescending(x => x.Peso)
            .FirstOrDefault();
        return moda.Tam > 0 ? moda.Tam : 10;
    }

    private static double Mediana(IEnumerable<double> valores)
    {
        var v = valores.OrderBy(x => x).ToArray();
        if (v.Length == 0) return 0;
        return v.Length % 2 == 1 ? v[v.Length / 2] : (v[v.Length / 2 - 1] + v[v.Length / 2]) / 2;
    }

    private static int ContarPalabras(string texto) => texto.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    [GeneratedRegex(@"^[-–—\s]*(p[aá]g(\.|ina)?\s*)?(\d{1,4}|[ivxlcdm]{1,7})(\s*(de|of|/)\s*\d{1,4})?[-–—\s]*$", RegexOptions.IgnoreCase)]
    private static partial Regex NumeroPagina();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digitos();

    [GeneratedRegex(@"^\p{L}+( \p{L}+)?:\s+\S")]
    private static partial Regex Hablante();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Espacios();

    [GeneratedRegex(@"^(?<num>\d{1,2}(\.\d{1,2}){0,3}\.?)\s*[-–)]?\s+\S|^(?<rom>[IVXL]{1,5})[.)-]\s+\S")]
    private static partial Regex Numerado();

    [GeneratedRegex(@"^(cap[ií]tulo|t[ií]tulo|parte|anexo|ap[eé]ndice|chapter|section)\b", RegexOptions.IgnoreCase)]
    private static partial Regex PalabraClaveTitulo();

    [GeneratedRegex(@"^(\d+(\.\d+)*\.?\s*[-–)]?\s*)?(bibliograf[ií]a|referencias|fuentes consultadas|fuentes bibliogr[aá]ficas|webgraf[ií]a|bibliography|references)\b", RegexOptions.IgnoreCase)]
    private static partial Regex TituloBibliografia();

    [GeneratedRegex(@"^(\d+(\.\d+)*\.?\s*[-–)]?\s*)?(anexos?|ap[eé]ndices?|annex|appendix)\b", RegexOptions.IgnoreCase)]
    private static partial Regex TituloAnexo();

    [GeneratedRegex(@"^(anexo|ap[eé]ndice|annex|appendix)\s+([IVX]{1,4}|\d{1,2}|[A-Z])\b", RegexOptions.IgnoreCase)]
    private static partial Regex InicioAnexo();

    [GeneratedRegex(@"^([ií]ndice( general| de (contenidos?|tablas|figuras|gr[aá]ficos|cuadros|ilustraciones))?|tabla de contenidos?|contenidos?|sumario|table of contents|contents)$", RegexOptions.IgnoreCase)]
    private static partial Regex TituloIndice();

    [GeneratedRegex(@"(\.\s?){4,}\s*\d{1,3}\s*$|…+\s*\d{1,3}\s*$")]
    private static partial Regex GuiasDePuntos();

    [GeneratedRegex(@"\D\s+\d{1,3}\s*$")]
    private static partial Regex TerminaEnNumero();
}
