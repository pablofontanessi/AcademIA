using Academia.Ingestion.Extraccion;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace Academia.Tests;

public class NormalizadorTextoTests
{
    [Fact]
    public void Reemplaza_ligaduras_espacios_raros_e_invisibles()
    {
        Assert.Equal("eficiencia y flujo de oficina", NormalizadorTexto.Normalizar("e\uFB01ciencia\u00A0y \uFB02u\u00ADjo de o\uFB01cina"));
        Assert.Equal("dos espacios", NormalizadorTexto.Normalizar("  dos \u200B   espacios \t"));
    }

    [Fact]
    public void Compone_acentos_en_NFC()
    {
        var descompuesto = "investigación";
        Assert.Equal("investigación", NormalizadorTexto.Normalizar(descompuesto));
    }

    [Fact]
    public void Une_palabras_cortadas_con_guion_solo_si_sigue_minuscula()
    {
        Assert.Equal("la investigación aplicada", NormalizadorTexto.UnirLineas(["la inves-", "tigación aplicada"]));
        Assert.Equal("Santiago del Estero- Rafaela", NormalizadorTexto.UnirLineas(["Santiago del Estero-", "Rafaela"]));
        Assert.Equal("uno dos", NormalizadorTexto.UnirLineas(["uno", "  ", "dos"]));
    }

    [Fact]
    public void Cuenta_secuencias_de_mojibake()
    {
        Assert.Equal(2, NormalizadorTexto.SecuenciasMojibake("InvestigaciÃ³n en el aÃ±o"));
        Assert.Equal(0, NormalizadorTexto.SecuenciasMojibake("Investigación en el año"));
    }
}

public class EnmascaradorDatosTests
{
    [Theory]
    [InlineData("Contacto: juan.perez@ucse.edu.ar o bejarano699@yahoo.com.ar", "Contacto: [email] o [email]")]
    [InlineData("Teléfono: (03492) 501-155", "Teléfono: [teléfono]")]
    [InlineData("Cel. 3492 15 555 1234", "Cel. [teléfono]")]
    [InlineData("Llamar al 03492-501155 de lunes a viernes", "Llamar al [teléfono] de lunes a viernes")]
    [InlineData("Whatsapp +54 9 3492 555123", "Whatsapp [teléfono]")]
    [InlineData("Consultas al 03492 – 437039 en horario de oficina", "Consultas al [teléfono] en horario de oficina")]
    [InlineData("Teléfono: 03492 – 437039", "Teléfono: [teléfono]")]
    [InlineData("DNI: 28.123.456", "DNI: [documento]")]
    [InlineData("D.N.I. Nº 28123456", "D.N.I. Nº [documento]")]
    [InlineData("Documento de Identidad: 29.294.905", "Documento de Identidad: [documento]")]
    [InlineData("CUIL 20-28123456-7", "CUIL [documento]")]
    [InlineData("Fecha de nacimiento: 12/03/1980", "Fecha de nacimiento: [fecha de nacimiento]")]
    [InlineData("Domicilio (Calle-Nro.- Piso-Depto.): Belgrano 123 Localidad: Rafaela",
        "Domicilio (Calle-Nro.- Piso-Depto.): [domicilio] Localidad: Rafaela")]
    [InlineData("María Toledo, DNI 30.123.456, domiciliada en calle Lincoln 125, de la ciudad de Santa Fe",
        "María Toledo, DNI [documento], domiciliada en [domicilio], de la ciudad de Santa Fe")]
    [InlineData("Testigo: Rodolfo Gonzales; con domicilio en Constitución 123", "Testigo: Rodolfo Gonzales; con domicilio en [domicilio]")]
    [InlineData("Dirección: Alte Brown 73 Teléfonos: 4501234", "Dirección: [domicilio] Teléfonos: [teléfono]")]
    [InlineData("Cedula Identidad Policía Federal : 12923931", "Cedula Identidad Policía Federal : [documento]")]
    public void Enmascara_datos_de_contacto(string texto, string esperado)
    {
        Assert.Equal(esperado, EnmascaradorDatos.Enmascarar(texto, out var n));
        Assert.True(n > 0);
    }

