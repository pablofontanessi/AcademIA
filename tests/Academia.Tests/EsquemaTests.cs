using Academia.Infrastructure;
using Academia.Infrastructure.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Academia.Tests;

/// <summary>Verifica el esquema generado para PostgreSQL sin necesitar una base.</summary>
public class EsquemaTests
{
    private static string Script()
    {
        using var db = new AcademiaDbContext(DependencyInjection.OpcionesDbContext("Host=localhost;Database=x;Username=x;Password=x"));
        return db.Database.GenerateCreateScript();
    }

    [Theory]
    [InlineData("CREATE EXTENSION IF NOT EXISTS vector")]
    [InlineData("CREATE EXTENSION IF NOT EXISTS unaccent")]
    [InlineData("embedding vector(1024)")]
    [InlineData("USING hnsw (embedding vector_cosine_ops)")]
    [InlineData("tsv tsvector GENERATED ALWAYS AS (to_tsvector('es_unaccent', contexto || ' ' || texto)) STORED")]
    [InlineData("tipo IN ('fragmento', 'ficha')")]
    [InlineData("CREATE UNIQUE INDEX ux_chunks_ficha_por_proyecto ON chunks (id_inv) WHERE tipo = 'ficha'")]
    [InlineData("REFERENCES proyectos (id_inv) ON DELETE CASCADE")]
    [InlineData("CREATE UNIQUE INDEX \"IX_documentos_id_act\" ON documentos (id_act)")]
    [InlineData("CREATE INDEX \"IX_documentos_hash_sha256\" ON documentos (hash_sha256)")] // no unico: puede haber duplicados
    [InlineData("estado IN ('pendiente', 'indexado', 'error', 'duplicado', 'baja')")]
    [InlineData("REFERENCES documentos (documento_id) ON DELETE CASCADE")]
    [InlineData("USING gin (palabras_clave)")]
    public void El_esquema_contiene(string fragmento) =>
        Assert.Contains(fragmento, Script());

    [Fact]
    public void No_se_copian_datos_de_contacto_del_director()
    {
        var script = Script();
        Assert.DoesNotContain("telefono", script);
        Assert.DoesNotContain("mail", script);
    }

    [Theory]
    [InlineData("IdInv", "id_inv")]
    [InlineData("HashSha256", "hash_sha256")]
    [InlineData("DocumentoId", "documento_id")]
    [InlineData("SinCambios", "sin_cambios")]
    [InlineData("EnUso", "en_uso")]
    public void Snake_case(string entrada, string esperado) =>
        Assert.Equal(esperado, AcademiaDbContext.SnakeCase(entrada));

    [Fact]
    public void La_migracion_inicial_crea_la_configuracion_de_texto_antes_de_las_tablas()
    {
        using var db = new AcademiaDbContext(DependencyInjection.OpcionesDbContext("Host=localhost;Database=x;Username=x;Password=x"));
        Assert.StartsWith("20261210214109_Inicial", db.Database.GetMigrations().First());
        var migrador = db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>();
        var sql = migrador.GenerateScript();
        var config = sql.IndexOf("CREATE TEXT SEARCH CONFIGURATION es_unaccent", StringComparison.Ordinal);
        var chunks = sql.IndexOf("CREATE TABLE chunks", StringComparison.Ordinal);
        Assert.True(config >= 0 && config < chunks);
    }

    [Fact]
    public void La_migracion_del_paso_3_agrega_contexto_antes_de_recrear_la_columna_tsv()
    {
        using var db = new AcademiaDbContext(DependencyInjection.OpcionesDbContext("Host=localhost;Database=x;Username=x;Password=x"));
        var migrador = db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>();
        var sql = migrador.GenerateScript("20261210214109_Inicial", "20261213213856_Paso3FichasYContexto");
        var contexto = sql.IndexOf("ADD contexto text", StringComparison.Ordinal);
        var tsv = sql.IndexOf("ADD tsv tsvector", StringComparison.Ordinal);
        Assert.True(contexto >= 0 && contexto < tsv);
    }
}
