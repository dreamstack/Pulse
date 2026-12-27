using System.Windows.Threading;

namespace Pulse.App.Controls;

internal sealed class DispatcherDebouncer
{
    private readonly DispatcherTimer timer;

    public DispatcherDebouncer(Dispatcher dispatcher, TimeSpan delay, Action run)
    {
        timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = delay };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            run();
        };
    }

    public void Restart()
    {
        timer.Stop();
        timer.Start();
    }

    public void Stop() => timer.Stop();
}