    [Theory]
    [InlineData("En el período 2015-2020 se relevaron 1.234.567 visitantes.")]
    [InlineData("Dirección del proyecto: Dra. María González")]
    [InlineData("Ley 17.418 / 1967 - Ley de Seguros.")]
    [InlineData("El 45% de los encuestados usa el teléfono celular para reservar.")]
    [InlineData("Ver https://www.ucse.edu.ar/investigacion y la Resolución 0123/2019")]
    public void No_toca_numeros_ni_textos_comunes(string texto)
    {
        Assert.Equal(texto, EnmascaradorDatos.Enmascarar(texto, out var n));
        Assert.Equal(0, n);
    }

    [Fact]
    public void En_formularios_enmascara_la_celda_que_sigue_a_la_etiqueta()
    {
        var paginas = new List<PaginaExtraida>
        {
            new(1, [
                new Bloque(TipoBloque.Texto, "Apellido y nombre"),
                new Bloque(TipoBloque.Texto, "Pérez, Juan"),
                new Bloque(TipoBloque.Texto, "Domicilio:"),
                new Bloque(TipoBloque.Texto, "San Martín 1450, Rafaela"),
                new Bloque(TipoBloque.Texto, "Formación académica"),
            ]),
        };

        var resultado = EnmascaradorDatos.Enmascarar(paginas, out var n);

        Assert.Equal(["Apellido y nombre", "Pérez, Juan", "Domicilio:", "[dato personal]", "Formación académica"],
            resultado[0].Bloques.Select(b => b.Texto));
        Assert.Equal(1, n);
    }

    [Fact]
    public void No_enmascara_celdas_sin_numeros_ni_listas_que_empiezan_con_una_etiqueta()
    {
        var bloques = new List<Bloque>
        {
            new(TipoBloque.Texto, "Teléfono Wi Fi Calefacción Tv Cable"),
            new(TipoBloque.Texto, "Sí 85 No 15"),
            new(TipoBloque.Texto, "Teléfono"),
            new(TipoBloque.Texto, "Sí"),
        };

        var resultado = EnmascaradorDatos.Enmascarar([new PaginaExtraida(1, bloques)], out var n);

        Assert.Equal(bloques.Select(b => b.Texto), resultado[0].Bloques.Select(b => b.Texto));
        Assert.Equal(0, n);
    }
}

public class DetectorIdiomaTests
{
    [Fact]
    public void Detecta_ingles_y_espanol()
    {
        var ingles = string.Concat(Enumerable.Repeat("The results of the study show that the model is useful for the analysis of data. ", 5));
        var espanol = string.Concat(Enumerable.Repeat("Los resultados de la investigación muestran que el modelo es útil para el análisis de los datos. ", 5));
        Assert.Equal("en", DetectorIdioma.Detectar(ingles));
        Assert.Equal("es", DetectorIdioma.Detectar(espanol));
    }

    [Fact]
    public void Ante_poco_texto_asume_espanol() => Assert.Equal("es", DetectorIdioma.Detectar("The end"));
}

public class LimpiadorPaginasTests
{
    private const double Cuerpo = 12;

    private const string Parrafo =
        "La investigación analiza el desarrollo del turismo en la ciudad de Rafaela durante los últimos años, " +
        "considerando las políticas públicas y la participación de los actores locales en el proceso.";

    /// <summary>Linea de prueba: posicion vertical relativa y bloque (parrafo) al que pertenece.</summary>
    private static LineaCruda L(string texto, int bloque, double arriba = 0.5, double tam = Cuerpo, bool negrita = false) =>
        new(texto, tam, negrita, arriba, arriba + 0.02, bloque);

    private static PaginaCruda Pagina(int numero, params LineaCruda[] lineas) => new(numero, lineas);

    private static PaginaCruda PaginaDeCuerpo(int numero, params LineaCruda[] extra) =>
        Pagina(numero, [.. extra, L(Parrafo, 90, 0.4), L(Parrafo, 91, 0.6)]);

    private static List<Bloque> Bloques(DocumentoExtraido doc) => doc.Paginas.SelectMany(p => p.Bloques).ToList();

    [Fact]
    public void Quita_encabezados_repetidos_y_numeros_de_pagina()
    {
        var paginas = Enumerable.Range(1, 5).Select(n => PaginaDeCuerpo(n,
            L("Universidad Católica de Santiago del Estero", 0, 0.03),
            L($"Página {n} de 5", 99, 0.95))).ToList();

        var doc = LimpiadorPaginas.Procesar(paginas);

        Assert.DoesNotContain(Bloques(doc), b => b.Texto.Contains("Universidad Católica"));
        Assert.DoesNotContain(Bloques(doc), b => b.Texto.StartsWith("Página"));
        Assert.Contains("universidad católica de santiago del estero", doc.EncabezadosEliminados);
        Assert.All(doc.Paginas, p => Assert.Equal(2, p.Bloques.Count));
    }

