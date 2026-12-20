using System.Globalization;

namespace lacasadepapa.Utilidades;

/// <summary>
/// Día de operación: termina a la hora de corte (configuracion.hora_corte_dia, 23:00), no a medianoche.
/// Con corte de mediodía en adelante, el día D va de D−1 a la hora de corte hasta D a la hora de corte
/// (el 20 dic = 19 dic 23:00 a 20 dic 22:59:59). Con corte antes del mediodía (por ejemplo 03:00),
/// el día D va de D a la hora de corte hasta D+1 a la hora de corte.
/// </summary>
public static class DiaOperacion
{
    public static readonly TimeSpan CortePredeterminado = new(23, 0, 0);
    private static readonly TimeSpan Mediodia = new(12, 0, 0);

    /// <summary>Lee "HH:mm". Devuelve false si falta o está mal escrita.</summary>
    public static bool LeerCorte(string? texto, out TimeSpan corte)
    {
        if (TimeSpan.TryParseExact(texto?.Trim(), [@"hh\:mm", @"h\:mm"], CultureInfo.InvariantCulture, out corte)
            && corte >= TimeSpan.Zero && corte < TimeSpan.FromDays(1))
            return true;
        corte = CortePredeterminado;
        return false;
    }

    /// <summary>A qué día de operación pertenece un momento.</summary>
    public static DateOnly De(DateTime momento, TimeSpan corte)
    {
        var fecha = DateOnly.FromDateTime(momento);
        if (corte >= Mediodia) return momento.TimeOfDay >= corte ? fecha.AddDays(1) : fecha;
        return momento.TimeOfDay < corte ? fecha.AddDays(-1) : fecha;
    }

    /// <summary>Inicio (incluido) y fin (excluido) del día de operación.</summary>
    public static (DateTime Desde, DateTime Hasta) Rango(DateOnly dia, TimeSpan corte)
    {
        var inicio = dia.ToDateTime(TimeOnly.MinValue) + corte;
        if (corte >= Mediodia) inicio = inicio.AddDays(-1);
        return (inicio, inicio.AddDays(1));
    }
}
