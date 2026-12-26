using System.Diagnostics;
using System.IO;
using System.Text;

namespace lacasadepapa.Pruebas;

public sealed record SalidaMySql(int Codigo, string Salida, string Errores)
{
    public SalidaMySql Correcto()
    {
        Assert.True(Codigo == 0, $"mysql terminó con código {Codigo}: {Errores}");
        return this;
    }
}

/// <summary>Ejecuta scripts .sql con mysql.exe, que entiende DELIMITER igual que Workbench.</summary>
public static class ClienteMySql
{
    /// <summary>Corre el archivo TAL CUAL; las sustituciones se hacen en memoria y nunca se guardan.</summary>
    public static Task<SalidaMySql> ScriptAsync(Servidor s, string archivo, string? baseDatos = null,
        params (string De, string A)[] cambios)
    {
        var texto = File.ReadAllText(Path.IsPathRooted(archivo) ? archivo : Ajustes.RutaSql(archivo));
        foreach (var (de, a) in cambios)
        {
            Assert.Contains(de, texto);
            texto = texto.Replace(de, a);
        }
        return TextoAsync(s, texto, baseDatos);
    }

    public static async Task<SalidaMySql> TextoAsync(Servidor s, string sql, string? baseDatos = null)
    {
        // Barrera: los scripts recrean o limpian la base; en la de desarrollo no se corren desde aquí
        if (!s.Desechable) throw new InvalidOperationException("Los scripts no se corren en la base de desarrollo.");

        var inicio = new ProcessStartInfo(Path.Combine(s.CarpetaMySql, "bin", "mysql.exe"))   // el cliente de la versión de cada servidor
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var a in new[]
                 {
                     "--no-defaults", "--protocol=TCP", "--host=127.0.0.1", $"--port={s.Puerto}", $"--user={s.Root}",
                     "--default-character-set=utf8mb4", "--batch"
                 })
            inicio.ArgumentList.Add(a);
        if (baseDatos is not null) inicio.ArgumentList.Add(baseDatos);
        inicio.Environment["MYSQL_PWD"] = s.ClaveRoot;

        using var p = Process.Start(inicio)!;
        var salida = p.StandardOutput.ReadToEndAsync();
        var errores = p.StandardError.ReadToEndAsync();
        try
        {
            await p.StandardInput.WriteAsync(sql);
            p.StandardInput.Close();
        }
        catch (IOException) { /* mysql terminó antes por un error del script: lo dice su código de salida */ }
        await p.WaitForExitAsync();
        return new SalidaMySql(p.ExitCode, await salida, await errores);
    }
}
