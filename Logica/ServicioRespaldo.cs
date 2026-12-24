using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using lacasadepapa.Modelos;
using lacasadepapa.Utilidades;

namespace lacasadepapa.Logica;

/// <summary>
/// Respaldo de la base a una memoria USB: mysqldump a un archivo temporal, revisión de que salió completo,
/// copia a la USB y comparación de la copia con el original. En la USB nunca se borran respaldos anteriores.
/// </summary>
public static class ServicioRespaldo
{
    public const string NombreCarpeta = "Respaldos La Casa de Papá";
    private static readonly TimeSpan TiempoMaximo = TimeSpan.FromMinutes(10);
    private const long EspacioMinimo = 100L * 1024 * 1024;

    /// <summary>FILE_FLAG_NO_BUFFERING: lee del dispositivo, no de la memoria de Windows.</summary>
    private const FileOptions SinCache = (FileOptions)0x20000000;

    /// <summary>Memorias USB conectadas. Los discos externos se presentan como fijos y no aparecen.</summary>
    public static List<DriveInfo> UnidadesUsb() =>
        DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Removable && d.IsReady).ToList();

    /// <summary>Hace el respaldo completo. Si algo falla, en la USB no queda ningún .sql incompleto.</summary>
    public static async Task<ResultadoRespaldo> RespaldarAsync(OrigenRespaldo origen, string raizUsb)
    {
        var nombre = $"{origen.BaseDatos}_{DateTime.Now:yyyy-MM-dd_HHmmss}.sql";
        var temporal = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}_{nombre}");
        try
        {
            await VolcarAsync(origen, temporal);
            await Task.Run(() => RevisarVolcado(temporal, origen.Tablas));
            return await Task.Run(() => CopiarYComparar(temporal, raizUsb, nombre));
        }
        finally
        {
            BorrarPropio(temporal);
        }
    }

    private static async Task VolcarAsync(OrigenRespaldo origen, string destino)
    {
        var programa = Path.Combine(origen.CarpetaMySql, "bin", "mysqldump.exe");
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

    private static ResultadoRespaldo CopiarYComparar(string original, string raizUsb, string nombre)
    {
        var bytes = new FileInfo(original).Length;
        string? parcial = null;
        try
        {
            var unidad = new DriveInfo(raizUsb);
            if (unidad.AvailableFreeSpace <= bytes)
                throw new ReglaNegocioException("No hay espacio suficiente en la USB. Usa otra memoria; no borres los respaldos anteriores.");

            var carpeta = Directory.CreateDirectory(Path.Combine(raizUsb, NombreCarpeta)).FullName;
            var final = Path.Combine(carpeta, nombre);

            // Se copia con otro nombre: si sacan la USB a la mitad, no queda un .sql que parezca bueno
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
                throw new ReglaNegocioException("La copia en la USB salió dañada. Intenta de nuevo o usa otra memoria.");
            }

            File.Move(copia, final);
            parcial = null;
            return new ResultadoRespaldo(final, bytes, unidad.AvailableFreeSpace < Math.Max(EspacioMinimo, bytes * 30));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Registro.Error("Respaldo: copiar a la USB " + raizUsb, ex);
            throw new ReglaNegocioException("No se pudo guardar en la USB. Revisa que siga conectada y que no esté protegida contra escritura.");
        }
        finally
        {
            if (parcial is not null) BorrarPropio(parcial);
        }
    }

    /// <summary>SHA-256 leyendo directo del dispositivo, para comprobar lo que de verdad quedó en la USB.</summary>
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

    /// <summary>Quita un archivo que creó este mismo respaldo (temporal o copia a medias), nunca uno anterior.</summary>
    private static void BorrarPropio(string ruta)
    {
        try
        {
            File.Delete(ruta);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Registro.Error("Respaldo: quitar el archivo temporal " + ruta, ex);
        }
    }
}
