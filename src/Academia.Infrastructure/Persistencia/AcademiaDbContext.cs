using System.Text;
using Academia.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Academia.Infrastructure.Persistencia;

/// <summary>
/// Indice de AcademIA en PostgreSQL + pgvector.
/// proyectos (1) -> documentos (N) -> paginas / chunks (N).
/// </summary>
public class AcademiaDbContext(DbContextOptions<AcademiaDbContext> options) : DbContext(options)
{
    /// <summary>Configuracion de busqueda de texto: espanol sin acentos (creada en la migracion inicial).</summary>
    public const string ConfiguracionTexto = "es_unaccent";

    public DbSet<Proyecto> Proyectos => Set<Proyecto>();
    public DbSet<Documento> Documentos => Set<Documento>();
    public DbSet<Pagina> Paginas => Set<Pagina>();
    public DbSet<Chunk> Chunks => Set<Chunk>();
    public DbSet<Corrida> Corridas => Set<Corrida>();
    public DbSet<CorridaDetalle> CorridaDetalles => Set<CorridaDetalle>();

    protected override void OnModelCreating(ModelBuilder mb)
    {
        mb.HasPostgresExtension("vector");
        mb.HasPostgresExtension("unaccent");

        mb.Entity<Proyecto>(e =>
        {
            e.ToTable("proyectos");
            e.HasKey(p => p.IdInv);
            e.Property(p => p.IdInv).ValueGeneratedNever();
            e.Property(p => p.Titulo).IsRequired();
            e.Property(p => p.TipoProyecto).HasMaxLength(50);
            e.HasIndex(p => p.TipoProyecto);
            e.HasIndex(p => p.Convocatoria);
            e.HasIndex(p => p.CodigosCarrera).HasMethod("gin");
            e.HasIndex(p => p.PalabrasClave).HasMethod("gin");
        });

        mb.Entity<Documento>(e =>
        {
            e.ToTable("documentos", t =>
            {
                t.HasCheckConstraint("ck_documentos_estado", CheckEnum<EstadoDocumento>("estado"));
                t.HasCheckConstraint("ck_documentos_version", "version >= 1");
            });
            e.HasKey(d => d.DocumentoId);
            e.Property(d => d.DocumentoId).ValueGeneratedNever();
            e.HasIndex(d => d.IdAct).IsUnique();
            e.HasIndex(d => d.IdInv);
            e.HasIndex(d => d.Estado);
            e.HasIndex(d => d.HashSha256);
            e.Property(d => d.TipoActividad).HasMaxLength(30);
            e.Property(d => d.HashSha256).HasMaxLength(64);
            e.Property(d => d.Idioma).HasMaxLength(5);
            e.Property(d => d.ModeloEmbedding).HasMaxLength(100);
            e.Property(d => d.Estado).HasMaxLength(20).HasConversion(new EnumSnakeConverter<EstadoDocumento>());
            e.HasOne(d => d.Proyecto).WithMany(p => p.Documentos).HasForeignKey(d => d.IdInv).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Documento>().WithMany().HasForeignKey(d => d.DuplicadoDe).OnDelete(DeleteBehavior.SetNull);
            e.Ignore(d => d.TieneContenidoPropio);
        });

        mb.Entity<Pagina>(e =>
        {
            e.ToTable("paginas");
            e.HasKey(p => new { p.DocumentoId, p.NumeroPagina });
            e.HasOne<Documento>().WithMany(d => d.Paginas).HasForeignKey(p => p.DocumentoId).OnDelete(DeleteBehavior.Cascade);
        });

        mb.Entity<Chunk>(e =>
        {
            e.ToTable("chunks", t =>
            {
                t.HasCheckConstraint("ck_chunks_tipo", CheckEnum<TipoChunk>("tipo"));
                // Un fragmento tiene documento y paginas; una ficha, ninguno de los dos.
                t.HasCheckConstraint("ck_chunks_paginas",
                    "(tipo = 'fragmento' AND documento_id IS NOT NULL AND pagina_inicio >= 1 AND pagina_fin >= pagina_inicio)" +
                    " OR (tipo = 'ficha' AND documento_id IS NULL AND pagina_inicio IS NULL AND pagina_fin IS NULL)");
            });
            e.HasKey(c => c.ChunkId);
            e.Property(c => c.ChunkId).UseIdentityAlwaysColumn();
            e.Property(c => c.Tipo).HasMaxLength(20).HasConversion(new EnumSnakeConverter<TipoChunk>());
            e.HasIndex(c => new { c.DocumentoId, c.Indice }).IsUnique();
            e.HasIndex(c => c.IdInv);
            e.HasIndex(c => c.IdInv, "ux_chunks_ficha_por_proyecto").IsUnique().HasFilter("tipo = 'ficha'");
            e.Property(c => c.Seccion).HasMaxLength(300);
            e.HasOne<Proyecto>().WithMany().HasForeignKey(c => c.IdInv).OnDelete(DeleteBehavior.Cascade);
            e.Property(c => c.Embedding).HasColumnType($"vector({Chunk.DimensionEmbedding})");
            e.HasIndex(c => c.Embedding)
                .HasMethod("hnsw")
                .HasOperators("vector_cosine_ops")
                .HasStorageParameter("m", 16)
                .HasStorageParameter("ef_construction", 64);
            e.HasGeneratedTsVectorColumn(c => c.Tsv!, ConfiguracionTexto, c => new { c.Contexto, c.Texto })
                .HasIndex(c => c.Tsv)
                .HasMethod("gin");
            e.HasOne<Documento>().WithMany(d => d.Chunks).HasForeignKey(c => c.DocumentoId).OnDelete(DeleteBehavior.Cascade);
        });

        mb.Entity<Corrida>(e =>
        {
            e.ToTable("corridas", t =>
            {
                t.HasCheckConstraint("ck_corridas_estado", CheckEnum<EstadoCorrida>("estado"));
                t.HasCheckConstraint("ck_corridas_modo", CheckEnum<ModoCorrida>("modo"));
            });
            e.HasKey(c => c.CorridaId);
            e.Property(c => c.CorridaId).UseIdentityAlwaysColumn();
            e.Property(c => c.Estado).HasMaxLength(20).HasConversion(new EnumSnakeConverter<EstadoCorrida>());
            e.Property(c => c.Modo).HasMaxLength(20).HasConversion(new EnumSnakeConverter<ModoCorrida>());
            e.HasIndex(c => c.Inicio);
            e.Ignore(c => c.TieneNovedades);
        });

        mb.Entity<CorridaDetalle>(e =>
        {
            e.ToTable("corrida_detalle", t => t.HasCheckConstraint("ck_corrida_detalle_resultado", CheckEnum<ResultadoArchivo>("resultado")));
            e.HasKey(d => d.Id);
            e.Property(d => d.Id).UseIdentityAlwaysColumn();
            e.Property(d => d.Resultado).HasMaxLength(20).HasConversion(new EnumSnakeConverter<ResultadoArchivo>());
            e.HasIndex(d => d.CorridaId);
            e.HasIndex(d => d.IdAct);
            e.HasOne<Corrida>().WithMany(c => c.Detalles).HasForeignKey(d => d.CorridaId).OnDelete(DeleteBehavior.Cascade);
        });

        // Columnas en snake_case (document_id, pagina_inicio, ...), como el resto del esquema.
        foreach (var entidad in mb.Model.GetEntityTypes())
            foreach (var propiedad in entidad.GetProperties())
                propiedad.SetColumnName(SnakeCase(propiedad.Name));
    }