    [Fact]
    public void Quita_encabezados_algo_mas_adentro_si_se_repiten_en_la_mitad_de_las_paginas()
    {
        var paginas = Enumerable.Range(1, 6).Select(n => PaginaDeCuerpo(n,
            L("SECRETARÍA DE CIENCIA Y TECNOLOGÍA", 0, 0.18, negrita: true))).ToList();

        var doc = LimpiadorPaginas.Procesar(paginas);

        Assert.DoesNotContain(Bloques(doc), b => b.Texto.StartsWith("SECRETARÍA"));
    }

    [Fact]
    public void No_quita_lineas_que_aparecen_en_pocas_paginas()
    {
        var paginas = Enumerable.Range(1, 6)
            .Select(n => n <= 2 ? PaginaDeCuerpo(n, L("Resultados del relevamiento", 0, 0.05)) : PaginaDeCuerpo(n))
            .ToList();

        var doc = LimpiadorPaginas.Procesar(paginas);

        Assert.Equal(2, Bloques(doc).Count(b => b.Texto == "Resultados del relevamiento"));
    }

    [Fact]
    public void Detecta_titulos_numerados_en_negrita_y_por_tamano()
    {
        var doc = LimpiadorPaginas.Procesar([
            PaginaDeCuerpo(1,
                L("Turismo y desarrollo local", 0, 0.1, tam: 20, negrita: true),
                L("1. Introducción", 1, 0.2, negrita: true),
                L("1.2 Antecedentes del problema", 2, 0.3, negrita: true)),
        ]);

        var titulos = Bloques(doc).Where(b => b.Tipo == TipoBloque.Titulo).ToList();
        Assert.Equal(["Turismo y desarrollo local", "1. Introducción", "1.2 Antecedentes del problema"], titulos.Select(t => t.Texto));
        Assert.Equal([1, 1, 2], titulos.Select(t => t.Nivel));
        Assert.Equal(2, Bloques(doc).Count(b => b.Tipo == TipoBloque.Texto));
    }

    [Fact]
    public void Separa_el_titulo_pegado_al_parrafo_que_le_sigue()
    {
        var doc = LimpiadorPaginas.Procesar([
            PaginaDeCuerpo(1,
                L("Resumen", 0, 0.1, negrita: true),
                L("Desde principios del 2000 Argentina ha recibido gran cantidad de migrantes provenientes", 0, 0.12),
                L("de Senegal, un hecho sin precedentes en la historia reciente del país.", 0, 0.14)),
        ]);

        var bloques = Bloques(doc);
        Assert.Equal(TipoBloque.Titulo, bloques[0].Tipo);
        Assert.Equal("Resumen", bloques[0].Texto);
        Assert.StartsWith("Desde principios", bloques[1].Texto);
        Assert.Equal(TipoBloque.Texto, bloques[1].Tipo);
    }

    [Theory]
    [InlineData("Federico: bueno, yo creo que sí")]
    [InlineData("24% 100% 35%")]
    [InlineData("Se analizaron los datos.")]
    [InlineData("¿Qué opina del turismo?")]
    public void No_toma_como_titulo_dialogos_celdas_numericas_ni_oraciones(string texto)
    {
        var doc = LimpiadorPaginas.Procesar([PaginaDeCuerpo(1, L(texto, 0, 0.2, negrita: true))]);
        Assert.Equal(TipoBloque.Texto, Bloques(doc).Single(b => b.Texto == texto).Tipo);
    }

    [Fact]
    public void Marca_la_bibliografia_hasta_el_anexo_aunque_el_anexo_no_sea_titulo()
    {
        var doc = LimpiadorPaginas.Procesar([
            PaginaDeCuerpo(1, L("Conclusiones", 0, 0.1, negrita: true)),
            Pagina(2,
                L("BIBLIOGRAFÍA:", 0, 0.1, negrita: true),
                L("Hernández Sampieri, R. (2014). Metodología de la investigación. México: McGraw-Hill.", 1, 0.2),
                L("Bianchi, J. (2007). Historia de Rafaela. Rafaela: Editorial local.", 2, 0.3),
                L("Anexo 1 A continuación se presentan los resultados de las encuestas realizadas.", 3, 0.5)),
        ]);

        var bloques = Bloques(doc);
        // El propio titulo queda dentro de la bibliografia: no aporta a los chunks.
        Assert.Equal(TipoBloque.Bibliografia, bloques.Single(b => b.Texto == "BIBLIOGRAFÍA:").Tipo);
        Assert.Equal(3, bloques.Count(b => b.Tipo == TipoBloque.Bibliografia));
        Assert.Equal(TipoBloque.Texto, bloques.Single(b => b.Texto.StartsWith("Anexo 1")).Tipo);
        Assert.False(bloques.Single(b => b.Texto.StartsWith("Hernández")).EsContenido);
    }

