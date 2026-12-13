using System.Text;
using System.Text.RegularExpressions;
using Academia.Domain;
using Academia.Ingestion.Extraccion;

namespace Academia.Ingestion.Fragmentacion;

/// <summary>
/// Paso 3: divide el texto limpio de un informe en fragmentos de ~400 tokens para la busqueda.
/// <list type="bullet">
/// <item>Recorre los bloques en orden de lectura y usa los titulos del Paso 2 para saber la seccion.</item>
/// <item>Acumula oraciones hasta el tamano objetivo; una seccion nueva empieza un fragmento nuevo.</item>
/// <item>Cada fragmento repite al comienzo las ultimas oraciones del anterior (solapamiento), dentro de la seccion.</item>
/// <item>No usa el indice ni la bibliografia, y descarta fragmentos que son tablas numericas o restos de indice.</item>
/// <item>Cada fragmento lleva un encabezado de contexto (proyecto, año, carrera, seccion) y sus paginas.</item>
/// </list>
/// Es una funcion pura: recibe el documento extraido y un contador de tokens.
/// </summary>
public sealed partial class Fragmentador(IContadorTokens tokens, OpcionesFragmentacion opciones)
{
    private const int MaximoSeccion = 300;

    private sealed record Oracion(string Texto, int Pagina, int Tokens, bool InicioParrafo);

    public DocumentoFragmentado Fragmentar(DocumentoExtraido documento, ContextoDocumento contexto)
    {
        var fragmentos = new List<(List<Oracion> Oraciones, string? Seccion)>();
        var descartados = new List<string>();
        var actual = new List<Oracion>();
        var tokensActual = 0;
        var solapadas = 0; // oraciones al comienzo de "actual" que vienen del fragmento anterior
        var titulos = new List<(int Nivel, string Texto)>();
        string? seccionActual = null;

        void Cerrar(bool conSolapamiento)
        {
            if (actual.Count <= solapadas) return; // solo hay texto repetido del fragmento anterior
            fragmentos.Add((actual, seccionActual));
            var siguiente = conSolapamiento ? Solapamiento(actual) : [];
            actual = siguiente;
            solapadas = siguiente.Count;
            tokensActual = siguiente.Sum(o => o.Tokens);
        }

        foreach (var pagina in documento.Paginas)
        {
            foreach (var bloque in pagina.Bloques)
            {
                if (!bloque.EsContenido) continue; // indice y bibliografia

                if (bloque.Tipo == TipoBloque.Titulo)
                {
                    // Una seccion nueva empieza un fragmento nuevo, salvo que el actual sea muy corto
                    // (un titulo seguido de una linea): en ese caso sigue en la seccion siguiente.
                    if (tokensActual >= opciones.TokensMinimos)
                    {
                        Cerrar(conSolapamiento: false);
                    }
                    else if (actual.Count == solapadas)
                    {
                        // Solo quedaba el solapamiento de la seccion anterior: no se arrastra a la nueva.
                        actual = [];
                        solapadas = 0;
                        tokensActual = 0;
                    }
                    ActualizarTitulos(titulos, bloque);
                    if (actual.Count == 0) seccionActual = RutaSeccion(titulos);
                    continue;
                }

                var primera = true;
                foreach (var oracion in Oraciones(bloque.Texto, pagina.Numero))
                {
                    var o = primera ? oracion with { InicioParrafo = true } : oracion;
                    primera = false;
                    if (tokensActual + o.Tokens > opciones.TokensObjetivo && actual.Count > solapadas)
                        Cerrar(conSolapamiento: true);
                    if (actual.Count == 0) seccionActual = RutaSeccion(titulos);
                    actual.Add(o);
                    tokensActual += o.Tokens;
                }
            }
        }

        // El ultimo fragmento, si es muy corto, se une al anterior.
        if (actual.Count > solapadas)
        {
            var nuevas = actual.Skip(solapadas).ToList();
            if (nuevas.Sum(o => o.Tokens) < opciones.TokensMinimos && solapadas > 0 && fragmentos.Count > 0)
            {
                // Hay solapamiento, asi que el anterior es de la misma seccion: se le agregan las oraciones nuevas.
                var previo = fragmentos[^1];
                fragmentos[^1] = (previo.Oraciones.Concat(nuevas).ToList(), previo.Seccion);
            }
            else
            {
                fragmentos.Add((actual, seccionActual));
            }
        }

        var resultado = new List<Fragmento>(fragmentos.Count);
        foreach (var (oraciones, seccion) in fragmentos)
        {
            var texto = Unir(oraciones);
            var motivo = MotivoRuido(texto);
            if (motivo is not null)
            {
                descartados.Add($"{motivo} (pág. {oraciones[0].Pagina}): {Recortar(texto, 120)}");
                continue;
            }
            resultado.Add(new Fragmento(
                TipoChunk.Fragmento,
                resultado.Count,
                Encabezado(contexto, seccion),
                texto,
                seccion,
                oraciones.Min(o => o.Pagina),
                oraciones.Max(o => o.Pagina),
                tokens.Contar(texto)));
        }
        return new DocumentoFragmentado(resultado, descartados);
    }

