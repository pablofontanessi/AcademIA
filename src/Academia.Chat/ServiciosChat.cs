using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Academia.Chat;

public static class ServiciosChat
{
    /// <summary>
    /// Registra el chat con el modelo elegido en Chat:Proveedor ("local" o "nube"). Requiere la busqueda
    /// (<c>AgregarBusqueda</c>). Cambiar de proveedor es solo configuracion y reiniciar la API.
    /// </summary>
    public static IServiceCollection AgregarChat(this IServiceCollection services, IConfiguration config)
    {
        var seccion = config.GetSection(OpcionesChat.Seccion);
        services.Configure<OpcionesChat>(seccion);
        var opciones = seccion.Get<OpcionesChat>() ?? new OpcionesChat();

        var proveedor = opciones.Proveedor.Trim().ToLowerInvariant();
        if (proveedor == OpcionesChat.ProveedorNube)
            services.AddSingleton<IModeloLenguaje, ModeloClaude>();
        else if (proveedor == OpcionesChat.ProveedorLocal)
            services.AddHttpClient<IModeloLenguaje, ModeloLocal>(c => c.Timeout = TimeSpan.FromSeconds(opciones.Local.TimeoutSegundos));
        else
            throw new InvalidOperationException($"Chat:Proveedor tiene que ser \"local\" o \"nube\" (es \"{opciones.Proveedor}\").");

        services.AddScoped<AsistenteInvestigaciones>();
        return services;
    }
}
