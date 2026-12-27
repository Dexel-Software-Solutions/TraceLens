using System;
using System.Windows.Forms;

namespace TraceLens
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            if (args.Length == 1 && args[0] == "--ui-test")
                return WindowChecks.Run();
            if (args.Length == 1 && (args[0] == "--test" || args[0] == "--live-test"))
                return WindowChecks.RunDiagnostics(args);

            Application.Run(new App());
            return 0;
        }
    }
}