    [Fact]
    public void Reconoce_titulos_numerados_con_guion()
    {
        var doc = LimpiadorPaginas.Procesar([
            PaginaDeCuerpo(1, L("4- Desarrollo", 0, 0.1, negrita: true)),
            Pagina(2,
                L("6- Bibliografía", 0, 0.1, negrita: true),
                L("CIS. (2022). CIS Benchmarks: Security configuration benchmarks. Center for Internet Security.", 1, 0.2)),
        ]);

        var bloques = Bloques(doc);
        Assert.Equal(1, bloques.Single(b => b.Texto == "4- Desarrollo").Nivel);
        Assert.Equal(TipoBloque.Bibliografia, bloques.Single(b => b.Texto.StartsWith("CIS.")).Tipo);
    }

    [Fact]
    public void La_bibliografia_termina_en_un_titulo_del_mismo_nivel()
    {
        var doc = LimpiadorPaginas.Procesar([
            Pagina(1,
                L("5. Referencias", 0, 0.1, negrita: true),
                L("Bianchi, J. (2007). Historia de Rafaela. Rafaela: Editorial local.", 1, 0.2),
                L("6. Anexos", 2, 0.4, negrita: true),
                L(Parrafo, 3, 0.5)),
        ]);

        var bloques = Bloques(doc);
        Assert.Equal(TipoBloque.Bibliografia, bloques.Single(b => b.Texto.StartsWith("Bianchi")).Tipo);
        Assert.Equal(TipoBloque.Texto, bloques.Single(b => b.Texto == Parrafo).Tipo);
    }

    [Fact]
    public void Detecta_paginas_de_indice()
    {
        var doc = LimpiadorPaginas.Procesar([
            Pagina(1,
                L("ÍNDICE", 0, 0.1, negrita: true),
                L("1. Introducción .................... 3", 1, 0.2),
                L("2. Marco teórico ................... 7", 1, 0.25),
                L("3. Metodología ..................... 12", 1, 0.3),
                L("4. Conclusiones .................... 20", 1, 0.35)),
            PaginaDeCuerpo(2),
        ]);

        Assert.All(doc.Paginas[0].Bloques, b => Assert.Equal(TipoBloque.Indice, b.Tipo));
        Assert.All(doc.Paginas[1].Bloques, b => Assert.Equal(TipoBloque.Texto, b.Tipo));
    }

    [Fact]
    public void En_paginas_tipo_formulario_las_celdas_en_negrita_no_son_titulos()
    {
        var celdas = new[] { "APELLIDO Y NOMBRE", "DNI", "Grado académico", "Institución", "Cargo actual", "Dedicación", "Categoría docente" };
        var lineas = celdas.Select((c, i) => L(c, i, 0.1 + i * 0.05, negrita: true)).ToArray();

        var doc = LimpiadorPaginas.Procesar([PaginaDeCuerpo(1, lineas)]);

        Assert.DoesNotContain(Bloques(doc), b => b.Tipo == TipoBloque.Titulo);
    }

    [Fact]
    public void Un_titulo_repetido_tres_veces_en_el_documento_pasa_a_texto()
    {
        var paginas = Enumerable.Range(1, 3)
            .Select(n => PaginaDeCuerpo(n, L("SI p valor", 0, 0.3, negrita: true), L(new[] { "1. Diagnóstico", "2. Propuesta", "3. Evaluación" }[n - 1], 1, 0.35, negrita: true)))
            .ToList();

        var doc = LimpiadorPaginas.Procesar(paginas);

        Assert.All(Bloques(doc).Where(b => b.Texto == "SI p valor"), b => Assert.Equal(TipoBloque.Texto, b.Tipo));
        Assert.Equal(3, Bloques(doc).Count(b => b.Tipo == TipoBloque.Titulo));
    }

    [Fact]
    public void Descarta_rotulos_chicos_y_vinetas_sueltas()
    {
        var doc = LimpiadorPaginas.Procesar([
            PaginaDeCuerpo(1, L("Eje X: años", 0, 0.2, tam: 7), L("•", 1, 0.25), L("—", 2, 0.27)),
        ]);

        Assert.Equal(2, Bloques(doc).Count);
    }

