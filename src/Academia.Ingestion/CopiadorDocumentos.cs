using System.Security.Cryptography;

namespace Academia.Ingestion;

/// <summary>El archivo esta abierto por otro proceso (por ejemplo, se esta subiendo).</summary>
public sealed class ArchivoEnUsoException(string ruta, Exception? interna = null)
    : IOException($"El archivo esta en uso: {ruta}", interna);

public sealed record ResultadoCopia(string RutaTemporal, string HashSha256, long TamanoBytes);

/// <summary>
/// Copia un PDF del sitio a la carpeta interna calculando su SHA-256 en la misma lectura.
/// Asi el hash corresponde exactamente a la copia procesada, aunque el original cambie despues.
/// </summary>
public static class CopiadorDocumentos
{
    private const int ErrorCompartir = unchecked((int)0x80070020); // ERROR_SHARING_VIOLATION
    private const int ErrorBloqueo = unchecked((int)0x80070021);   // ERROR_LOCK_VIOLATION

    public static async Task<ResultadoCopia> CopiarConHashAsync(string origen, string carpetaTemporal, CancellationToken ct)
    {
        Directory.CreateDirectory(carpetaTemporal);
        var temporal = Path.Combine(carpetaTemporal, $"{Guid.NewGuid():N}.tmp");

        FileStream entrada;
        try
        {
            // FileShare.Read: falla si otro proceso lo tiene abierto para escritura.
            entrada = new FileStream(origen, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        }
        catch (IOException e) when (e.HResult is ErrorCompartir or ErrorBloqueo)
        {
            throw new ArchivoEnUsoException(origen, e);
        }

        try
        {
            await using (entrada)
            await using (var salida = new FileStream(temporal, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[81920];
                long total = 0;
                int leidos;
                while ((leidos = await entrada.ReadAsync(buffer, ct)) > 0)
                {
                    sha.AppendData(buffer, 0, leidos);
                    await salida.WriteAsync(buffer.AsMemory(0, leidos), ct);
                    total += leidos;
                }
                return new ResultadoCopia(temporal, Convert.ToHexStringLower(sha.GetHashAndReset()), total);
            }
        }
        catch
        {
            BorrarSinError(temporal);
            throw;
        }
    }

    public static void BorrarSinError(string? ruta)
    {
        if (string.IsNullOrEmpty(ruta)) return;
        try { File.Delete(ruta); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
