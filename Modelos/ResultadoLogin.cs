namespace lacasadepapa.Modelos;

public class ResultadoLogin
{
    public bool Exito { get; private init; }
    public string Mensaje { get; private init; } = "";
    public Usuario? Usuario { get; private init; }

    public static ResultadoLogin Ok(Usuario usuario) => new() { Exito = true, Usuario = usuario };
    public static ResultadoLogin Fallo(string mensaje) => new() { Exito = false, Mensaje = mensaje };
}