    /// <summary>"Proyecto: ... (2023)\nCarrera: ...\nSección: ...".</summary>
    public static string Encabezado(ContextoDocumento c, string? seccion)
    {
        var sb = new StringBuilder();
        sb.Append("Proyecto: ").Append(c.TituloProyecto);
        if (c.Anio is { } anio) sb.Append(" (").Append(anio).Append(')');
        if (c.Carreras.Count > 0) sb.Append("\nCarrera: ").Append(string.Join("; ", c.Carreras));
        if (!string.IsNullOrEmpty(seccion)) sb.Append("\nSección: ").Append(seccion);
        return sb.ToString();
    }

    // ------------------------------------------------------------------ secciones

    /// <summary>Mantiene la pila de titulos: un titulo de nivel N reemplaza a los de nivel N o mayor.</summary>
    private static void ActualizarTitulos(List<(int Nivel, string Texto)> titulos, Bloque titulo)
    {
        var nivel = Math.Max(1, titulo.Nivel);
        titulos.RemoveAll(t => t.Nivel >= nivel);
        titulos.Add((nivel, titulo.Texto));
    }

    /// <summary>Los dos ultimos niveles de titulos: "4 Marco teórico > 4.6 El turismo rural".</summary>
    private static string? RutaSeccion(List<(int Nivel, string Texto)> titulos)
    {
        if (titulos.Count == 0) return null;
        var ruta = string.Join(" > ", titulos.TakeLast(2).Select(t => Recortar(t.Texto, 140)));
        return Recortar(ruta, MaximoSeccion);
    }

    // ------------------------------------------------------------------ oraciones

    /// <summary>Divide un parrafo en oraciones; las demasiado largas (tablas volcadas) se cortan por palabras.</summary>
    private IEnumerable<Oracion> Oraciones(string parrafo, int pagina)
    {
        foreach (var oracion in DividirOraciones(parrafo))
        {
            var t = tokens.Contar(oracion);
            if (t <= opciones.TokensMaximosOracion)
            {
                yield return new Oracion(oracion, pagina, t, false);
                continue;
            }
            foreach (var trozo in CortarPorPalabras(oracion))
                yield return new Oracion(trozo, pagina, tokens.Contar(trozo), false);
        }
    }

    private IEnumerable<string> CortarPorPalabras(string texto)
    {
        var palabras = texto.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var sb = new StringBuilder();
        var tokensTrozo = 0;
        foreach (var p in palabras)
        {
            var tp = tokens.Contar(p);
            if (tokensTrozo + tp > opciones.TokensObjetivo && sb.Length > 0)
            {
                yield return sb.ToString();
                sb.Clear();
                tokensTrozo = 0;
            }
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(p);
            tokensTrozo += tp;
        }
        if (sb.Length > 0) yield return sb.ToString();
    }

