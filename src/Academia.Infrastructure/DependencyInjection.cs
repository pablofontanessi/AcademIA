using Academia.Infrastructure.Busqueda;
using Academia.Infrastructure.Origen;
using Academia.Infrastructure.Persistencia;
using Academia.Ingestion;
using Academia.Ingestion.Embeddings;
using Academia.Ingestion.Fragmentacion;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Academia.Infrastructure;

/// <summary>Registros compartidos por el ingestor (Fase 1) y la API (Fase 2).</summary>
public static class DependencyInjection
{
    public const string ConexionIndice = "Indice";
    public const string ConexionInvestigaciones = "Investigaciones";

    /// <summary>Ingestor: indice (PostgreSQL) + sistema de investigaciones (MySQL, solo lectura).</summary>
    public static IServiceCollection AgregarInfraestructura(this IServiceCollection services, IConfiguration config)
    {
        var investigaciones = config.GetConnectionString(ConexionInvestigaciones)
                              ?? throw new InvalidOperationException($"Falta ConnectionStrings:{ConexionInvestigaciones} (MySQL del sitio).");
        services.AgregarIndice(config);
        services.AddScoped<IRepositorioIndice, EfRepositorioIndice>();
        services.AddSingleton<IFuenteInvestigaciones>(_ => new MySqlFuenteInvestigaciones(investigaciones));
        return services;
    }

    /// <summary>Solo el indice en PostgreSQL (la API no necesita el MySQL del sitio).</summary>
    public static IServiceCollection AgregarIndice(this IServiceCollection services, IConfiguration config)
    {
        var indice = config.GetConnectionString(ConexionIndice)
                     ?? throw new InvalidOperationException($"Falta ConnectionStrings:{ConexionIndice} (PostgreSQL).");
        services.AddDbContext<AcademiaDbContext>(o => Configurar(o, indice));
        return services;
    }

    /// <summary>
    /// Tokenizador y modelo BGE-M3 (singletons). Se cargan la primera vez que se piden: tambien se registran como
    /// <c>Func&lt;T&gt;</c> para quien quiera pedirlos recien cuando los necesita.
    /// </summary>
    public static IServiceCollection AgregarModeloEmbeddings(this IServiceCollection services, IConfiguration config)
    {
        services.Configure<OpcionesModelo>(config.GetSection(OpcionesModelo.Seccion));
        services.TryAddSingleton(sp => new ContadorTokensBgeM3(sp.GetRequiredService<IOptions<OpcionesModelo>>().Value.RutaTokenizador));
        services.TryAddSingleton<IContadorTokens>(sp => sp.GetRequiredService<ContadorTokensBgeM3>());
        services.TryAddSingleton(sp => new GeneradorEmbeddingsBgeM3(
            sp.GetRequiredService<ContadorTokensBgeM3>(), sp.GetRequiredService<IOptions<OpcionesModelo>>().Value));
        services.TryAddSingleton<IGeneradorEmbeddings>(sp => sp.GetRequiredService<GeneradorEmbeddingsBgeM3>());
        services.TryAddSingleton<Func<IContadorTokens>>(sp => () => sp.GetRequiredService<IContadorTokens>());
        services.TryAddSingleton<Func<IGeneradorEmbeddings>>(sp => () => sp.GetRequiredService<IGeneradorEmbeddings>());
        return services;
    }

    /// <summary>Busqueda hibrida y consultas del indice (Pasos 7 y Fase 2). Requiere el indice y el modelo.</summary>
    public static IServiceCollection AgregarBusqueda(this IServiceCollection services, IConfiguration config)
    {
        services.Configure<OpcionesBusqueda>(config.GetSection(OpcionesBusqueda.Seccion));
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<BuscadorHibrido>();
        services.AddScoped<IBuscador>(sp => sp.GetRequiredService<BuscadorHibrido>());
        services.AddScoped<IConsultasIndice, ConsultasIndice>();
        return services;
    }

    public static DbContextOptions<AcademiaDbContext> OpcionesDbContext(string cadena)
    {
        var b = new DbContextOptionsBuilder<AcademiaDbContext>();
        Configurar(b, cadena);
        return b.Options;
    }

    private static void Configurar(DbContextOptionsBuilder o, string cadena) =>
        o.UseNpgsql(cadena, n => n.UseVector());
}
