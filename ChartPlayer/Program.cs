using System;
using AudioPlugSharpStandalone;

namespace ChartPlayer
{
    class Program
    {
        [STAThread]
        static void Main()
        {
            // The audio settings open from ChartPlayer's options, not the status strip
            StandaloneHost host = StandaloneHost.ForPlugin<ChartPlayerPlugin>();

            host.StatusStripMode = StatusStripMode.WhenNeeded;

            host.Run();
        }
    }
}
