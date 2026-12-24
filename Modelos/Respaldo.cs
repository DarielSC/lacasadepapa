namespace lacasadepapa.Modelos;

/// <summary>Cuándo llegó a la USB el último respaldo (la copia local no cuenta) y a partir de cuántas horas hay que avisar.</summary>
public sealed record EstadoRespaldo(DateTime? Ultimo, int HorasAlerta)
{
    public bool EstaVencido(DateTime ahora) => Ultimo is not { } u || ahora - u > TimeSpan.FromHours(HorasAlerta);
}

/// <summary>Un intento de respaldo anotado en la bitácora.</summary>
public class RegistroRespaldo
{
    public DateTime CreadoEn { get; set; }
    public string Accion { get; set; } = "";
    public string? Usuario { get; set; }
    public string? Detalle { get; set; }
    public bool EnUsb => Accion == "respaldo_usb";
    public bool SoloLocal => Accion == "respaldo_local";
}

/// <summary>Lo que se necesita de MySQL para sacar el respaldo.</summary>
public sealed record OrigenRespaldo(
    string Servidor, uint Puerto, string BaseDatos, string Usuario, string Contrasena,
    string CarpetaMySql, IReadOnlyList<string> Tablas);

/// <summary>
/// Un respaldo ya comprobado. Al menos una de las dos copias existe; la que falta trae su motivo
/// (FallaUsb es null con RutaUsb null cuando simplemente no había USB).
/// </summary>
public sealed record ResultadoRespaldo(
    string Archivo, long Bytes, string? RutaLocal, string? FallaLocal, string? RutaUsb, string? FallaUsb, bool PocoEspacioUsb);
