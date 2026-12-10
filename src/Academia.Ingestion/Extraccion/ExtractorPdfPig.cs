using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.DocumentLayoutAnalysis;
using UglyToad.PdfPig.DocumentLayoutAnalysis.PageSegmenter;
using UglyToad.PdfPig.DocumentLayoutAnalysis.ReadingOrderDetector;
using UglyToad.PdfPig.DocumentLayoutAnalysis.WordExtractor;

namespace Academia.Ingestion.Extraccion;

/// <summary>
/// Lee el PDF con PdfPig (MIT, .NET puro): palabras por vecino mas cercano, bloques con Docstrum
/// y orden de lectura no supervisado (sirve para paginas a dos columnas). Solo usa el texto:
/// las imagenes incrustadas se ignoran y el texto dibujado sobre figuras se descarta.
/// </summary>
public sealed class ExtractorPdfPig : IExtractorTexto
{
    public DocumentoExtraido Extraer(string rutaPdf, CancellationToken ct = default)
    {
        using var documento = PdfDocument.Open(rutaPdf, new ParsingOptions { UseLenientParsing = true });
        var paginas = new List<PaginaCruda>(documento.NumberOfPages);
        foreach (var pagina in documento.GetPages())
        {
            ct.ThrowIfCancellationRequested();
            paginas.Add(LeerPagina(pagina));
        }
        return LimpiadorPaginas.Procesar(paginas);
    }

    public static PaginaCruda LeerPagina(Page pagina)
    {
        var alto = pagina.Height > 0 ? pagina.Height : 842;
        var letras = FiltrarLetrasSobreFiguras(pagina).ToList();
        if (letras.Count == 0) return new PaginaCruda(pagina.Number, []);

        var palabras = NearestNeighbourWordExtractor.Instance.GetWords(letras)
            .Where(w => !string.IsNullOrWhiteSpace(w.Text))
            .ToList();
        if (palabras.Count == 0) return new PaginaCruda(pagina.Number, []);

        var bloques = DocstrumBoundingBoxes.Instance.GetBlocks(palabras);
        var ordenados = UnsupervisedReadingOrderDetector.Instance.Get(bloques).OrderBy(b => b.ReadingOrder).ToList();

        var lineas = new List<LineaCruda>();
        var indice = 0;
        foreach (var bloque in ordenados)
        {
            // Texto rotado (rotulos de ejes, sellos, marcas al margen): se descarta.
            if (bloque.TextOrientation != TextOrientation.Horizontal) continue;
            foreach (var linea in bloque.TextLines)
            {
                var letrasLinea = linea.Words.SelectMany(w => w.Letters).Where(l => !string.IsNullOrWhiteSpace(l.Value)).ToList();
                if (letrasLinea.Count == 0) continue;
                var tamanos = letrasLinea.Select(l => l.PointSize).OrderBy(x => x).ToList();
                var negritas = letrasLinea.Count(EsNegrita);
                lineas.Add(new LineaCruda(
                    string.Join(" ", linea.Words.Select(w => w.Text)),
                    tamanos[tamanos.Count / 2],
                    negritas > letrasLinea.Count * 0.6,
                    Arriba: 1 - linea.BoundingBox.Top / alto,
                    Abajo: 1 - linea.BoundingBox.Bottom / alto,
                    Bloque: indice));
            }
            indice++;
        }
        return new PaginaCruda(pagina.Number, lineas);
    }

    /// <summary>
    /// Quita las letras dibujadas sobre imagenes que ocupan parte de la pagina (texto de capturas o figuras).
    /// Si una imagen cubre casi toda la pagina (escaneo con capa de texto), se conserva el texto.
    /// </summary>
    private static IEnumerable<Letter> FiltrarLetrasSobreFiguras(Page pagina)
    {
        var areaPagina = pagina.Width * pagina.Height;
        var figuras = pagina.GetImages()
            .Select(i => i.BoundingBox)
            .Where(b => areaPagina > 0 && b.Area < areaPagina * 0.8 && b.Area > areaPagina * 0.01)
            .ToList();
        if (figuras.Count == 0) return pagina.Letters;

        return pagina.Letters.Where(l =>
        {
            var c = l.BoundingBox.Centroid;
            return !figuras.Any(f => c.X >= f.Left && c.X <= f.Right && c.Y >= f.Bottom && c.Y <= f.Top);
        });
    }

    private static bool EsNegrita(Letter l)
    {
        if (l.FontDetails?.IsBold == true) return true;
        var nombre = l.FontName ?? l.FontDetails?.Name ?? "";
        return nombre.Contains("Bold", StringComparison.OrdinalIgnoreCase)
               || nombre.Contains("Black", StringComparison.OrdinalIgnoreCase)
               || nombre.Contains("Heavy", StringComparison.OrdinalIgnoreCase)
               || nombre.EndsWith(",B", StringComparison.Ordinal);
    }
}
