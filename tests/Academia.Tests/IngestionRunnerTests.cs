using Academia.Domain;
using Academia.Ingestion;
using Academia.Tests.Soporte;

namespace Academia.Tests;

public class IngestionRunnerTests : IDisposable
{
    private readonly Escenario _e = new();
    public void Dispose() => _e.Dispose();

    [Fact]
    public async Task Informe_final_nuevo_se_copia_y_queda_pendiente_sin_tocar_el_original()
    {
        var ruta = _e.EscribirPdf("informe final.pdf", "contenido A");
        _e.Actividad(100, ruta);

        var r = await _e.CorrerAsync();

        Assert.Equal(CodigoSalida.Ok, r.Codigo);
        var doc = Assert.Single(_e.Repo.Documentos.Values);
        Assert.Equal(EstadoDocumento.Pendiente, doc.Estado);
        Assert.Equal(1, doc.Version);
        Assert.Equal(10, doc.IdInv);
        Assert.Equal("/pdf/informe final.pdf", doc.RutaPdfSitio);
        Assert.Equal("informe final.pdf", doc.NombreArchivo);
        Assert.Equal(Escenario.Sha256("contenido A"), doc.HashSha256);
        Assert.Equal("contenido A", File.ReadAllText(doc.RutaCopia!));
        Assert.StartsWith(Path.Combine(_e.Datos, "documentos"), doc.RutaCopia);
        Assert.True(File.Exists(Path.Combine(_e.CarpetaPdf, "informe final.pdf")), "El PDF del sitio no debe moverse.");

        var corrida = Assert.Single(_e.Repo.Corridas);
        Assert.Equal(1, corrida.Nuevos);
        Assert.Equal(ResultadoArchivo.Nuevo, Assert.Single(corrida.Detalles).Resultado);
        Assert.Equal(["FINALIZACION"], _e.Fuente.TiposPedidos.Single());
        Assert.Empty(Directory.GetFiles(Path.Combine(_e.Datos, "tmp")));
    }

    [Fact]
    public async Task La_ruta_publica_usa_el_nombre_real_del_archivo_en_disco()
    {
        _e.EscribirPdf("Informe INICIACIÃ“N.pdf", "x"); // en disco con mojibake
        _e.Actividad(100, "/pdf/Informe INICIACIÓN.pdf"); // en la base, bien escrito

        await _e.CorrerAsync();

        var doc = _e.Repo.Documentos[100];
        Assert.Equal("/pdf/Informe INICIACIÓN.pdf", doc.RutaPdfSitio);
        Assert.Equal("/pdf/Informe INICIACIÃ“N.pdf", doc.RutaPublica);
        Assert.Equal("http://localhost/investigacion/pdf/Informe%20INICIACI%C3%83%E2%80%9CN.pdf#page=3",
            EnlacesPdf.Construir(EnlacesPdf.UrlBasePorDefecto, doc, 3));
    }

    [Theory]
    [InlineData("/pdf/Informe Final.pdf", 12, "http://localhost/investigacion/pdf/Informe%20Final.pdf#page=12")]
    [InlineData("/pdf/a.pdf", null, "http://localhost/investigacion/pdf/a.pdf")]
    [InlineData("pdf\\Gestión #1.pdf", 1, "http://localhost/investigacion/pdf/Gesti%C3%B3n%20%231.pdf#page=1")]
    public void Enlace_al_pdf_con_pagina(string ruta, int? pagina, string esperado) =>
        Assert.Equal(esperado, EnlacesPdf.Construir("http://localhost/investigacion/", ruta, pagina));

    [Fact]
    public async Task Segunda_corrida_sin_cambios_no_relee_ni_registra_novedades()
    {
        _e.Actividad(100, _e.EscribirPdf("a.pdf", "A"));
        await _e.CorrerAsync();
        var guardados = _e.Repo.Guardados;

        var r = await _e.CorrerAsync(ModoCorrida.Vigilancia);

        Assert.Equal(CodigoSalida.Ok, r.Codigo);
        Assert.Equal(1, r.Corrida!.SinCambios);
        Assert.False(r.Corrida.TieneNovedades);
        Assert.Equal(guardados, _e.Repo.Guardados);
        Assert.Single(_e.Repo.Corridas); // en vigilancia, sin novedades no se registra la corrida
    }

