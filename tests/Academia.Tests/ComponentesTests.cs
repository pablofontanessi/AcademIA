using Academia.Infrastructure.Origen;
using Academia.Ingestion;

namespace Academia.Tests;

public class ResolvedorRutasTests : IDisposable
{
    private readonly string _raiz = Path.Combine(Path.GetTempPath(), "academia-tests", Guid.NewGuid().ToString("N"), "investigacion");

    public ResolvedorRutasTests() => Directory.CreateDirectory(Path.Combine(_raiz, "pdf"));
    public void Dispose() => Directory.Delete(Path.GetDirectoryName(_raiz)!, true);

    private string Crear(string nombre)
    {
        var ruta = Path.Combine(_raiz, "pdf", nombre);
        File.WriteAllText(ruta, "x");
        return ruta;
    }

    [Fact]
    public void Resuelve_la_ruta_de_la_base_contra_la_carpeta_del_sitio()
    {
        var esperado = Crear("Informe Final 2023.pdf");
        Assert.Equal(esperado, new ResolvedorRutas(_raiz).Resolver("/pdf/Informe Final 2023.pdf"));
    }

    [Fact]
    public void Encuentra_archivos_guardados_con_mojibake_en_disco()
    {
        var esperado = Crear("Formulario INICIACIÃ“N.pdf"); // asi quedo en disco
        Assert.Equal(esperado, new ResolvedorRutas(_raiz).Resolver("/pdf/Formulario INICIACIÓN.pdf"));
    }

    [Fact]
    public void Encuentra_archivos_cuando_la_base_tiene_el_mojibake()
    {
        var esperado = Crear("Gestión turística.pdf");
        Assert.Equal(esperado, new ResolvedorRutas(_raiz).Resolver("/pdf/GestiÃ³n turÃ­stica.pdf"));
    }

    [Fact]
    public void Encuentra_archivos_con_acentos_descompuestos()
    {
        var esperado = Crear("Iniciación.pdf"); // NFD, como "Iniciacio&#769;n"
        Assert.Equal(esperado, new ResolvedorRutas(_raiz).Resolver("/pdf/Iniciación.pdf"));
    }

    [Fact]
    public void Devuelve_null_si_no_existe() =>
        Assert.Null(new ResolvedorRutas(_raiz).Resolver("/pdf/no-esta.pdf"));

    [Fact]
    public void Rechaza_rutas_que_salen_del_sitio() =>
        Assert.Throws<RutaFueraDelSitioException>(() => new ResolvedorRutas(_raiz).Resolver("/pdf/../../../Windows/win.ini"));
}

public class CopiadorYBloqueoTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "academia-tests", Guid.NewGuid().ToString("N"));

    public CopiadorYBloqueoTests() => Directory.CreateDirectory(_dir);
    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public async Task Copia_y_calcula_el_sha256_en_una_sola_lectura()
    {
        var origen = Path.Combine(_dir, "a.pdf");
        await File.WriteAllTextAsync(origen, "hola");

        var r = await CopiadorDocumentos.CopiarConHashAsync(origen, Path.Combine(_dir, "tmp"), CancellationToken.None);

        // sha256("hola")
        Assert.Equal("b221d9dbb083a7f33428d7c2a3c3198ae925614d70210e28716ccaa7cd4ddb79", r.HashSha256);
        Assert.Equal(4, r.TamanoBytes);
        Assert.Equal("hola", await File.ReadAllTextAsync(r.RutaTemporal));
    }

    [Fact]
    public async Task Archivo_bloqueado_lanza_ArchivoEnUso()
    {
        var origen = Path.Combine(_dir, "b.pdf");
        await File.WriteAllTextAsync(origen, "x");
        await using var abierto = new FileStream(origen, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        await Assert.ThrowsAsync<ArchivoEnUsoException>(() =>
            CopiadorDocumentos.CopiarConHashAsync(origen, Path.Combine(_dir, "tmp"), CancellationToken.None));
        Assert.Empty(Directory.Exists(Path.Combine(_dir, "tmp")) ? Directory.GetFiles(Path.Combine(_dir, "tmp")) : []);
    }

    [Fact]
    public void El_bloqueo_de_corrida_es_exclusivo_y_se_libera()
    {
        var bloqueo = new FileRunLock(Path.Combine(_dir, ".ingesta.lock"));

        using (var primero = bloqueo.IntentarAdquirir())
        {
            Assert.NotNull(primero);
            Assert.Null(bloqueo.IntentarAdquirir());
        }

        using var otraVez = bloqueo.IntentarAdquirir();
        Assert.NotNull(otraVez);
    }
}

