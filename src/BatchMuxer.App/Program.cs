using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace BatchMuxer.App;

public static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (UpdateHelper.IsHelperInvocation(args))
        {
            return UpdateHelper.Run(args);
        }

        UpdateHelper.CleanOldHelpers();
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(_ =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            new App();
        });
        return 0;
    }
}