    [Fact]
    public async Task Pdf_modificado_sube_version_reemplaza_la_copia_y_borra_el_contenido_indexado()
    {
        var ruta = _e.EscribirPdf("a.pdf", "version 1");
        _e.Actividad(100, ruta);
        await _e.CorrerAsync();
        var doc = _e.Repo.Documentos[100];
        var copiaAnterior = doc.RutaCopia!;
        doc.Estado = EstadoDocumento.Indexado; // como si los pasos 2-5 ya lo hubieran indexado
        doc.TotalChunks = 42;

        _e.EscribirPdf("a.pdf", "version 2 mas larga", TimeSpan.FromMinutes(5));
        var r = await _e.CorrerAsync();

        Assert.Equal(1, r.Corrida!.Modificados);
        Assert.Equal(2, doc.Version);
        Assert.Equal(EstadoDocumento.Pendiente, doc.Estado);
        Assert.Null(doc.TotalChunks);
        Assert.Equal("version 2 mas larga", File.ReadAllText(doc.RutaCopia!));
        Assert.False(File.Exists(copiaAnterior));
        Assert.Contains(doc.DocumentoId, _e.Repo.ContenidoBorrado);
    }

    [Fact]
    public async Task Archivo_tocado_con_el_mismo_contenido_no_cambia_de_version()
    {
        _e.Actividad(100, _e.EscribirPdf("a.pdf", "igual"));
        await _e.CorrerAsync();

        _e.EscribirPdf("a.pdf", "igual", TimeSpan.FromMinutes(5)); // otra fecha, mismo contenido
        var r = await _e.CorrerAsync();

        Assert.Equal(1, r.Corrida!.SinCambios);
        Assert.Equal(1, _e.Repo.Documentos[100].Version);
        Assert.Empty(_e.Repo.ContenidoBorrado);
    }

    [Fact]
    public async Task Mismo_contenido_con_otro_nombre_se_registra_como_duplicado()
    {
        _e.Actividad(100, _e.EscribirPdf("Informe Final.pdf", "mismo pdf"));
        _e.Actividad(101, _e.EscribirPdf("investigacion_20_101.pdf", "mismo pdf"), idInv: 20);

        var r = await _e.CorrerAsync();

        Assert.Equal(CodigoSalida.Ok, r.Codigo);
        var original = _e.Repo.Documentos[100];
        var duplicado = _e.Repo.Documentos[101];
        Assert.Equal(EstadoDocumento.Pendiente, original.Estado);
        Assert.Equal(EstadoDocumento.Duplicado, duplicado.Estado);
        Assert.Equal(original.DocumentoId, duplicado.DuplicadoDe);
        Assert.Null(duplicado.RutaCopia);
        Assert.Single(Directory.GetFiles(Path.Combine(_e.Datos, "documentos")));
    }

    [Fact]
    public async Task Si_se_da_de_baja_el_original_el_duplicado_se_reactiva()
    {
        _e.Actividad(100, _e.EscribirPdf("a.pdf", "mismo"));
        _e.Actividad(101, _e.EscribirPdf("b.pdf", "mismo"), idInv: 20);
        await _e.CorrerAsync();

        _e.Fuente.Actividades.RemoveAll(a => a.IdAct == 100);
        var r = await _e.CorrerAsync();

        Assert.Equal(1, r.Corrida!.Bajas);
        Assert.Equal(1, r.Corrida.Reactivados);
        Assert.Equal(EstadoDocumento.Baja, _e.Repo.Documentos[100].Estado);
        Assert.Equal(EstadoDocumento.Pendiente, _e.Repo.Documentos[101].Estado);
        Assert.True(File.Exists(_e.Repo.Documentos[101].RutaCopia));
    }

    [Fact]
    public async Task Actividad_eliminada_en_el_sistema_da_de_baja_el_documento()
    {
        _e.Actividad(100, _e.EscribirPdf("a.pdf", "A"));
        _e.Actividad(200, _e.EscribirPdf("b.pdf", "B"));
        await _e.CorrerAsync();
        var copia = _e.Repo.Documentos[100].RutaCopia!;

        _e.Fuente.Actividades.RemoveAll(a => a.IdAct == 100);
        var r = await _e.CorrerAsync();

        var doc = _e.Repo.Documentos[100];
        Assert.Equal(1, r.Corrida!.Bajas);
        Assert.Equal(EstadoDocumento.Baja, doc.Estado);
        Assert.Null(doc.RutaCopia);
        Assert.False(File.Exists(copia));
        Assert.Contains(doc.DocumentoId, _e.Repo.ContenidoBorrado);
        Assert.True(File.Exists(Path.Combine(_e.CarpetaPdf, "a.pdf")));
    }

    [Fact]
    public async Task Si_el_origen_no_devuelve_nada_y_hay_documentos_activos_se_aborta_sin_dar_de_baja()
    {
        _e.Actividad(100, _e.EscribirPdf("a.pdf", "A"));
        await _e.CorrerAsync();

        _e.Fuente.Actividades.Clear();
        var r = await _e.CorrerAsync();

        Assert.Equal(CodigoSalida.Fallida, r.Codigo);
        Assert.Equal(EstadoDocumento.Pendiente, _e.Repo.Documentos[100].Estado);
        Assert.Equal(EstadoCorrida.Fallida, _e.Repo.Corridas.Last().Estado);
    }

