using Academia.Domain;
using Academia.Ingestion;
using MySqlConnector;

namespace Academia.Infrastructure.Origen;

/// <summary>
/// Lee la base MySQL "investiga" del sitio PHP. Solo hace SELECT: usar un usuario de solo lectura.
/// </summary>
public sealed class MySqlFuenteInvestigaciones(string cadenaConexion) : IFuenteInvestigaciones
{
    public async Task<DatosOrigen> LeerAsync(IReadOnlyCollection<string> tiposActividad, CancellationToken ct)
    {
        var csb = new MySqlConnectionStringBuilder(cadenaConexion)
        {
            ConvertZeroDateTime = true, // la base tiene fechas '0000-00-00'
            AllowUserVariables = false
        };
        await using var cn = new MySqlConnection(csb.ConnectionString);
        await cn.OpenAsync(ct);

        var carreras = new Dictionary<int, string>();
        await LeerAsync(cn, "SELECT cod_programa, nombre FROM programas", null, r =>
        {
            var nombre = NormalizadorOrigen.Linea(r.IsDBNull(1) ? null : r.GetString(1));
            if (nombre is not null) carreras[Convert.ToInt32(r.GetValue(0))] = nombre;
        }, ct);

        var integrantes = new Dictionary<int, List<string>>();
        await LeerAsync(cn, "SELECT id_inv, apellido, nombre, cargo FROM equipos ORDER BY id", null, r =>
        {
            var persona = NormalizadorOrigen.Persona(Str(r, 1), Str(r, 2));
            if (persona is null) return;
            var cargo = NormalizadorOrigen.Linea(Str(r, 3));
            Agregar(integrantes, Convert.ToInt32(r.GetValue(0)), cargo is null ? persona : $"{persona} ({cargo})");
        }, ct);

        var palabras = new Dictionary<int, List<string>>();
        await LeerAsync(cn, "SELECT id_inv, palabra FROM palabras_claves ORDER BY id", null, r =>
        {
            var p = NormalizadorOrigen.Linea(Str(r, 1));
            if (p is not null) Agregar(palabras, Convert.ToInt32(r.GetValue(0)), p);
        }, ct);

        var proyectos = new List<Proyecto>();
        await LeerAsync(cn, """
            SELECT id_inv, titulo, tipo_proyecto, id_carrera1, id_carrera2, id_carrera3,
                   fecha_ini, fecha_fin, id_convocatoria, director_apellido, director_nombre,
                   resumen, enlace_web
            FROM investigaciones
            WHERE id_inv > 0
            """, null, r =>
        {
            var id = Convert.ToInt32(r.GetValue(0));
            var codigos = new[] { r.GetValue(3), r.GetValue(4), r.GetValue(5) }
                .Select(NormalizadorOrigen.Codigo).OfType<int>().Distinct().ToArray();
            proyectos.Add(new Proyecto
            {
                IdInv = id,
                Titulo = NormalizadorOrigen.Linea(Str(r, 1)) ?? "(sin titulo)",
                TipoProyecto = NormalizadorOrigen.Linea(Str(r, 2))?.ToUpperInvariant(),
                CodigosCarrera = codigos,
                Carreras = codigos.Select(c => carreras.GetValueOrDefault(c)).OfType<string>().ToArray(),
                FechaInicio = NormalizadorOrigen.Fecha(r.IsDBNull(6) ? null : r.GetDateTime(6)),
                FechaFin = NormalizadorOrigen.Fecha(r.IsDBNull(7) ? null : r.GetDateTime(7)),
                Convocatoria = NormalizadorOrigen.Codigo(r.GetValue(8)),
                Director = NormalizadorOrigen.Persona(Str(r, 9), Str(r, 10)),
                Resumen = NormalizadorOrigen.Texto(Str(r, 11)),
                EnlaceWeb = NormalizadorOrigen.Linea(Str(r, 12)),
                Integrantes = integrantes.TryGetValue(id, out var eq) ? eq.ToArray() : [],
                PalabrasClave = palabras.TryGetValue(id, out var pc)
                    ? pc.Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
                    : []
            });
        }, ct);

        var idsProyecto = proyectos.Select(p => p.IdInv).ToHashSet();
        var tipos = tiposActividad.ToList();
        var parametros = tipos.Select((t, i) => new MySqlParameter($"@t{i}", t.ToUpperInvariant())).ToArray();
        var actividades = new List<ActividadOrigen>();
        await LeerAsync(cn, $"""
            SELECT id_act, id_inv, fecha, actividad, ruta_pdf
            FROM actividades
            WHERE UPPER(TRIM(actividad)) IN ({string.Join(", ", parametros.Select(p => p.ParameterName))})
              AND ruta_pdf IS NOT NULL AND TRIM(ruta_pdf) <> ''
              AND id_inv > 0
            ORDER BY id_act
            """, parametros, r =>
        {
            var idInv = Convert.ToInt32(r.GetValue(1));
            if (!idsProyecto.Contains(idInv)) return; // actividad de un proyecto inexistente
            actividades.Add(new ActividadOrigen(
                Convert.ToInt32(r.GetValue(0)),
                idInv,
                NormalizadorOrigen.Linea(Str(r, 3))!.ToUpperInvariant(),
                NormalizadorOrigen.Fecha(r.IsDBNull(2) ? null : r.GetDateTime(2)),
                NormalizadorOrigen.RutaPdf(r.GetString(4))));
        }, ct);

        return new DatosOrigen(proyectos, actividades);
    }

    private static async Task LeerAsync(MySqlConnection cn, string sql, MySqlParameter[]? parametros,
        Action<MySqlDataReader> fila, CancellationToken ct)
    {
        await using var cmd = new MySqlCommand(sql, cn);
        if (parametros is not null) cmd.Parameters.AddRange(parametros);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) fila(r);
    }

    private static string? Str(MySqlDataReader r, int i) => r.IsDBNull(i) ? null : Convert.ToString(r.GetValue(i));

    private static void Agregar(Dictionary<int, List<string>> d, int clave, string valor)
    {
        if (!d.TryGetValue(clave, out var lista)) d[clave] = lista = [];
        lista.Add(valor);
    }
}
