using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using lacasadepapa.Modelos;
using lacasadepapa.Utilidades;

namespace lacasadepapa.Logica;

/// <summary>
/// Respaldo de la base: mysqldump a un archivo temporal, revisión de que salió completo, copia a la carpeta
/// local y a la memoria USB, y comparación de cada copia con el original.
/// En la carpeta local se conservan los últimos 30; en la USB nunca se borran respaldos anteriores.
/// </summary>
public static class ServicioRespaldo
{
    public const string NombreCarpeta = "Respaldos La Casa de Papá";
    public const string CarpetaLocal = @"C:\LaCasaDePapa\Respaldos";

    /// <summary>appsettings.json, Respaldo:CarpetaLocal (opcional): otra carpeta para la copia de esta computadora.</summary>
    public static string CarpetaLocalEnUso { get; set; } = CarpetaLocal;

    /// <summary>
    /// appsettings.json, Respaldo:CarpetaMySql (opcional): carpeta que contiene bin\mysqldump.exe.
    /// Null = la que informa el servidor (@@basedir), que es lo normal con MySQL en esta misma computadora.
    /// </summary>
    public static string? CarpetaMySqlElegida { get; set; }

    public const int CopiasLocales = 30;
    private static readonly TimeSpan TiempoMaximo = TimeSpan.FromMinutes(10);
    private const long EspacioMinimo = 100L * 1024 * 1024;

    /// <summary>FILE_FLAG_NO_BUFFERING: lee del dispositivo, no de la memoria de Windows.</summary>
    private const FileOptions SinCache = (FileOptions)0x20000000;

