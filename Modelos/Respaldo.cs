namespace lacasadepapa.Modelos;

/// <summary>Cuándo se hizo el último respaldo correcto y a partir de cuántas horas hay que avisar.</summary>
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
    public bool Correcto => Accion == "respaldo_usb";
}

/// <summary>Lo que se necesita de MySQL para sacar el respaldo.</summary>
public sealed record OrigenRespaldo(
    string Servidor, uint Puerto, string BaseDatos, string Usuario, string Contrasena,
    string CarpetaMySql, IReadOnlyList<string> Tablas);

/// <summary>Un respaldo ya copiado a la USB y comprobado.</summary>
public sealed record ResultadoRespaldo(string Ruta, long Bytes, bool PocoEspacio);
