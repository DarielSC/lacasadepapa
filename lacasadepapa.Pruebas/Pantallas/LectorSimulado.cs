using System.Diagnostics;
using System.Runtime.InteropServices;

namespace lacasadepapa.Pruebas;

/// <summary>
/// Escribe como el lector en modo teclado: unos milisegundos entre teclas y Enter al final.
/// Keyboard.Type de FlaUI hace pausas más largas que el umbral y la aplicación lo toma, con razón, como tecleo.
/// </summary>
public static class LectorSimulado
{
    [DllImport("user32.dll")]
    private static extern void keybd_event(byte tecla, byte scan, uint opciones, nuint extra);

    public static void Escanear(string digitos, int pausaMs = 8)
    {
        foreach (var tecla in digitos.Select(c => (byte)c).Append((byte)0x0D))   // '0'-'9' coinciden con su tecla virtual
        {
            keybd_event(tecla, 0, 0, 0);
            keybd_event(tecla, 0, 2, 0);
            var reloj = Stopwatch.StartNew();
            while (reloj.ElapsedMilliseconds < pausaMs) Thread.SpinWait(200);
        }
    }
}
