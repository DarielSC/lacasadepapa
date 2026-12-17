namespace lacasadepapa.Modelos;

public class Usuario
{
    public int Id { get; set; }
    public string Nombre { get; set; } = "";
    public string PinHash { get; set; } = "";
    public string Rol { get; set; } = "";          // "dueno" o "cajero"
    public bool Activo { get; set; }
    public int IntentosFallidos { get; set; }

    public bool EsDueno => Rol == "dueno";
}
