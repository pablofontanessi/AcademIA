using Academia.Infrastructure.Origen;
using Academia.Infrastructure.Persistencia;
using Academia.Ingestion;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Academia.Infrastructure;

public static class DependencyInjection
{
    public const string ConexionIndice = "Indice";
    public const string ConexionInvestigaciones = "Investigaciones";

    public static IServiceCollection AgregarInfraestructura(this IServiceCollection services, IConfiguration config)
    {
        var indice = config.GetConnectionString(ConexionIndice)
                     ?? throw new InvalidOperationException($"Falta ConnectionStrings:{ConexionIndice} (PostgreSQL).");
        var investigaciones = config.GetConnectionString(ConexionInvestigaciones)
                              ?? throw new InvalidOperationException($"Falta ConnectionStrings:{ConexionInvestigaciones} (MySQL del sitio).");

        services.AddDbContext<AcademiaDbContext>(o => Configurar(o, indice));
        services.AddScoped<IRepositorioIndice, EfRepositorioIndice>();
        services.AddSingleton<IFuenteInvestigaciones>(_ => new MySqlFuenteInvestigaciones(investigaciones));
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
