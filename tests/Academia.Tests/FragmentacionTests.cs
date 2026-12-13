using Academia.Domain;
using Academia.Ingestion.Extraccion;
using Academia.Ingestion.Fragmentacion;

namespace Academia.Tests;

public class FragmentadorTests
{
    // Tamanos chicos para que las pruebas sean legibles. Con el contador aproximado, 1 palabra = 1,4 tokens.
    private static readonly OpcionesFragmentacion Opciones = new()
    {
        TokensObjetivo = 60,
        TokensSolapamiento = 20,
        TokensMinimos = 12,
        TokensMaximosOracion = 50,
    };

    private static readonly ContextoDocumento Contexto = new("Turismo rural en Ramona", 2024, ["LIC. EN TURISMO"]);

    private static readonly Fragmentador Fragmentador = new(new ContadorTokensAproximado(), Opciones);

    private static Bloque Titulo(string texto, int nivel = 1) => new(TipoBloque.Titulo, texto, nivel);
    private static Bloque Texto(string texto) => new(TipoBloque.Texto, texto);

    private static DocumentoExtraido Documento(params PaginaExtraida[] paginas) => new(paginas, "es", 12, [], []);

    /// <summary>Oracion de 11 palabras (16 tokens aproximados), numerada para reconocerla.</summary>
    private static string Oracion(int n) => $"La oración número {n} describe el turismo rural de la zona.";

    private static string Parrafo(int desde, int cantidad) =>
        string.Join(" ", Enumerable.Range(desde, cantidad).Select(Oracion));

    [Fact]
    public void Divide_oraciones_sin_cortar_abreviaturas_ni_iniciales()
    {
        var oraciones = Fragmentador.DividirOraciones(
            "El Dr. Pérez llegó. Luego citó a Hernández, R. (2014). ¿Qué dijo? Nada, según la pág. 12 del informe.");

        Assert.Equal(["El Dr. Pérez llegó.", "Luego citó a Hernández, R. (2014).", "¿Qué dijo?", "Nada, según la pág. 12 del informe."], oraciones);
    }

    [Fact]
    public void Cada_seccion_empieza_un_fragmento_nuevo_con_su_ruta()
    {
        var doc = Documento(new PaginaExtraida(1, [
            Titulo("1. Introducción"),
            Texto(Parrafo(1, 2)),
            Titulo("1.1 Antecedentes", 2),
            Texto(Parrafo(3, 2)),
            Titulo("2. Metodología"),
            Texto(Parrafo(5, 2)),
        ]));

        var f = Fragmentador.Fragmentar(doc, Contexto).Fragmentos;

        Assert.Equal(3, f.Count);
        Assert.Equal(["1. Introducción", "1. Introducción > 1.1 Antecedentes", "2. Metodología"], f.Select(x => x.Seccion));
        Assert.Contains("número 3", f[1].Texto);
        Assert.DoesNotContain("número 2", f[1].Texto); // sin solapamiento entre secciones
        Assert.Equal([0, 1, 2], f.Select(x => x.Indice));
    }

    [Fact]
    public void Corta_por_tamano_con_solapamiento_de_la_ultima_oracion()
    {
        // 12 oraciones de 16 tokens: entran 3 por fragmento (48 <= 60) y la ultima se repite en el siguiente.
        var doc = Documento(new PaginaExtraida(1, [Titulo("Resultados"), Texto(Parrafo(1, 12))]));

        var f = Fragmentador.Fragmentar(doc, Contexto).Fragmentos;

        Assert.True(f.Count >= 3);
        Assert.All(f, x => Assert.True(x.Tokens <= Opciones.TokensObjetivo + Opciones.TokensSolapamiento));
        for (var i = 1; i < f.Count; i++)
        {
            var ultimaDelAnterior = Fragmentador.DividirOraciones(f[i - 1].Texto)[^1];
            Assert.StartsWith(ultimaDelAnterior, f[i].Texto);
        }
        Assert.Contains("número 12", f[^1].Texto);
    }