    /// <summary>Memorias USB conectadas. Los discos externos se presentan como fijos y no aparecen.</summary>
    public static List<DriveInfo> UnidadesUsb() =>
        DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Removable && d.IsReady).ToList();

    /// <summary>
    /// Hace el respaldo completo; raizUsb null = no hay USB, solo copia local. Las dos copias son independientes:
    /// si una falla se intenta la otra, y solo es error si no quedó ninguna. Nunca queda un .sql incompleto.
    /// </summary>
    public static async Task<ResultadoRespaldo> RespaldarAsync(
        OrigenRespaldo origen, string? raizUsb, string? carpetaLocal = null)
    {
        carpetaLocal ??= CarpetaLocalEnUso;
        var nombre = $"{origen.BaseDatos}_{DateTime.Now:yyyy-MM-dd_HHmmss}.sql";
        var temporal = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}_{nombre}");
        try
        {
            await VolcarAsync(origen, temporal);
            await Task.Run(() => RevisarVolcado(temporal, origen.Tablas));
            return await Task.Run(() => GuardarCopias(temporal, nombre, origen.BaseDatos, raizUsb, carpetaLocal));
        }
        finally
        {
            BorrarPropio(temporal);
        }
    }

    private static ResultadoRespaldo GuardarCopias(
        string temporal, string nombre, string baseDatos, string? raizUsb, string carpetaLocal)
    {
        var bytes = new FileInfo(temporal).Length;
        string? rutaLocal = null, fallaLocal = null, rutaUsb = null, fallaUsb = null;
        try
        {
            rutaLocal = CopiarYComparar(temporal, carpetaLocal, nombre, "la carpeta de la computadora");
        }
        catch (ReglaNegocioException ex)
        {
            fallaLocal = ex.Message;
        }

        if (raizUsb is not null)
        {
            try
            {
                rutaUsb = CopiarYComparar(temporal, Path.Combine(raizUsb, NombreCarpeta), nombre, "la USB");
            }
            catch (ReglaNegocioException ex)
            {
                fallaUsb = ex.Message;
            }
        }

        if (rutaLocal is null && rutaUsb is null)
            throw new ReglaNegocioException($"{fallaLocal} {fallaUsb}".Trim());

        // Solo después de tener la copia nueva comprobada
        if (rutaLocal is not null) QuitarLocalesViejos(carpetaLocal, baseDatos, nombre);
        return new ResultadoRespaldo(nombre, bytes, rutaLocal, fallaLocal, rutaUsb, fallaUsb,
            rutaUsb is not null && HayPocoEspacio(rutaUsb, bytes));
    }

    private static bool HayPocoEspacio(string ruta, long bytes)
    {
        try
        {
            return new DriveInfo(ruta).AvailableFreeSpace < Math.Max(EspacioMinimo, bytes * 30);
        }
        catch (IOException ex)
        {
            // La copia ya se comprobó; que saquen la USB en este momento no la invalida
            Registro.Error("Respaldo: revisar el espacio de la USB", ex);
            return false;
        }
    }

    /// <summary>
    /// Deja los últimos 30 respaldos de la carpeta local. Solo toca archivos con el nombre exacto que pone
    /// este sistema para esta base, y nunca el que se acaba de hacer (aunque el reloj se haya atrasado).
    /// </summary>
    internal static void QuitarLocalesViejos(string carpeta, string baseDatos, string recien)
    {
        var patron = new Regex($@"^{Regex.Escape(baseDatos)}_\d{{4}}-\d{{2}}-\d{{2}}_\d{{6}}\.sql$", RegexOptions.IgnoreCase);
        try
        {
            var viejos = Directory.GetFiles(carpeta)
                .Where(r => patron.IsMatch(Path.GetFileName(r)))
                .Where(r => !Path.GetFileName(r).Equals(recien, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .Skip(CopiasLocales - 1)
                .ToList();
            foreach (var viejo in viejos) BorrarPropio(viejo);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Registro.Error("Respaldo: quitar copias locales viejas", ex);
        }
    }

    private static async Task VolcarAsync(OrigenRespaldo origen, string destino)
    {
        var programa = Path.Combine(CarpetaMySqlElegida ?? origen.CarpetaMySql, "bin", "mysqldump.exe");
        if (!File.Exists(programa))
        {
            Registro.Aviso("Respaldo", "No existe " + programa);
            throw new ReglaNegocioException("No se encontró el programa de respaldo de MySQL (mysqldump). Avisa a soporte.");
        }

        var inicio = new ProcessStartInfo(programa)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true
        };
        // --single-transaction: foto consistente sin detener las ventas.
        // --no-tablespaces y --skip-lock-tables: no exigen permisos extra al usuario de la aplicación.
        foreach (var argumento in new[]
                 {
                     "--no-defaults", "--protocol=TCP", "--host=" + origen.Servidor, "--port=" + origen.Puerto,
                     "--user=" + origen.Usuario, "--default-character-set=utf8mb4", "--single-transaction",
                     "--skip-lock-tables", "--no-tablespaces", "--set-gtid-purged=OFF",
                     "--result-file=" + destino, origen.BaseDatos
                 })
            inicio.ArgumentList.Add(argumento);
        // Por variable de entorno: en los argumentos la contraseña se vería en el Administrador de tareas
        inicio.Environment["MYSQL_PWD"] = origen.Contrasena;

        using var proceso = Process.Start(inicio)
                            ?? throw new InvalidOperationException("mysqldump no arrancó.");
        var errores = proceso.StandardError.ReadToEndAsync();
        using var limite = new CancellationTokenSource(TiempoMaximo);
        try
        {
            await proceso.WaitForExitAsync(limite.Token);
        }
        catch (OperationCanceledException ex)
        {
            proceso.Kill(entireProcessTree: true);
            await proceso.WaitForExitAsync();   // para que suelte el archivo temporal
            throw new TimeoutException($"mysqldump no terminó en {TiempoMaximo.TotalMinutes} minutos.", ex);
        }

        var texto = (await errores).Trim();
        if (proceso.ExitCode != 0)
            throw new InvalidOperationException($"mysqldump terminó con código {proceso.ExitCode}: {texto}");
        if (texto.Length > 0) Registro.Aviso("Respaldo: mysqldump", texto);
    }

    /// <summary>El volcado debe traer todas las tablas y la marca final que mysqldump solo escribe al terminar.</summary>
    internal static void RevisarVolcado(string archivo, IReadOnlyList<string> tablas)
    {
        if (tablas.Count == 0) throw new InvalidDataException("La base no tiene tablas que respaldar.");

        var faltan = tablas.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ultima = "";
        const string crear = "CREATE TABLE `";
        foreach (var linea in File.ReadLines(archivo))
        {
            if (linea.Length > 0) ultima = linea;
            if (!linea.StartsWith(crear, StringComparison.Ordinal)) continue;
            var fin = linea.IndexOf('`', crear.Length);
            if (fin > 0) faltan.Remove(linea[crear.Length..fin]);
        }

        if (!ultima.StartsWith("-- Dump completed", StringComparison.Ordinal))
            throw new InvalidDataException("El volcado está incompleto: falta la marca final.");
        if (faltan.Count > 0)
            throw new InvalidDataException("Al volcado le faltan tablas: " + string.Join(", ", faltan));
    }

    /// <summary>Copia a la carpeta (la crea si falta) y comprueba. Devuelve la ruta final.</summary>
    /// <param name="lugar">Cómo se nombra el destino en los mensajes.</param>
    private static string CopiarYComparar(string original, string destino, string nombre, string lugar)
    {
        string? parcial = null;
        try
        {
            if (new DriveInfo(destino).AvailableFreeSpace <= new FileInfo(original).Length)
                throw new ReglaNegocioException($"No hay espacio suficiente en {lugar}.");

            var carpeta = Directory.CreateDirectory(destino).FullName;
            var final = Path.Combine(carpeta, nombre);

            // Se copia con otro nombre: si sacan la USB o se apaga la computadora a la mitad, no queda un .sql que parezca bueno
            var copia = final + ".parcial";
            using (var entrada = File.OpenRead(original))
            using (var salida = new FileStream(copia, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                parcial = copia;
                entrada.CopyTo(salida);
                salida.Flush(flushToDisk: true);
            }

            byte[] huella;
            using (var entrada = File.OpenRead(original)) huella = SHA256.HashData(entrada);
            if (!huella.AsSpan().SequenceEqual(HuellaDelDispositivo(copia)))
            {
                Registro.Aviso("Respaldo", $"La copia {copia} no coincide con el original.");
                throw new ReglaNegocioException($"La copia en {lugar} salió dañada.");
            }

            File.Move(copia, final);
            parcial = null;
            return final;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Registro.Error("Respaldo: copiar a " + destino, ex);
            throw new ReglaNegocioException($"No se pudo guardar en {lugar}.");
        }
        finally
        {
            if (parcial is not null) BorrarPropio(parcial);
        }
    }

    /// <summary>SHA-256 leyendo directo del dispositivo, para comprobar lo que de verdad quedó guardado.</summary>
    private static unsafe byte[] HuellaDelDispositivo(string ruta)
    {
        const int tamano = 1024 * 1024;
        using var archivo = File.OpenHandle(ruta, FileMode.Open, FileAccess.Read, FileShare.Read, SinCache);
        using var huella = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        // Sin caché, Windows exige memoria y posiciones alineadas al sector
        var memoria = NativeMemory.AlignedAlloc(tamano, 4096);
        try
        {
            var bloque = new Span<byte>(memoria, tamano);
            long posicion = 0;
            int leidos;
            do
            {
                leidos = RandomAccess.Read(archivo, bloque, posicion);
                huella.AppendData(bloque[..leidos]);
                posicion += leidos;
            } while (leidos == tamano);
            return huella.GetHashAndReset();
        }
        finally
        {
            NativeMemory.AlignedFree(memoria);
        }
    }

    /// <summary>Quita un archivo hecho por el sistema: temporal, copia a medias o copia local vieja.</summary>
    private static void BorrarPropio(string ruta)
    {
        try
        {
            File.Delete(ruta);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Registro.Error("Respaldo: quitar el archivo " + ruta, ex);
        }
    }
}
