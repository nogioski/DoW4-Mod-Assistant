using System;
using System.Windows.Forms;

namespace Dow4Setup
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            // When restarted as administrator, the chosen game folder is passed as the first argument.
            Application.Run(new MainForm(args.Length > 0 ? args[0] : null));
        }
    }
}
