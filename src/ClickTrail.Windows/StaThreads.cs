using System.Collections.Concurrent;
using System.Windows.Threading;

namespace ClickTrail.Windows;

/// <summary>Threads that draw with WPF: each runs its queue of work, then lets go of what WPF set up on it.</summary>
internal static class StaThreads
{
    /// <summary>
    /// Starts a background STA thread that runs <paramref name="work"/> until the queue is completed. When it ends, the
    /// thread's WPF dispatcher (made the first time it drew anything) is shut down: otherwise its hidden window and
    /// everything it holds stay in memory after the thread has gone, once for every render.
    /// </summary>
    public static Thread Start(BlockingCollection<Action> work, string name)
    {
        var thread = new Thread(() =>
        {
            try
            {
                foreach (var a in work.GetConsumingEnumerable()) a();
            }
            finally
            {
                Dispatcher.FromThread(Thread.CurrentThread)?.InvokeShutdown();
            }
        })
        { IsBackground = true, Name = name };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return thread;
    }
}
