using System.Text;
using System.Text.RegularExpressions;

namespace lacasadepapa.Pruebas;

/// <summary>Lee los INSERT de un volcado de mysqldump para comparar la base restaurada contra el archivo, valor por valor.</summary>
public static class VolcadoSql
{
    public sealed record Tabla(List<List<string>> Filas);

    public static Dictionary<string, Tabla> Leer(string sql)
    {
        var tablas = new Dictionary<string, Tabla>();
        foreach (Match m in Regex.Matches(sql, @"^INSERT INTO `(\w+)` (?:\([^)]*\) )?VALUES ", RegexOptions.Multiline))
        {
            if (!tablas.TryGetValue(m.Groups[1].Value, out var tabla)) tablas[m.Groups[1].Value] = tabla = new Tabla([]);
            LeerFilas(sql, m.Index + m.Length, tabla.Filas);
        }
        return tablas;
    }

    private static void LeerFilas(string s, int i, List<List<string>> filas)
    {
        while (s[i] == '(')
        {
            var fila = new List<string>();
            do
            {
                i++;   // '(' o ','
                var valor = new StringBuilder();
                if (s[i] == '\'')
                {
                    for (i++; ; i++)
                    {
                        if (s[i] == '\\') { i++; valor.Append(s[i] switch { 'n' => '\n', 'r' => '\r', '0' => '\0', 't' => '\t', var c => c }); }
                        else if (s[i] == '\'' && s[i + 1] == '\'') { valor.Append('\''); i++; }
                        else if (s[i] == '\'') { i++; break; }
                        else valor.Append(s[i]);
                    }
                }
                else
                {
                    while (s[i] is not (',' or ')')) valor.Append(s[i++]);
                }
                fila.Add(valor.ToString());
            } while (s[i] == ',');
            filas.Add(fila);
            i++;                      // ')'
            if (s[i] == ',') i++;     // otra fila
        }
    }
}