    [Fact]
    public async Task Archivo_faltante_queda_en_error_sin_repetir_novedad_y_se_reactiva_al_aparecer()
    {
        _e.Actividad(100, "/pdf/no-existe.pdf");

        var r1 = await _e.CorrerAsync(ModoCorrida.Vigilancia);
        Assert.Equal(CodigoSalida.ConErrores, r1.Codigo);
        var doc = _e.Repo.Documentos[100];
        Assert.Equal(EstadoDocumento.Error, doc.Estado);
        Assert.Contains("No se encontro", doc.Motivo);
        Assert.Single(_e.Repo.Corridas);

        var r2 = await _e.CorrerAsync(ModoCorrida.Vigilancia);
        Assert.Equal(1, r2.Corrida!.Errores);
        Assert.False(r2.Corrida.TieneNovedades);
        Assert.Single(_e.Repo.Corridas); // el mismo error no se vuelve a registrar

        _e.EscribirPdf("no-existe.pdf", "ahora si");
        var r3 = await _e.CorrerAsync(ModoCorrida.Vigilancia);
        Assert.Equal(1, r3.Corrida!.Reactivados);
        Assert.Equal(EstadoDocumento.Pendiente, doc.Estado);
        Assert.Null(doc.Motivo);
    }

    [Fact]
    public async Task Documentos_word_se_ignoran_en_el_piloto()
    {
        _e.Actividad(100, _e.EscribirPdf("informe.docx", "word"));

        var r = await _e.CorrerAsync();

        Assert.Equal(CodigoSalida.Ok, r.Codigo);
        Assert.Equal(1, r.Corrida!.Ignorados);
        Assert.Empty(_e.Repo.Documentos);
    }

    [Fact]
    public async Task Archivo_recien_modificado_se_deja_para_la_proxima_corrida()
    {
        _e.Actividad(100, _e.EscribirPdf("subiendo.pdf", "parcial", TimeSpan.FromSeconds(2)));

        var r = await _e.CorrerAsync();

        Assert.Equal(1, r.Corrida!.EnUso);
        Assert.Empty(_e.Repo.Documentos);

        _e.Reloj.Avanzar(TimeSpan.FromMinutes(1));
        var r2 = await _e.CorrerAsync();
        Assert.Equal(1, r2.Corrida!.Nuevos);
    }

    [Fact]
    public async Task Archivo_con_fecha_futura_no_queda_bloqueado_como_en_uso()
    {
        _e.Actividad(100, _e.EscribirPdf("reloj-adelantado.pdf", "x", TimeSpan.FromHours(-3)));

        var r = await _e.CorrerAsync();

        Assert.Equal(1, r.Corrida!.Nuevos);
    }

    [Fact]
    public async Task Archivo_abierto_por_otro_proceso_se_considera_en_uso()
    {
        var ruta = _e.EscribirPdf("abierto.pdf", "x");
        _e.Actividad(100, ruta);

        await using (new FileStream(Path.Combine(_e.CarpetaPdf, "abierto.pdf"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var r = await _e.CorrerAsync();
            Assert.Equal(1, r.Corrida!.EnUso);
        }
        Assert.Empty(_e.Repo.Documentos);
    }

    [Fact]
    public async Task Ruta_que_escapa_del_sitio_es_un_error()
    {
        _e.Actividad(100, "/pdf/../../secreto.pdf");

        var r = await _e.CorrerAsync();

        Assert.Equal(CodigoSalida.ConErrores, r.Codigo);
        Assert.Contains("fuera de la carpeta del sitio", _e.Repo.Documentos[100].Motivo);
    }

    [Fact]
    public async Task Otra_corrida_en_curso_devuelve_codigo_2()
    {
        _e.Bloqueo = new BloqueoOcupado();

        var r = await _e.CorrerAsync();

        Assert.Equal(CodigoSalida.CorridaEnCurso, r.Codigo);
        Assert.Null(r.Corrida);
        Assert.Empty(_e.Fuente.TiposPedidos);
    }

    [Fact]
    public async Task Cambio_de_fecha_de_la_actividad_sin_cambio_de_archivo_se_guarda()
    {
        var ruta = _e.EscribirPdf("a.pdf", "A");
        _e.Actividad(100, ruta);
        await _e.CorrerAsync();

        _e.Fuente.Actividades[0] = _e.Fuente.Actividades[0] with { Fecha = new DateOnly(2026, 3, 1) };
        var r = await _e.CorrerAsync();

        Assert.Equal(1, r.Corrida!.SinCambios);
        Assert.Equal(new DateOnly(2026, 3, 1), _e.Repo.Documentos[100].FechaActividad);
    }
}
