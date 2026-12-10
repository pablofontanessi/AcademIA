namespace Academia.Ingestion;

/// <summary>
/// Bloqueo de corrida unica con un archivo abierto en modo exclusivo.
/// Si el proceso muere, Windows cierra el archivo y el bloqueo se libera solo.
/// </summary>
public sealed class FileRunLock(string rutaArchivo) : IRunLock
{
    public IDisposable? IntentarAdquirir()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(rutaArchivo))!);
        try
        {
            var fs = new FileStream(rutaArchivo, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None,
                bufferSize: 1, FileOptions.DeleteOnClose);
            var info = System.Text.Encoding.UTF8.GetBytes($"pid={Environment.ProcessId} inicio={DateTime.Now:s}");
            fs.Write(info);
            fs.Flush();
            return fs;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            // Con DeleteOnClose pendiente, Windows puede negar el acceso en lugar de dar IOException.
            return null;
        }
    }
}