    /// <summary>
    /// Corta despues de . ! ? … cuando sigue mayuscula, numero o apertura. No corta despues de abreviaturas
    /// ("Dr.", "pág.", "et al.") ni de iniciales ("Hernández, R. (2014)").
    /// </summary>
    public static List<string> DividirOraciones(string parrafo)
    {
        var resultado = new List<string>();
        var inicio = 0;
        foreach (Match m in CorteOracion().Matches(parrafo))
        {
            var antes = parrafo[inicio..m.Index];
            if (TerminaEnAbreviatura(antes)) continue;
            var oracion = parrafo[inicio..m.Index].Trim();
            if (oracion.Length > 0) resultado.Add(oracion);
            inicio = m.Index + m.Length;
        }
        var resto = parrafo[inicio..].Trim();
        if (resto.Length > 0) resultado.Add(resto);
        return resultado;
    }

    private static readonly HashSet<string> Abreviaturas = new(StringComparer.OrdinalIgnoreCase)
    {
        "dr", "dra", "sr", "sra", "srta", "lic", "ing", "prof", "arq", "mg", "mgter", "mgtr", "abog", "cr", "cra",
        "pág", "pag", "págs", "p", "pp", "cap", "vol", "ed", "eds", "nº", "n°", "no", "núm", "art", "inc", "cf",
        "cfr", "ej", "fig", "tab", "aprox", "av", "bv", "dto", "depto", "al", "op", "cit", "ibid", "ib", "vs", "ca",
        "s.f", "ss", "etc."
    };

    private static bool TerminaEnAbreviatura(string texto)
    {
        var t = texto.TrimEnd();
        if (!t.EndsWith('.')) return false;
        var inicioPalabra = t.LastIndexOfAny([' ', '(', '\n']) + 1;
        var palabra = t[inicioPalabra..^1];
        if (palabra.Length == 1 && char.IsLetter(palabra[0])) return true; // inicial: "R."
        return Abreviaturas.Contains(palabra);
    }

    // ------------------------------------------------------------------ solapamiento y armado

    /// <summary>Las ultimas oraciones del fragmento, hasta TokensSolapamiento (sin tomar el fragmento entero).</summary>
    private List<Oracion> Solapamiento(List<Oracion> oraciones)
    {
        var resultado = new List<Oracion>();
        var total = 0;
        for (var i = oraciones.Count - 1; i > 0; i--)
        {
            if (total + oraciones[i].Tokens > opciones.TokensSolapamiento) break;
            resultado.Insert(0, oraciones[i]);
            total += oraciones[i].Tokens;
        }
        return resultado;
    }


    /// <summary>Une las oraciones: espacio dentro del parrafo, salto de linea entre parrafos.</summary>
    private static string Unir(List<Oracion> oraciones)
    {
        var sb = new StringBuilder();
        foreach (var o in oraciones)
        {
            if (sb.Length > 0) sb.Append(o.InicioParrafo ? "\n" : " ");
            sb.Append(o.Texto);
        }
        return sb.ToString();
    }

    // ------------------------------------------------------------------ ruido

    /// <summary>Motivo para descartar un fragmento, o null si es contenido.</summary>
    public static string? MotivoRuido(string texto)
    {
        int letras = 0, digitos = 0;
        foreach (var c in texto)
        {
            if (char.IsLetter(c)) letras++;
            else if (char.IsDigit(c)) digitos++;
        }
        if (letras + digitos == 0) return "Sin texto";
        if (letras < (letras + digitos) * 0.55) return "Tabla numérica";
        if (GuiasDePuntos().Count(texto) >= 3) return "Resto de índice";
        if (letras < 40) return "Demasiado corto";
        return null;
    }

    private static string Recortar(string texto, int maximo)
    {
        var t = texto.ReplaceLineEndings(" ");
        return t.Length <= maximo ? t : t[..(maximo - 1)].TrimEnd() + "…";
    }

    [GeneratedRegex(@"(?<=[.!?…])[""”»)]?\s+(?=[¿¡«""“(\p{Lu}\d])")]
    private static partial Regex CorteOracion();

    [GeneratedRegex(@"(\.\s?){5,}|…{2,}")]
    private static partial Regex GuiasDePuntos();
}
