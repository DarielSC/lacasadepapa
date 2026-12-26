using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Dapper;
using MySqlConnector;

// Todas las pruebas comparten la base, la sesión y el umbral del escáner: van una tras otra.
// Para ir más rápido se corren categorías distintas en procesos distintos (ver LEEME.txt).
[assembly: Xunit.v3.Parallelization(Mode = Xunit.Sdk.ParallelMode.None)]

namespace lacasadepapa.Pruebas;

/// <summary>Un servidor MySQL de pruebas y cómo se entra a él.</summary>
/// <param name="Desechable">False = la base de desarrollo de Dariel: jamás se borra ni se recrea.</param>
public sealed record Servidor(string Nombre, uint Puerto, string Root, string ClaveRoot, string App, string ClaveApp,
    string HostApp, string CarpetaMySql, bool Desechable)
{
    public string CadenaRoot(string? baseDatos = "lacasadepapa") => Cadena(Root, ClaveRoot, baseDatos);
    public string CadenaApp(string baseDatos = "lacasadepapa") => Cadena(App, ClaveApp, baseDatos);

    private string Cadena(string usuario, string clave, string? baseDatos) => new MySqlConnectionStringBuilder
    {
        Server = "127.0.0.1", Port = Puerto, UserID = usuario, Password = clave, Database = baseDatos ?? "",
        AllowUserVariables = true, ConnectionTimeout = 5
    }.ConnectionString;
}

/// <summary>
/// Destino por variables de entorno. LACASA_DESTINO: docker84 (predeterminado) o mysql80.
/// Las contraseñas salen de .env (Docker) y de appsettings.json (8.0 de desarrollo); nunca están en el código.
/// </summary>
public static class Ajustes
{
    public static string Raiz { get; } = BuscarRaiz();
    public static bool Es80 { get; } = Variable("LACASA_DESTINO", "docker84") == "mysql80";
    public static bool ConPantallas { get; } = Variable("LACASA_PANTALLAS", "0") == "1";

    /// <summary>Carpeta con bin\mysql.exe y bin\mysqldump.exe de la 8.4 para Windows (ZIP oficial, fuera del repositorio).</summary>
    public static string Herramientas84 { get; } = Variable("LACASA_MYSQL84",
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "HerramientasLaCasaDePapa", "mysql-8.4.13"));
    public static string Herramientas80 { get; } = Variable("LACASA_MYSQL80", @"C:\Program Files\MySQL\MySQL Server 8.0");

    private static readonly Dictionary<string, string> Env = LeerEnv();

    public static Servidor Docker(string nombre, uint puerto) => new(nombre, puerto, "root", Env["MYSQL_ROOT_PASSWORD"],
        "lacasadepapa_app", Env["APP_PASSWORD"], "%", Herramientas84, true);

    public static Servidor Copia84 { get; } = Docker("8.4 Docker (copia real)", 3308);
    public static Servidor Cero84 { get; } = Docker("8.4 Docker (desde cero)", 3309);

    /// <summary>mysqld 8.0 temporal, con su propia carpeta de datos y root sin contraseña.</summary>
    public static Servidor Temporal80 { get; } =
        new("8.0 temporal", 3310, "root", "", "lacasadepapa_app", Env["APP_PASSWORD"], "localhost", Herramientas80, true);

    /// <summary>La base de desarrollo. El usuario limitado es uno temporal: no se toca lacasadepapa_app.</summary>
    public static Servidor Desarrollo80 { get; } = LeerDesarrollo();

    /// <summary>Dónde corren las pruebas de datos y de ViewModels.</summary>
    public static Servidor ParaDatos => Es80 ? Desarrollo80 : Cero84;

    /// <summary>Dónde corren las de scripts, que borran y recrean la base: nunca la de desarrollo.</summary>
    public static Servidor ParaScripts => Es80 ? Temporal80 : Copia84;

    public static string RutaSql(string archivo) => Path.Combine(Raiz, "Sql", archivo);

    [ModuleInitializer]
    internal static void Iniciar() => DefaultTypeMap.MatchNamesWithUnderscores = true;   // igual que App.xaml.cs

    private static string Variable(string nombre, string predeterminado) =>
        Environment.GetEnvironmentVariable(nombre) is { Length: > 0 } valor ? valor : predeterminado;

    private static string BuscarRaiz()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "lacasadepapa.slnx"))) return d.FullName;
        throw new InvalidOperationException("No se encontró la carpeta de la solución.");
    }

    private static Dictionary<string, string> LeerEnv()
    {
        var ruta = Path.Combine(Raiz, ".env");
        if (!File.Exists(ruta)) throw new InvalidOperationException("Falta .env: copia .env.ejemplo y cambia las contraseñas.");
        return File.ReadAllLines(ruta).Where(l => l.Contains('=') && !l.StartsWith('#'))
            .Select(l => l.Split('=', 2)).ToDictionary(p => p[0].Trim(), p => p[1].Trim());
    }

    private static Servidor LeerDesarrollo()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Raiz, "appsettings.json")));
        var c = new MySqlConnectionStringBuilder(
            doc.RootElement.GetProperty("ConnectionStrings").GetProperty("Default").GetString()!);
        return new Servidor("8.0 de desarrollo", c.Port, c.UserID, c.Password, "lacasadepapa_prueba", Env["APP_PASSWORD"],
            "localhost", Herramientas80, false);
    }
}