    [Fact]
    public void Advierte_si_muchas_paginas_no_tienen_texto()
    {
        var doc = LimpiadorPaginas.Procesar([Pagina(1), Pagina(2), PaginaDeCuerpo(3)]);

        Assert.True(doc.RequiereRevision);
        Assert.Contains(doc.Advertencias, a => a.Contains("paginas sin texto"));
        Assert.Contains(doc.Advertencias, a => a.Contains("poco texto"));
        Assert.Equal(2, doc.PaginasVacias);
    }

    [Fact]
    public void Un_pdf_escaneado_queda_sin_texto_y_con_motivo_de_error()
    {
        var paginas = Enumerable.Range(1, 10).Select(n => Pagina(n)).ToList();
        paginas[0] = Pagina(1, L("RESOLUCIÓN Nº 123", 0, 0.1));

        var doc = LimpiadorPaginas.Procesar(paginas);

        Assert.True(doc.SinTexto);
        Assert.Equal(DocumentoExtraido.MotivoSinTexto, doc.MotivoError);
    }

    [Fact]
    public void Un_documento_con_algunas_paginas_de_fotos_se_indexa()
    {
        var paginas = Enumerable.Range(1, 10).Select(n => n <= 7 ? PaginaDeCuerpo(n) : Pagina(n)).ToList();

        var doc = LimpiadorPaginas.Procesar(paginas);

        Assert.False(doc.SinTexto);
        Assert.Null(doc.MotivoError);
    }

    [Fact]
    public void Enmascara_los_datos_personales_al_procesar()
    {
        var doc = LimpiadorPaginas.Procesar([PaginaDeCuerpo(1, L("Contacto: director@ucse.edu.ar", 0, 0.2))]);

        Assert.Contains(Bloques(doc), b => b.Texto == "Contacto: [email]");
        Assert.Equal(1, doc.DatosEnmascarados);
    }

    [Fact]
    public void Un_documento_normal_no_tiene_advertencias()
    {
        var doc = LimpiadorPaginas.Procesar(Enumerable.Range(1, 4).Select(n => PaginaDeCuerpo(n)).ToList());

        Assert.Empty(doc.Advertencias);
        Assert.Equal("es", doc.Idioma);
        Assert.Equal(Cuerpo, doc.TamanoCuerpo);
    }
}

public class ExtractorPdfPigTests : IDisposable
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), "academia-tests", Guid.NewGuid().ToString("N"));

    public ExtractorPdfPigTests() => Directory.CreateDirectory(_carpeta);
    public void Dispose() => Directory.Delete(_carpeta, true);

    [Fact]
    public void Extrae_titulo_y_parrafo_de_un_pdf_real()
    {
        var builder = new PdfDocumentBuilder();
        var normal = builder.AddStandard14Font(Standard14Font.Helvetica);
        var negrita = builder.AddStandard14Font(Standard14Font.HelveticaBold);
        var page = builder.AddPage(PageSize.A4);
        page.AddText("Resultados del estudio", 18, new PdfPoint(60, 700), negrita);
        var y = 660;
        foreach (var linea in new[]
                 {
                     "El turismo rural crecio en la region durante el periodo analizado",
                     "segun los datos relevados en las encuestas a los productores locales",
                     "y a los visitantes de los establecimientos de la zona de estudio.",
                 })
        {
            page.AddText(linea, 11, new PdfPoint(60, y), normal);
            y -= 14;
        }
        var ruta = Path.Combine(_carpeta, "prueba.pdf");
        File.WriteAllBytes(ruta, builder.Build());

        var doc = new ExtractorPdfPig().Extraer(ruta);

        var bloques = doc.Paginas.Single().Bloques;
        Assert.Equal(TipoBloque.Titulo, bloques[0].Tipo);
        Assert.Equal("Resultados del estudio", bloques[0].Texto);
        var cuerpo = string.Join(" ", bloques.Skip(1).Select(b => b.Texto));
        Assert.All(bloques.Skip(1), b => Assert.Equal(TipoBloque.Texto, b.Tipo));
        Assert.Contains("El turismo rural crecio en la region durante el periodo analizado segun los datos", cuerpo);
        Assert.EndsWith("de la zona de estudio.", cuerpo);
        Assert.Equal(11, doc.TamanoCuerpo);
    }
}
