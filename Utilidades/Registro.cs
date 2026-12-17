using System.Diagnostics;
using System.IO;
using System.Text;

namespace lacasadepapa.Utilidades;

/// <summary>
/// Registro de errores en archivos de texto, uno por día, en la carpeta Logs/ junto al ejecutable.
/// No depende de MySQL: sirve justo cuando la base de datos falla.
/// Nunca lanza excepciones: si no puede escribir, solo lo manda a la salida de depuración.
/// </summary>
public static class Registro
{
    private static readonly object Candado = new();

    public static string Carpeta => Path.Combine(AppContext.BaseDirectory, "Logs");

    /// <summary>Escribe fecha, hora, contexto, mensaje y stack trace (incluye excepciones internas).</summary>
    public static void Error(string contexto, Exception ex)
    {
        var ahora = DateTime.Now;
        var texto = new StringBuilder()
            .AppendLine($"[{ahora:yyyy-MM-dd HH:mm:ss}] {contexto}")
            .AppendLine($"Mensaje: {ex.Message}")
            .AppendLine(ex.ToString())
            .AppendLine(new string('-', 80))
            .ToString();

        Escribir($"errores_{ahora:yyyy-MM-dd}.log", texto);
    }

    /// <summary>
    /// Nota informativa (no es un error) en avisos_AAAA-MM-DD.log. Hoy solo la usa el escáner,
    /// para ver las pausas medidas entre teclas y ajustar el umbral.
    /// </summary>
    public static void Aviso(string contexto, string mensaje)
    {
        var ahora = DateTime.Now;
        Escribir($"avisos_{ahora:yyyy-MM-dd}.log", $"[{ahora:yyyy-MM-dd HH:mm:ss}] {contexto}: {mensaje}{Environment.NewLine}");
    }

    private static void Escribir(string archivo, string texto)
    {
        try
        {
            Directory.CreateDirectory(Carpeta);
            var ruta = Path.Combine(Carpeta, archivo);
            lock (Candado)
            {
                File.AppendAllText(ruta, texto, Encoding.UTF8);
            }
        }
        catch (Exception falla)
        {
            // Única excepción que no se propaga: el registro no puede tumbar la aplicación.
            Debug.WriteLine("No se pudo escribir el log: " + falla);
            Debug.WriteLine(texto);
        }
    }
}
