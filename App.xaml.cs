using System.IO;
using System.Text.Json;
using System.Windows;
using Dapper;
using lacasadepapa.Datos;
using lacasadepapa.Utilidades;
using lacasadepapa.Vistas;

namespace lacasadepapa;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Permite que la columna pin_hash llene la propiedad PinHash, etc.
        DefaultTypeMap.MatchNamesWithUnderscores = true;

        // La app solo se cierra cuando este método llama a Shutdown().
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        string cadena;
        try
        {
            cadena = LeerCadenaConexion();
        }
        catch (Exception ex)
        {
            Registro.Error("Inicio: leer appsettings.json", ex);
            MessageBox.Show("No se pudo leer la configuración de la base de datos (appsettings.json).\n\n" +
                            "El detalle quedó guardado en la carpeta Logs. Avisa a soporte.",
                "La Casa de Papá", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
            return;
        }

        var datosUsuario = new DatoUsuario(new DatabaseHelper(cadena));

        // Ciclo: login → ventana principal → (cerrar sesión) → login...
        while (true)
        {
            var login = new LoginWindow(datosUsuario);
            if (login.ShowDialog() != true) break;

            var principal = new MainWindow(datosUsuario);
            MainWindow = principal;
            principal.ShowDialog();

            // Si no pidió "Cerrar sesión", cerró la ventana para salir
            if (!principal.CerrarSesionSolicitado) break;
        }

        Shutdown();
    }

    private static string LeerCadenaConexion()
    {
        var ruta = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        if (!File.Exists(ruta))
            throw new FileNotFoundException("No se encontró el archivo de configuración: " + ruta);

        using var doc = JsonDocument.Parse(File.ReadAllText(ruta));
        return doc.RootElement.GetProperty("ConnectionStrings").GetProperty("Default").GetString()
               ?? throw new InvalidOperationException("Falta ConnectionStrings:Default en appsettings.json");
    }
}
