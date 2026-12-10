using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Academia.Infrastructure.Persistencia;

/// <summary>Solo para "dotnet ef migrations add": no abre conexion.</summary>
public sealed class AcademiaDbContextFactory : IDesignTimeDbContextFactory<AcademiaDbContext>
{
    public AcademiaDbContext CreateDbContext(string[] args)
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__Indice")
                 ?? "Host=localhost;Database=academia;Username=academia;Password=diseno";
        return new AcademiaDbContext(DependencyInjection.OpcionesDbContext(cs));
    }
}