    private static string CheckEnum<T>(string columna) where T : struct, Enum =>
        $"{columna} IN ({string.Join(", ", Enum.GetValues<T>().Select(v => $"'{SnakeCase(v.ToString())}'"))})";

    public static string SnakeCase(string nombre)
    {
        var sb = new StringBuilder(nombre.Length + 8);
        for (var i = 0; i < nombre.Length; i++)
        {
            var c = nombre[i];
            if (char.IsUpper(c))
            {
                var anteriorMinuscula = i > 0 && (char.IsLower(nombre[i - 1]) || char.IsDigit(nombre[i - 1]));
                var siguienteMinuscula = i > 0 && i + 1 < nombre.Length && char.IsUpper(nombre[i - 1]) && char.IsLower(nombre[i + 1]);
                if (anteriorMinuscula || siguienteMinuscula) sb.Append('_');
                sb.Append(char.ToLowerInvariant(c));
            }
            else
            {
                sb.Append(c);
            }
        }
        return sb.ToString();
    }

    /// <summary>Guarda los enums como texto en snake_case ("sin_cambios"), legible desde SQL.</summary>
    private sealed class EnumSnakeConverter<T>() : ValueConverter<T, string>(
        v => SnakeCase(v.ToString()),
        v => Enum.Parse<T>(v.Replace("_", ""), true))
        where T : struct, Enum;
}
