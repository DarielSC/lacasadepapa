using System.Windows.Threading;
using lacasadepapa.ViewModels;

namespace lacasadepapa.Pruebas;

/// <summary>Contesta las preguntas de los ViewModels y guarda lo que se preguntó.</summary>
public sealed class DialogosFalsos : IDialogos
{
    public bool Respuesta { get; set; } = true;
    public List<string> Preguntas { get; } = [];

    public bool Confirmar(string mensaje)
    {
        Preguntas.Add(mensaje);
        return Respuesta;
    }
}

/// <summary>Corre la prueba en un hilo con Dispatcher: los ViewModels continúan en el mismo hilo, como en la aplicación.</summary>
public static class HiloUi
{
    public static Task CorrerAsync(Func<Task> prueba)
    {
        var fin = new TaskCompletionSource();
        var hilo = new Thread(() =>
        {
            var d = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(d));
            d.InvokeAsync(async () =>
            {
                try { await prueba(); fin.SetResult(); }
                catch (Exception ex) { fin.SetException(ex); }
                finally { d.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        });
        hilo.SetApartmentState(ApartmentState.STA);
        hilo.IsBackground = true;
        hilo.Start();
        return fin.Task;
    }

    public static async Task EsperarAsync(Func<bool> condicion, string que)
    {
        for (var i = 0; i < 500; i++)
        {
            if (condicion()) return;
            await Task.Delay(10);
        }
        Assert.Fail("No pasó a tiempo: " + que);
    }
}