public class NormalizadorOrigenTests
{
    [Theory]
    [InlineData("GONZALEZ VERHEUST,", "MARIA CRISTINA", "GONZALEZ VERHEUST, MARIA CRISTINA")]
    [InlineData("Zenobi", null, "Zenobi")]
    [InlineData("", "Roman", "Roman")]
    [InlineData("  ", "  ", null)]
    public void Arma_el_nombre_de_una_persona(string? apellido, string? nombre, string? esperado) =>
        Assert.Equal(esperado, NormalizadorOrigen.Persona(apellido, nombre));

    [Fact]
    public void Fechas_cero_de_mysql_son_null()
    {
        Assert.Null(NormalizadorOrigen.Fecha(DateTime.MinValue));
        Assert.Null(NormalizadorOrigen.Fecha(null));
        Assert.Equal(new DateOnly(2012, 2, 2), NormalizadorOrigen.Fecha(new DateTime(2012, 2, 2)));
    }

    [Fact]
    public void Carrera_cero_es_sin_carrera()
    {
        Assert.Null(NormalizadorOrigen.Codigo(0));
        Assert.Null(NormalizadorOrigen.Codigo(DBNull.Value));
        Assert.Equal(447, NormalizadorOrigen.Codigo((short)447));
    }

    [Theory]
    [InlineData("TECNICATURA UNIV. EN ACOMPA&NtildeANTE  TERAPEUTICO", "TECNICATURA UNIV. EN ACOMPAÑANTE TERAPEUTICO")]
    [InlineData("DURANTE EL A&NTILDEO 2010", "DURANTE EL AÑO 2010")]
    [InlineData("LA ENSE&NtildeANZA DE LA FISICA", "LA ENSEÑANZA DE LA FISICA")]
    [InlineData("investigaci&oacute;n en el a&ntilde;o", "investigación en el año")]
    [InlineData("ling&uuml;&iacute;stica &amp; I&D", "lingüística & I&D")]
    public void Decodifica_entidades_html_de_la_base(string entrada, string esperado) =>
        Assert.Equal(esperado, NormalizadorOrigen.Linea(entrada));

    [Theory]
    [InlineData("ROLES DE GÃ©NERO Y SU RELACIÃ³N", "ROLES DE GÉNERO Y SU RELACIÓN")]
    [InlineData("DESEMPEÃ±O COGNITIVO", "DESEMPEÑO COGNITIVO")]
    [InlineData("FEDERALISMO FISCAL - Â¿QUE ROL?", "FEDERALISMO FISCAL - ¿QUE ROL?")]
    [InlineData("LUDOPATÃ­A ONLINE", "LUDOPATÍA ONLINE")]
    [InlineData("relaciÃ³n entre hÃ¡bitos", "relación entre hábitos")]
    [InlineData("Una RelaciÃ³n", "Una Relación")]
    [InlineData("el â€œcasoâ€\u009D de estudio", "el “caso” de estudio")]
    [InlineData("Investigación ya bien guardada: CAPÍTULO Ñandú", "Investigación ya bien guardada: CAPÍTULO Ñandú")]
    public void Repara_texto_utf8_guardado_como_latin1(string entrada, string esperado) =>
        Assert.Equal(esperado, NormalizadorOrigen.Linea(entrada));

    [Theory]
    [InlineData("/pdf/a.pdf", "/pdf/a.pdf")]
    [InlineData(" pdf\\a.pdf ", "/pdf/a.pdf")]
    public void Normaliza_rutas(string entrada, string esperado) =>
        Assert.Equal(esperado, NormalizadorOrigen.RutaPdf(entrada));
}
