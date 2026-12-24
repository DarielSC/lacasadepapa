namespace lacasadepapa.Datos;

/// <summary>
/// Agrupa las clases de acceso a datos. Se crea una vez en App.xaml.cs y se pasa
/// a MainWindow y a las vistas (LoginWindow solo recibe Usuarios y Respaldos).
/// </summary>
public sealed class ContenedorDatos
{
    public ContenedorDatos(string cadenaConexion)
    {
        var db = new DatabaseHelper(cadenaConexion);
        Usuarios = new DatoUsuario(db);
        Productos = new DatoProducto(db);
        Mesas = new DatoMesa(db);
        Cuentas = new DatoCuenta(db);
        Consumos = new DatoConsumo(db);
        Pagos = new DatoPago(db);
        Resumen = new DatoResumen(db);
        Respaldos = new DatoRespaldo(db);
    }

    public DatoUsuario Usuarios { get; }
    public DatoProducto Productos { get; }
    public DatoMesa Mesas { get; }
    public DatoCuenta Cuentas { get; }
    public DatoConsumo Consumos { get; }
    public DatoPago Pagos { get; }
    public DatoResumen Resumen { get; }
    public DatoRespaldo Respaldos { get; }
}