    [Fact]
    public void Registra_las_paginas_que_abarca_cada_fragmento()
    {
        var doc = Documento(
            new PaginaExtraida(3, [Titulo("Marco teórico"), Texto(Parrafo(1, 2))]),
            new PaginaExtraida(4, [Texto(Parrafo(3, 1))]));

        var f = Assert.Single(Fragmentador.Fragmentar(doc, Contexto).Fragmentos);

        Assert.Equal(3, f.PaginaInicio);
        Assert.Equal(4, f.PaginaFin);
        Assert.Equal(TipoChunk.Fragmento, f.Tipo);
    }

    [Fact]
    public void No_usa_indice_ni_bibliografia()
    {
        var doc = Documento(new PaginaExtraida(1, [
            new Bloque(TipoBloque.Indice, "1. Introducción ........ 3"),
            Titulo("Introducción"),
            Texto(Parrafo(1, 2)),
            new Bloque(TipoBloque.Bibliografia, "Bianchi, J. (2007). Historia de Rafaela. Rafaela: Editorial local."),
        ]));

        var f = Assert.Single(Fragmentador.Fragmentar(doc, Contexto).Fragmentos);

        Assert.DoesNotContain("Bianchi", f.Texto);
        Assert.DoesNotContain("........", f.Texto);
    }

    [Fact]
    public void Descarta_tablas_numericas()
    {
        var doc = Documento(new PaginaExtraida(1, [
            Titulo("Resultados"),
            Texto(Parrafo(1, 2)),
            Titulo("Tabla 3"),
            Texto("2019 2020 2021 1.234 5.678 9.012 3.456 7.890 1.122 3.344 5.566 7.788 9.900 1.010 2.020 3.030"),
        ]));

        var resultado = Fragmentador.Fragmentar(doc, Contexto);

        Assert.Single(resultado.Fragmentos);
        Assert.Contains(resultado.Descartados, d => d.StartsWith("Tabla numérica"));
    }

    [Fact]
    public void El_ultimo_fragmento_muy_corto_se_une_al_anterior()
    {
        // 4 oraciones de 16 tokens: las 3 primeras llenan un fragmento y la cuarta (16 < 20) quedaria sola.
        var fragmentador = new Fragmentador(new ContadorTokensAproximado(), new OpcionesFragmentacion
        {
            TokensObjetivo = 60, TokensSolapamiento = 20, TokensMinimos = 20, TokensMaximosOracion = 50,
        });
        var doc = Documento(new PaginaExtraida(1, [Titulo("Conclusiones"), Texto(Parrafo(1, 4))]));

        var f = Assert.Single(fragmentador.Fragmentar(doc, Contexto).Fragmentos);

        Assert.EndsWith(Oracion(4), f.Texto);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(f.Texto, "número 3 ")); // sin repetir el solapamiento
    }

    [Fact]
    public void El_encabezado_lleva_proyecto_anio_carrera_y_seccion()
    {
        var doc = Documento(new PaginaExtraida(1, [Titulo("2. Metodología"), Texto(Parrafo(1, 2))]));

        var f = Assert.Single(Fragmentador.Fragmentar(doc, Contexto).Fragmentos);

        Assert.Equal("Proyecto: Turismo rural en Ramona (2024)\nCarrera: LIC. EN TURISMO\nSección: 2. Metodología", f.Contexto);
        Assert.StartsWith(f.Contexto + "\n\n", f.TextoParaEmbedding);
        Assert.DoesNotContain("Metodología", f.Texto); // el titulo va en el encabezado, no en el texto citado
    }

    [Fact]
    public void Separa_parrafos_con_salto_de_linea()
    {
        var doc = Documento(new PaginaExtraida(1, [Titulo("Introducción"), Texto(Oracion(1)), Texto(Oracion(2))]));

        var f = Assert.Single(Fragmentador.Fragmentar(doc, Contexto).Fragmentos);

        Assert.Equal(Oracion(1) + "\n" + Oracion(2), f.Texto);
    }

    [Fact]
    public void Corta_por_palabras_las_oraciones_enormes()
    {
        var enorme = string.Join(" ", Enumerable.Repeat("dato", 100)); // 140 tokens, sin puntos
        var doc = Documento(new PaginaExtraida(1, [Titulo("Anexo"), Texto(enorme)]));

        var f = Fragmentador.Fragmentar(doc, Contexto).Fragmentos;

        Assert.True(f.Count >= 2);
        Assert.All(f, x => Assert.True(x.Tokens <= Opciones.TokensObjetivo + Opciones.TokensSolapamiento));
    }

    [Theory]
    [InlineData("126 131 135 136 136 140 141 145", "Tabla numérica")]
    [InlineData("Introducción ......... 3 Marco ......... 7 Metodología ......... 12", "Resto de índice")]
    [InlineData("Fecha Fecha", "Demasiado corto")]
    [InlineData("El turismo rural creció en la región durante el período analizado según las encuestas.", null)]
    public void Clasifica_el_ruido(string texto, string? motivo) =>
        Assert.Equal(motivo, Fragmentador.MotivoRuido(texto));
}

