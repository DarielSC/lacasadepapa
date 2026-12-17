using MySqlConnector;

namespace lacasadepapa.Datos;

public class DatabaseHelper
{
    private readonly string _cadenaConexion;

    public DatabaseHelper(string cadenaConexion)
    {
        _cadenaConexion = cadenaConexion ?? throw new ArgumentNullException(nameof(cadenaConexion));
    }

    public MySqlConnection ObtenerConexion() => new(_cadenaConexion);
}