public class FichaProyectoTests
{
    private static readonly DateOnly Hoy = new(2026, 12, 13);

    private static Proyecto Proyecto(DateOnly? fin = null, string? resumen = null) => new()
    {
        IdInv = 48,
        Titulo = "Turismo rural en Ramona",
        TipoProyecto = "PIIN",
        Convocatoria = 2024,
        Carreras = ["LIC. EN TURISMO"],
        Director = "Zenobi, Román",
        Integrantes = ["Pérez, Juan", "Gómez, Ana"],
        FechaInicio = new DateOnly(2024, 3, 1),
        FechaFin = fin,
        Resumen = resumen,
    };

    [Fact]
    public void Arma_la_ficha_con_los_metadatos()
    {
        var f = FichaProyecto.Construir(Proyecto(new DateOnly(2025, 12, 31), "Resumen: Se estudia el turismo rural."), true, Hoy,
            new ContadorTokensAproximado());

        Assert.Equal(TipoChunk.Ficha, f.Tipo);
        Assert.Null(f.PaginaInicio);
        Assert.Equal(FichaProyecto.Seccion, f.Seccion);
        Assert.Contains("Proyecto de investigación: Turismo rural en Ramona", f.Texto);
        Assert.Contains("Director: Zenobi, Román", f.Texto);
        Assert.Contains("Integrantes: Pérez, Juan; Gómez, Ana", f.Texto);
        Assert.Contains("Período: 03/2024 a 12/2025", f.Texto);
        Assert.Contains("Resumen: Se estudia el turismo rural.", f.Texto); // sin "Resumen: Resumen:"
        Assert.Contains("Estado: Finalizado, con informe final.", f.Texto);
    }

    [Fact]
    public void Solo_dice_en_curso_si_la_fecha_de_fin_no_paso()
    {
        Assert.StartsWith("En curso (finaliza en 06/2027)", FichaProyecto.Estado(Proyecto(new DateOnly(2027, 6, 30)), false, Hoy));
        Assert.StartsWith("Sin informe final cargado (la fecha de finalización era 12/2025)",
            FichaProyecto.Estado(Proyecto(new DateOnly(2025, 12, 31)), false, Hoy));
        Assert.Equal("Sin informe final cargado.", FichaProyecto.Estado(Proyecto(), false, Hoy));
        Assert.Equal("Finalizado, con informe final.", FichaProyecto.Estado(Proyecto(), true, Hoy));
    }

    [Fact]
    public void Enmascara_datos_personales_del_resumen()
    {
        var f = FichaProyecto.Construir(Proyecto(resumen: "Consultas a director@ucse.edu.ar"), false, Hoy, new ContadorTokensAproximado());

        Assert.Contains("Consultas a [email]", f.Texto);
    }
}
